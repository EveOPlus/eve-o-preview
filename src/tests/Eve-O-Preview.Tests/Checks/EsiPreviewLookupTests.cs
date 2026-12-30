using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using EveOPreview.Configuration.Implementation;
using EveOPreview.Services.Esi;
using EveOPreview.Services.Implementation;
using EveOPreview.Services.Logs;
using EveOPreview.Services.StaticData;
using EveOPreview.UI;
using Serilog;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed class EsiPreviewLookupTests : IAsyncDisposable
{
    private const string Location = "esi-location.read_location.v1";
    private const string Waypoint = "esi-ui.write_waypoint.v1";
    private const string Ship = "esi-location.read_ship_type.v1";
    private const string Implants = "esi-clones.read_implants.v1";
    private nint _foreground = 42;
    private DateTimeOffset _now = DateTimeOffset.UtcNow;
    private const string Online = "esi-location.read_online.v1";
    private const string Pilot = "Pilot One";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private static CancellationToken Stop => TestContext.Current.CancellationToken;
    private readonly string _root = Directory.CreateTempSubdirectory("EveOPreview-EsiPreview-").FullName;
    private readonly Serilog.Core.Logger _logger = new LoggerConfiguration().CreateLogger();
    private readonly Handler _http = new();
    private readonly Sso _sso = new();
    private readonly PreviewExport _export = new();
    private readonly StaticDataService _data;
    private readonly ApplicationPreferences _preferences;
    private readonly CharacterIdentityCache _identities;
    private readonly EsiSessions _sessions;
    private readonly EsiClient _client;
    private readonly CombatLogService _logs;
    private readonly EsiPreviewLookup _lookup;
    private readonly ConcurrentQueue<long> _resolved = new();
    private readonly Channel<Poll> _polls = Channel.CreateUnbounded<Poll>();
    private Func<long, CancellationToken, Task<string>> _resolve;
    private CharacterSystemCache Systems => _logs.CurrentSystems;

    public EsiPreviewLookupTests()
    {
        var http = EsiHttp.CreateClient(_http);
        _sessions = new(new EsiStore(Path.Combine(_root, "Esi.sqlite")), _sso, TimeProvider.System, automatic: false);
        _client = new(_sessions, http, new(), () => DateTimeOffset.UtcNow);
        string path = Path.Combine(_root, "Characters.json");
        File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(new CharacterIdentityCache.KnownCharacter[]
        {
            new(Pilot, 42, 43, null, null),
            new("Unconnected", 55, 42, null, null),
            new("Conflicting", 99, 44, null, null)
        }));
        _identities = new(path, http, (_, _) => null, _logger, () => DateTimeOffset.UtcNow);
        _preferences = new(Path.Combine(_root, "settings.json"), _logger);
        _preferences.SetCombatLogs(new() { Enabled = false, Directory = _root });
        _data = new(Path.Combine(_root, "StaticData"), _logger, _export);
        _resolve = new EsiShipTypeNames(_data).GetNameAsync;
        var catalog = new EveLogCatalog
        {
            StaticData = _data,
            Systems = new() { ["Embedded alias"] = 30000142, ["Amarr"] = 30002187, ["Dodixie"] = 30002659 }
        };
        _logs = new(_preferences, _identities, _logger, Path.Combine(_root, "combat.db"), catalog, () => DateTimeOffset.UtcNow);
        _lookup = new(_sessions, _client, _logs, _identities, _data, ResolveShip, () => _foreground, Delay, () => _now);
    }

    private void Targets(string[] systems, string[] ships = null)
    {
        ships ??= [];
        var comparer = StringComparer.OrdinalIgnoreCase;
        _lookup.SetTargets(systems.Union(ships, comparer).Select(name => new EsiPreviewLookup.Target(
            name, 42, systems.Contains(name, comparer), ships.Contains(name, comparer))));
    }

    private Task<string> ResolveShip(long typeId, CancellationToken cancellation)
    {
        _resolved.Enqueue(typeId);
        return _resolve(typeId, cancellation);
    }

    // Drive the worker without sleeping or advancing the token-expiry clock.
    private sealed record Poll(TimeSpan Delay, CancellationToken Cancellation)
    {
        internal readonly TaskCompletionSource Resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private Task Delay(TimeSpan delay, CancellationToken cancellation)
    {
        var poll = new Poll(delay, cancellation);
        _polls.Writer.TryWrite(poll);
        return poll.Resume.Task.WaitAsync(cancellation);
    }

    private async Task<Poll> NextPoll()
    {
        var poll = await _polls.Reader.ReadAsync(Stop).AsTask().WaitAsync(Timeout, Stop);
        await Idle();
        return poll;
    }

    private Task Connect(long id, string name, string scope = Location, bool due = false) =>
        Connect(id, name, [scope], due, install: true);

    private async Task Connect(long id, string name, string[] scopes, bool due, bool install)
    {
        if (install && _data.Build == null) Assert.True((await _data.UpdateStaticDataAsync()).Success);
        await _sessions.ConnectAsync(new(id, name, "owner", scopes, DateTimeOffset.UtcNow.AddSeconds(due ? 30 : 1200),
            $"access-{id}", $"refresh-{id}"), null, Stop, _sessions.AuthorizationFor(id));
    }

    private Task Idle() => _lookup.WhenIdleAsync().WaitAsync(Timeout, Stop);

    private async Task<CharacterCombatSnapshot> WaitForPilot(string system, string name = Pilot)
    {
        var observed = new TaskCompletionSource<CharacterCombatSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed()
        {
            var pilot = _logs.ReadLogs().Characters.FirstOrDefault(c => c.Name == name);
            if (pilot != null && pilot.SolarSystem == system) observed.TrySetResult(pilot);
        }
        _logs.LogsChanged += Changed;
        try
        {
            Changed();
            return await observed.Task.WaitAsync(Timeout, Stop);
        }
        finally { _logs.LogsChanged -= Changed; }
    }

    [Fact]
    public async Task MapTracksNamedClientsWithHiddenLabelsAndDropsPilotsOnLogout()
    {
        var yesterday = DateTimeOffset.UtcNow.AddDays(-1);
        Systems.Observe(Pilot, "Amarr", yesterday, 30002187);
        await ConnectPilot(Location, Waypoint);
        await Connect(73, "No Window");
        _lookup.SetTargets([new(Pilot, 42, false, false), new("Unconnected", 55, false, false)]);
        await Idle();
        Assert.Empty(_http.Requests);

        _lookup.SetMapVisible(true);
        var poll = await NextPoll();
        Assert.Equal(TimeSpan.FromSeconds(10), poll.Delay);
        var pilots = _lookup.ReadMapPilots();
        var pilot = Assert.Single(pilots, p => p.Name == Pilot);
        Assert.True(pilot.ObservedAt > yesterday);
        Assert.Equal(new MapPilot(Pilot, 42, 30000142, "Jita", pilot.ObservedAt, true, true, true, true), pilot);
        Assert.DoesNotContain(pilots, p => p.Name == "No Window");
        Assert.Contains(new MapPilot("Unconnected", 55, null, null, null, false, true, false, false), pilots);

        _lookup.SetTargets([new("Unconnected", 55, false, false)]);
        Assert.True(poll.Cancellation.IsCancellationRequested);
        Assert.Equal("Amarr", Systems.GetSystem(Pilot));
        Assert.Equal("Unconnected", Assert.Single(_lookup.ReadMapPilots()).Name);
        Targets([]);
        await ConnectPilot(Location, Waypoint);
        Assert.Empty(_lookup.ReadMapPilots());
        await _sessions.DisconnectAsync(42, Stop);
        _lookup.SetTargets([new(Pilot, 77, false, false)]);
        Assert.Equal(new MapPilot(Pilot, 42, 30002187, "Amarr", yesterday, false, true, false, false),
            Assert.Single(_lookup.ReadMapPilots()));
        Assert.Equal("/characters/42/location", Assert.Single(_http.Requests));
        Assert.False(File.Exists(Path.Combine(_root, "combat.db")));
    }

    [Fact]
    public async Task MapAndPreviewShareOneScheduleAndAJumpLoggedAtTheSameTimeWins()
    {
        await ConnectPilot(Location);
        Targets([Pilot]);
        var poll = await NextPoll();
        _lookup.SetMapVisible(true);
        var pilot = Assert.Single(_lookup.ReadMapPilots());
        Assert.True(pilot.FromEsi);
        Assert.False(pilot.CanWaypoint);
        Systems.Observe(Pilot, "Amarr", pilot.ObservedAt.Value, 30002187);
        Assert.Equal(pilot with { SystemName = "Amarr", SystemId = 30002187, FromEsi = false },
            Assert.Single(_lookup.ReadMapPilots()));
        _lookup.SetMapVisible(false);
        Assert.False(poll.Cancellation.IsCancellationRequested);
        _http.SystemId = 30002187;
        poll.Resume.SetResult();
        var next = await NextPoll();
        _lookup.SetMapVisible(true);
        _lookup.SetTargets([new(Pilot, 42, false, false)]);
        Assert.False(next.Cancellation.IsCancellationRequested);
        _lookup.SetMapVisible(false);
        Assert.True(next.Cancellation.IsCancellationRequested);
        Assert.Equal(2, _http.Requests.Count);
        Assert.False(Assert.Single(_lookup.ReadMapPilots()).FromEsi);
    }

    [Fact]
    public async Task MapRejectsConflictsAndSeparatesWaypointAccessFromLocation()
    {
        await ConnectPilot(Waypoint);
        await Connect(44, "Conflicting", [Location, Waypoint], due: true, install: false);
        await Connect(45, "Duplicate", [Location, Waypoint], due: true, install: false);
        await Connect(46, "DUPLICATE", [Location, Waypoint], due: true, install: false);
        _lookup.SetMapVisible(true);
        _lookup.SetTargets([new(Pilot, 42, false, false), new("Duplicate", 45, false, false),
            new("Conflicting", 44, false, false)]);
        await Idle();
        var pilots = _lookup.ReadMapPilots();
        Assert.Equal(3, pilots.Count);
        Assert.Contains(new MapPilot(Pilot, 42, null, null, null, false, true, true, false), pilots);
        Assert.Contains(new MapPilot("Conflicting", 99, null, null, null, false, true, false, false), pilots);
        Assert.Contains(new MapPilot("Duplicate", null, null, null, null, false, true, false, false), pilots);
        Assert.Empty(_http.Requests);
        Assert.Equal(0, _sso.Refreshes);
    }

    [Fact]
    public async Task MapUsesRealLogsOnlyForCurrentlyNamedClientsDuringSimulation()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Gamelogs"));
        string chats = Directory.CreateDirectory(Path.Combine(_root, "Chatlogs")).FullName;
        var when = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 120);
        string stamp = FormattableString.Invariant($"[ {when.UtcDateTime:yyyy.MM.dd HH:mm:ss} ]");
        File.WriteAllText(Path.Combine(chats, "Local_session.txt"),
            $"Channel Name: Local\r\nListener: Log Only\r\n{stamp} EVE System > Channel changed to Local : Amarr\r\n", Encoding.Unicode);
        _preferences.SetCombatLogs(_preferences.CombatLogs with { Enabled = true });
        _logs.Start();
        _lookup.SetMapVisible(true);
        await WaitForPilot("Amarr", "Log Only");
        Assert.Empty(_lookup.ReadMapPilots());
        _lookup.SetTargets([new("Log Only", 42, false, false)]);
        var expected = new MapPilot("Log Only", null, 30002187, "Amarr", when, false, true, false, false);
        Assert.Equal(expected, Assert.Single(_lookup.ReadMapPilots()));
        var simulation = new CombatSimulation("EVE - Simulated", DamageDirection.Incoming, 100, CombatDamageType.EM,
            WeaponPlatform.Rocket) { DurationSeconds = 30 };
        Assert.True((await _logs.RunSimulationAsync(simulation, [simulation.FullTitle]).WaitAsync(Timeout, Stop)).Success);
        Assert.Equal(expected, Assert.Single(_lookup.ReadMapPilots()));
        _lookup.SetTargets([new("Unconnected", 42, false, false)]);
        Assert.Equal(new MapPilot("Unconnected", 55, null, null, null, false, true, false, false),
            Assert.Single(_lookup.ReadMapPilots()));
        Assert.Empty(_http.Requests);
    }

    [Fact]
    public async Task IneligibleCharactersNeverRequestOrRenewAccess()
    {
        Systems.Observe(Pilot, "Amarr", DateTimeOffset.UtcNow.AddDays(-1));
        await Connect(42, Pilot, Online, due: true);
        await Connect(43, "Online Only", Online, due: true);
        await Connect(44, "Conflicting", due: true);
        await Connect(45, "No Live Client", due: true);
        await Connect(46, "Duplicate", due: true);
        await Connect(47, "DUPLICATE", due: true);
        Targets([Pilot, "Online Only", "Unconnected", "Conflicting", "Duplicate"]);
        await Idle();

        Assert.Empty(_http.Requests);
        Assert.Equal(0, _sso.Refreshes);
        Assert.Equal("Amarr", Systems.GetSystem(Pilot));
        Assert.Null(Systems.GetSystem("Online Only"));
        Assert.Null(Systems.GetSystem("Unconnected"));
        Assert.Null(Systems.GetSystem("Conflicting"));
        Assert.Null(Systems.GetSystem("Duplicate"));
    }

    [Fact]
    public async Task RepeatedTargetsCoalesceAndAnOlderReplayedLogReturnsOnDisconnect()
    {
        await Connect(42, Pilot);
        await Connect(43, "Different Character");
        _http.Hold = true;
        Targets(["pILOT oNE"]);
        await _http.Entered.Task.WaitAsync(Timeout, Stop);
        for (int i = 0; i < 50; i++) Targets([Pilot, "PILOT ONE"]);
        _http.Release.TrySetResult();
        await Idle();
        Targets([Pilot]);
        await Idle();

        Assert.Equal("/characters/42/location", Assert.Single(_http.Requests));
        Assert.Equal("Jita", Systems.GetSystem(Pilot));
        Assert.Equal("Jita", ((IWorkspaceCombatLogs)_logs).GetKnownSystem(Pilot));
        Assert.Empty(_logs.ReadLogs().Characters);
        Assert.False(File.Exists(Path.Combine(_root, "combat.db")));

        // Enabling ingestion after the ESI seed replays an earlier Local channel change.
        Directory.CreateDirectory(Path.Combine(_root, "Gamelogs"));
        string chats = Directory.CreateDirectory(Path.Combine(_root, "Chatlogs")).FullName;
        string stamp = FormattableString.Invariant($"[ {DateTime.UtcNow.AddMinutes(-2):yyyy.MM.dd HH:mm:ss} ]");
        File.WriteAllText(Path.Combine(chats, "Local_session.txt"),
            $"Channel Name: Local\r\nListener: {Pilot}\r\n{stamp} EVE System > Channel changed to Local : Amarr\r\n", Encoding.Unicode);
        _preferences.SetCombatLogs(_preferences.CombatLogs with { Enabled = true });
        _logs.Start();
        await WaitForPilot("Jita");
        Assert.Equal("Jita", Systems.GetSystem(Pilot));
        await _sessions.DisconnectAsync(42, Stop);
        await Idle();
        Assert.Equal("Amarr", Systems.GetSystem(Pilot));
        Assert.Single(_http.Requests);
    }

    [Fact]
    public async Task FallbackEnrichesAnExistingRowWithoutInventingJumpsOrEnteringSimulation()
    {
        string games = Directory.CreateDirectory(Path.Combine(_root, "Gamelogs")).FullName;
        Directory.CreateDirectory(Path.Combine(_root, "Chatlogs"));
        string stamp = FormattableString.Invariant($"{DateTime.UtcNow:yyyy.MM.dd HH:mm:ss}");
        File.WriteAllText(Path.Combine(games, "session.txt"),
            $"---\r\nGamelog\r\nListener: {Pilot}\r\nSession Started: {stamp}\r\n---\r\n");
        _preferences.SetCombatLogs(_preferences.CombatLogs with { Enabled = true });
        _logs.Start();
        await WaitForPilot(null);
        await Connect(42, Pilot);
        Targets([Pilot]);
        await Idle();
        var row = await WaitForPilot("Jita");
        Assert.Equal(30000142L, row.SolarSystemId);
        Assert.Equal(0, row.Activity.SystemChanges);
        Assert.Equal(0, row.Activity.UniqueSystems);
        Assert.Empty(_logs.ReadLogs().RecentEntries);

        var simulation = new CombatSimulation("EVE - " + Pilot, DamageDirection.Incoming, 100, CombatDamageType.EM,
            WeaponPlatform.Rocket) { DurationSeconds = 30 };
        Assert.True((await _logs.RunSimulationAsync(simulation, [simulation.FullTitle]).WaitAsync(Timeout, Stop)).Success);
        Assert.Null(Assert.Single(_logs.ReadLogs().Characters, c => c.Name == Pilot).SolarSystem);
        Assert.True((await _logs.RunSimulationAsync(simulation with { Stop = true }, []).WaitAsync(Timeout, Stop)).Success);
        await WaitForPilot("Jita");
        await _sessions.DisconnectAsync(42, Stop);
        var cleared = await WaitForPilot(null);
        Assert.Null(cleared.SolarSystemId);
        Assert.Null(cleared.LocationObservedAt);
        Assert.Single(_http.Requests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LateReplyCannotReplaceLogOrPopulateRemovedTarget(bool remove)
    {
        await Connect(42, Pilot);
        _http.Hold = true;
        Targets([Pilot]);
        await _http.Entered.Task.WaitAsync(Timeout, Stop);
        var pending = Idle();
        var published = new ConcurrentQueue<string>();
        Systems.Changed += () => published.Enqueue(Systems.GetSystem(Pilot));
        if (remove) Targets([]);
        else Systems.Observe(Pilot, "Amarr", DateTimeOffset.UtcNow.AddSeconds(1));
        _http.Release.TrySetResult();
        await pending;
        await Idle();

        Assert.DoesNotContain("Jita", published);
        Assert.Equal(remove ? null : "Amarr", Systems.GetSystem(Pilot));
        Assert.Single(_http.Requests);
    }

    [Fact]
    public async Task ReconnectWithPermissionWakesExistingTargetAndDisconnectClearsOnlyTheFallback()
    {
        await Connect(42, Pilot, Online);
        Systems.Observe("Another Pilot", "Amarr", DateTimeOffset.UtcNow);
        Targets([Pilot, "Another Pilot"]);
        await Idle();
        Assert.Empty(_http.Requests);
        Assert.Null(Systems.GetSystem(Pilot));

        await Connect(42, Pilot);
        await Idle();
        Assert.Equal("Jita", Systems.GetSystem(Pilot));
        await _sessions.DisconnectAsync(42, Stop);
        await Idle();
        Assert.Null(Systems.GetSystem(Pilot));
        Assert.Equal("Amarr", Systems.GetSystem("Another Pilot"));
        Assert.Single(_http.Requests);
        Assert.Equal(0, _sso.Refreshes);
    }

    [Theory]
    [InlineData(Location)]
    [InlineData(Ship)]
    public async Task ReconnectingSamePilotRestartsLookupAfterRenewedAccessWasRejected(string scope)
    {
        await Connect(42, Pilot, scope);
        _sso.RenewScope = scope;
        _http.RejectAccess = true;
        Targets(scope == Location ? [Pilot] : [], scope == Ship ? [Pilot] : []);
        await Idle();
        Assert.Equal(2, _http.Requests.Count);
        Assert.Equal(1, _sso.Refreshes);
        Assert.Null(Systems.GetSystem(Pilot));
        Assert.Null(_logs.GetKnownShipType(Pilot));

        _http.RejectAccess = false;
        await Connect(42, Pilot, scope);
        await Idle();
        Assert.Equal(3, _http.Requests.Count);
        if (scope == Location) Assert.Equal("Jita", Systems.GetSystem(Pilot));
        else Assert.Equal("Rifter", _logs.GetKnownShipType(Pilot));
    }

    [Fact]
    public async Task ShipPollingRequiresAMatchingCharacterAndShipPermissionBeforeRenewal()
    {
        await Connect(42, Pilot, Location, due: true);
        await Connect(43, "Online Only", Online, due: true);
        await Connect(44, "Conflicting", Ship, due: true);
        await Connect(45, "No Live Client", Ship, due: true);
        await Connect(46, "Duplicate", Ship, due: true);
        await Connect(47, "DUPLICATE", Ship, due: true);
        Targets([], [Pilot, "Online Only", "Unconnected", "Conflicting", "Duplicate"]);
        await Idle();
        Assert.Empty(_http.Requests);
        Assert.Empty(_resolved);
        Assert.Null(_logs.GetKnownShipType(Pilot));
        Assert.Equal(0, _sso.Refreshes);

        await Connect(42, Pilot, Ship);
        await Idle();
        Assert.Equal("/characters/42/ship", Assert.Single(_http.Requests));
        Assert.Equal("Rifter", _logs.GetKnownShipType(Pilot));
        Assert.Equal(0, _sso.Refreshes);
    }

    private Task ConnectPilot(params string[] scopes) => Connect(42, Pilot, scopes, due: false, install: true);

    [Fact]
    public async Task MissingDataSkipsShipAndImplantWorkUntilTheFirstInstall()
    {
        await Connect(42, Pilot, [Location, Ship, Implants], due: false, install: false);
        _lookup.SetTargets([new(Pilot, 42, false, true)], true);
        await Idle();
        Assert.Empty(_http.Requests);
        Assert.False(_polls.Reader.TryPeek(out _));

        _http.StationId = 60003760;
        _lookup.SetTargets([new(Pilot, 42, true, true)], true);
        var first = await NextPoll();
        Assert.Equal("30000142", Systems.GetSystem(Pilot));
        Assert.Null(_logs.GetKnownShipType(Pilot));
        _http.StationId = null;
        first.Resume.SetResult();
        var second = await NextPoll();
        Assert.Equal(Enumerable.Repeat("/characters/42/location", 2), _http.Requests);
        Assert.Null(_data.Build);

        Assert.True((await _data.UpdateStaticDataAsync()).Success);
        await Idle();
        Assert.True(second.Cancellation.IsCancellationRequested);
        Assert.Equal("Jita", Systems.GetSystem(Pilot));
        Assert.Equal("Rifter", _logs.GetKnownShipType(Pilot));
        Assert.DoesNotContain("/characters/42/implants", _http.Requests);
    }

    [Fact]
    public async Task ReplacementUpdatesLiveNamesAndChangesImplantClassificationWithoutLosingDockState()
    {
        await ConnectPilot(Location, Ship, Implants);
        _http.StationId = 60003760;
        _http.ImplantIds = [201, 202];
        var warnings = new ConcurrentQueue<string[]>();
        _lookup.ImplantWarning += (_, _, families) => warnings.Enqueue(families);
        _lookup.SetTargets([new(Pilot, 42, true, true)], true);
        var initial = new[] { await NextPoll(), await NextPoll() };
        Assert.Equal("Jita", Systems.GetSystem(Pilot));
        Assert.Equal("Rifter", _logs.GetKnownShipType(Pilot));
        Assert.Equal("Amulet", (await _data.ReadEsiCatalogAsync(Stop)).Implants[201].Family);

        // First sample on the replacement build is already in space.
        _http.StationId = null;
        _export.Build++;
        Assert.True((await _data.UpdateStaticDataAsync()).Success);
        var poll = await NextPoll();
        Assert.True(Assert.Single(initial, p => p.Delay == TimeSpan.FromSeconds(10)).Cancellation.IsCancellationRequested);
        Assert.Equal("Updated Jita", Systems.GetSystem(Pilot));
        Assert.Equal("Updated Rifter", _logs.GetKnownShipType(Pilot));
        Assert.Equal("Wedge", Assert.Single(Assert.Single(warnings)));

        poll.Resume.SetResult();
        await NextPoll();
        Assert.Single(warnings);
    }

    [Fact]
    public async Task UnknownSystemDoesNotUseAnEmbeddedLogAliasWithAnInstalledExport()
    {
        await ConnectPilot(Location);
        _http.SystemId = 30002659;
        Targets([Pilot]);
        await Idle();
        Assert.Equal("30002659", Systems.GetSystem(Pilot));
    }

    [Fact]
    public async Task LocationRefreshesEveryTenSecondsEvenWithKnownSystemAndBackgroundWindow()
    {
        _foreground = 7;
        Systems.Observe(Pilot, "Amarr", DateTimeOffset.UtcNow.AddDays(-1));
        await Connect(42, Pilot);
        Targets([Pilot]);
        var first = await NextPoll();
        Assert.Equal(TimeSpan.FromSeconds(10), first.Delay);
        Assert.Equal("Jita", Systems.GetSystem(Pilot));
        _http.SystemId = 30002187;
        first.Resume.SetResult();
        var second = await NextPoll();
        Assert.Equal(TimeSpan.FromSeconds(10), second.Delay);
        Assert.Equal("Amarr", Systems.GetSystem(Pilot));
        Assert.Equal(Enumerable.Repeat("/characters/42/location", 2), _http.Requests);
        Targets([]);
        Assert.True(second.Cancellation.IsCancellationRequested);
        Assert.Equal("Amarr", Systems.GetSystem(Pilot));
    }

    [Fact]
    public async Task ASystemWideMinuteTickChecksAtMostOneForegroundShipAcrossTheFleet()
    {
        await ConnectPilot(Ship);
        await Connect(43, "Other", Ship);
        _lookup.SetTargets([new(Pilot, 42, false, true), new("Other", 43, false, true)]);
        var first = await NextPoll();
        Assert.Equal(2, _http.Requests.Count);
        Assert.False(_polls.Reader.TryPeek(out _));
        for (int i = 0; i < 40; i++) _foreground = i % 2 == 0 ? 42 : 43;
        Assert.Equal(2, _http.Requests.Count);
        first.Resume.SetResult();
        var second = await NextPoll();
        Assert.Equal("/characters/43/ship", _http.Requests.Last());
        _foreground = 42;
        second.Resume.SetResult();
        await NextPoll();
        Assert.Equal("/characters/42/ship", _http.Requests.Last());
        Assert.Equal(4, _http.Requests.Count);
        Assert.False(_polls.Reader.TryPeek(out _));
    }

    [Fact]
    public async Task RoutineShipReadsOnlyFollowTheForegroundClientAfterInitialPopulation()
    {
        _foreground = 0;
        await ConnectPilot(Ship);
        Targets([], [Pilot]);
        var first = await NextPoll();
        Assert.Equal("Rifter", _logs.GetKnownShipType(Pilot));
        _foreground = 999;
        _http.ShipType = 670;
        first.Resume.SetResult();
        var second = await NextPoll();
        Assert.Equal(TimeSpan.FromMinutes(1), second.Delay);
        Assert.Single(_http.Requests);
        Assert.Equal("Rifter", _logs.GetKnownShipType(Pilot));
        _foreground = 42;
        second.Resume.SetResult();
        await NextPoll();
        Assert.Equal(2, _http.Requests.Count);
        Assert.Equal("Capsule", _logs.GetKnownShipType(Pilot));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UndockingInSameSystemWakesBackgroundShipAndWarnsOncePerDeparture(bool structure)
    {
        _foreground = 5;
        await ConnectPilot(Location, Ship, Implants);
        var events = new ConcurrentQueue<long>();
        _lookup.Undocked += events.Enqueue;
        var alerts = new ConcurrentQueue<(string Name, bool Training, string[] Families)>();
        _lookup.ImplantWarning += (name, training, families) => alerts.Enqueue((name, training, families));
        _lookup.SetTargets([new(Pilot, 42, false, true)], true);
        var initial = new[] { await NextPoll(), await NextPoll() };
        var location = Assert.Single(initial, p => p.Delay == TimeSpan.FromSeconds(10));
        var ship = Assert.Single(initial, p => p.Delay == TimeSpan.FromMinutes(1));
        Assert.Equal("Rifter", _logs.GetKnownShipType(Pilot));
        Assert.Empty(events);
        Assert.Empty(alerts);
        if (structure) _http.StructureId = 1234567890123; else _http.StationId = 60003760;
        location.Resume.SetResult();
        var docked = await NextPoll();
        Assert.Empty(events);
        Assert.Empty(alerts);

        _http.StationId = _http.StructureId = null;
        _http.ShipType = 670;
        docked.Resume.SetResult();
        var next = await NextPoll();
        Assert.False(ship.Cancellation.IsCancellationRequested);
        Assert.Equal(42L, Assert.Single(events));
        var notice = Assert.Single(alerts);
        Assert.Equal(Pilot, notice.Name);
        Assert.True(notice.Training);
        Assert.Empty(notice.Families);
        Assert.Equal("Capsule", _logs.GetKnownShipType(Pilot));
        _http.SystemId = 30002187;
        Assert.Equal(TimeSpan.FromSeconds(10), next.Delay);
        next.Resume.SetResult();
        var space = await NextPoll();
        Assert.Single(events);
        Assert.Single(alerts);
        Assert.Equal(2, _http.Requests.Count(p => p.EndsWith("/ship", StringComparison.Ordinal)));
        Assert.Equal(1, _http.Requests.Count(p => p.EndsWith("/implants", StringComparison.Ordinal)));

        _http.StationId = 60003760;
        space.Resume.SetResult();
        var again = await NextPoll();
        _http.ImplantIds = [201, 202];
        _http.StationId = null;
        again.Resume.SetResult();
        await NextPoll();
        Assert.Equal(2, events.Count);
        Assert.Equal(2, alerts.Count);
        Assert.False(alerts.Last().Training);
        Assert.Equal("Amulet", Assert.Single(alerts.Last().Families));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task UndockRequiresBothTheNotificationSettingAndImplantScope(bool warn, bool granted)
    {
        await ConnectPilot(granted ? [Location, Implants] : [Location]);
        _http.StationId = 60003760;
        _lookup.SetTargets([new(Pilot, 42, true, false)], warn);
        var poll = await NextPoll();
        _http.StationId = null;
        poll.Resume.SetResult();
        await NextPoll();
        Assert.Equal(Enumerable.Repeat("/characters/42/location", 2), _http.Requests);
    }

    [Fact]
    public async Task WarningsWorkWithBothLabelsHiddenAndNoWarningForOrdinaryImplants()
    {
        await ConnectPilot(Location, Implants);
        _http.ImplantIds = [101, 9941];
        _http.StructureId = 1234567890123;
        int alerts = 0;
        _lookup.ImplantWarning += (_, _, _) => Interlocked.Increment(ref alerts);
        _lookup.SetTargets([new(Pilot, 42, false, false)], false);
        await Idle();
        Assert.Empty(_http.Requests);
        _lookup.SetTargets([new(Pilot, 42, false, false)], true);
        var dock = await NextPoll();
        _http.StructureId = null;
        dock.Resume.SetResult();
        var space = await NextPoll();
        Assert.Equal(0, alerts);
        Assert.Equal(new[] { "/characters/42/location", "/characters/42/location", "/characters/42/implants" }, _http.Requests);
        _lookup.SetTargets([new(Pilot, 42, false, false)], false);
        Assert.True(space.Cancellation.IsCancellationRequested);
    }

    [Fact]
    public async Task ImplantWarningPreferenceIsOptInAndPersistsWithoutCharacterCredentials()
    {
        using var workspace = new EsiWorkspace(_sessions, _client, _sso, _preferences);
        Assert.False(workspace.Read().WarnOnTrainingImplants);
        Assert.True((await workspace.SetTrainingWarningAsync(true)).Success);
        Assert.True(workspace.Read().WarnOnTrainingImplants);
        Assert.True(new ApplicationPreferences(_preferences.FilePath, _logger).WarnOnTrainingImplants);
        Assert.True((await workspace.SetTrainingWarningAsync(false)).Success);
        Assert.False(new ApplicationPreferences(_preferences.FilePath, _logger).WarnOnTrainingImplants);
    }

    [Fact]
    public async Task ShipOnlyGrantPollsOncePerPilotAndResolvesOnlyChangedHullsWithoutLogsOrSettingsWrites()
    {
        var settings = await File.ReadAllBytesAsync(_preferences.FilePath, Stop);
        var changed = new ConcurrentQueue<string>();
        _logs.ShipTypeChanged += () => changed.Enqueue(_logs.GetKnownShipType(Pilot));
        await Connect(42, Pilot, Ship);
        Targets([], ["pILOT oNE", Pilot]);
        var first = await NextPoll();
        Assert.Equal(TimeSpan.FromMinutes(1), first.Delay);
        Assert.Equal("Rifter", _logs.GetKnownShipType("PILOT ONE"));
        Assert.Null(Systems.GetSystem(Pilot));
        for (int i = 0; i < 50; i++) Targets([Pilot], [Pilot]);
        first.Resume.SetResult();
        var second = await NextPoll();
        Assert.Equal(TimeSpan.FromMinutes(1), second.Delay);
        Assert.Equal(587L, Assert.Single(_resolved));
        Assert.Equal("Rifter", Assert.Single(changed));

        _http.ShipType = 670;
        second.Resume.SetResult();
        var third = await NextPoll();
        Assert.Equal(TimeSpan.FromMinutes(1), third.Delay);
        Assert.Equal("Capsule", _logs.GetKnownShipType(Pilot));
        Assert.Equal(new[] { "Rifter", "Capsule" }, changed);
        Assert.Equal(new long[] { 587, 670 }, _resolved);
        Assert.Equal(Enumerable.Repeat("/characters/42/ship", 3), _http.Requests);
        Assert.Empty(_logs.ReadLogs().Characters);
        Assert.False(File.Exists(Path.Combine(_root, "combat.db")));
        Assert.Equal(settings, await File.ReadAllBytesAsync(_preferences.FilePath, Stop));
    }

    [Theory]
    [InlineData("disabled")]
    [InlineData("stopped")]
    [InlineData("disconnect")]
    [InlineData("permission")]
    public async Task RemovingShipAccessClearsTheLabelAndCancelsPolling(string reason)
    {
        await Connect(42, Pilot, Ship);
        Systems.Observe(Pilot, "Amarr", DateTimeOffset.UtcNow);
        Targets([], [Pilot]);
        var poll = await NextPoll();
        Assert.Equal("Rifter", _logs.GetKnownShipType(Pilot));
        switch (reason)
        {
            case "disabled": Targets([Pilot]); break;
            case "stopped": _lookup.Dispose(); break;
            case "disconnect": await _sessions.DisconnectAsync(42, Stop); break;
            case "permission": await Connect(42, Pilot, Location); break;
        }
        Assert.True(poll.Cancellation.IsCancellationRequested);
        Assert.Null(_logs.GetKnownShipType(Pilot));
        Assert.Equal("Amarr", Systems.GetSystem(Pilot));
        Assert.Single(_http.Requests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MissingHullNameOrFailedShipReadClearsStaleLabelAndBacksOff(bool missingName)
    {
        await Connect(42, Pilot, Ship);
        Targets([], [Pilot]);
        var first = await NextPoll();
        Assert.Equal("Rifter", _logs.GetKnownShipType(Pilot));
        // An unknown type resolves to null. Zero fails the HTTP DTO validation.
        _http.ShipType = missingName ? 99999 : 0;
        first.Resume.SetResult();
        var retry = await NextPoll();
        Assert.Null(_logs.GetKnownShipType(Pilot));
        Assert.True(retry.Delay >= TimeSpan.FromMinutes(1));
        Assert.Equal(missingName ? 2 : 1, _resolved.Count);

        _http.ShipType = 670;
        _now = _now.AddMinutes(1);
        retry.Resume.SetResult();
        var recovered = await NextPoll();
        Assert.Equal(TimeSpan.FromMinutes(1), recovered.Delay);
        Assert.Equal("Capsule", _logs.GetKnownShipType(Pilot));
        Assert.Equal(3, _http.Requests.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LateShipNameCannotRepopulateARemovedOrDisconnectedPilot(bool disconnect)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var late = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _resolve = (_, _) =>
        {
            entered.TrySetResult();
            return late.Task.WaitAsync(Timeout, Stop); // Ignore target cancellation to exercise publication guards.
        };
        var changes = new ConcurrentQueue<string>();
        _logs.ShipTypeChanged += () => changes.Enqueue(_logs.GetKnownShipType(Pilot));
        await Connect(42, Pilot, Ship);
        Targets([], [Pilot]);
        await entered.Task.WaitAsync(Timeout, Stop);
        var pending = Idle();
        if (disconnect) await _sessions.DisconnectAsync(42, Stop);
        else Targets([]);
        late.SetResult("Rifter");
        await pending;
        Assert.Empty(changes);
        Assert.Null(_logs.GetKnownShipType(Pilot));
        Assert.Single(_http.Requests);
    }

    public async ValueTask DisposeAsync()
    {
        _http.Release.TrySetResult();
        _lookup.Dispose();
        _client.Dispose();
        _sessions.Dispose();
        _logs.Dispose();
        await _logs.Completion.WaitAsync(Timeout, Stop);
        _data.Dispose();
        _identities.Dispose();
        _logger.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private sealed class Handler : HttpMessageHandler
    {
        internal readonly ConcurrentQueue<string> Requests = new();
        internal readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool Hold;
        internal bool RejectAccess;
        internal long ShipType = 587;
        internal long SystemId = 30000142;
        internal long? StationId;
        internal long? StructureId;
        internal long[] ImplantIds = [101, 102];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Enqueue(request.RequestUri.AbsolutePath);
            Entered.TrySetResult();
            // Deliberately finish even if the target was removed while the request was in flight.
            if (Hold) await Release.Task.WaitAsync(Timeout, Stop);
            if (RejectAccess) return new(HttpStatusCode.Unauthorized);
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent(request.RequestUri.AbsolutePath.EndsWith("/ship", StringComparison.Ordinal)
                    ? JsonSerializer.Serialize(new { ship_type_id = ShipType, ship_name = "Not the hull name", ship_item_id = 123456L })
                    : request.RequestUri.AbsolutePath.EndsWith("/implants", StringComparison.Ordinal)
                        ? JsonSerializer.Serialize(ImplantIds)
                        : JsonSerializer.Serialize(new { solar_system_id = SystemId, station_id = StationId, structure_id = StructureId })),
                // Exercise lookup coalescing independently of EsiClient's HTTP response cache.
                Headers = { CacheControl = new() { NoStore = true } }
            };
        }
    }

    private sealed class Sso : IEveSso
    {
        internal int Refreshes;
        internal string RenewScope;
        public Task<EsiGrant> RefreshAsync(string refreshToken, CancellationToken cancellation)
        {
            Interlocked.Increment(ref Refreshes);
            if (RenewScope != null)
                return Task.FromResult(new EsiGrant(42, Pilot, "owner", [RenewScope], DateTimeOffset.UtcNow.AddMinutes(20),
                    "renewed-access", "rotated-refresh"));
            throw new EsiException("Unexpected renewal.");
        }

        public Task RunAsync(IReadOnlyList<string> scopes, Func<EsiGrant, Task> connected, Action<string> status, EsiSignIn signIn) =>
            throw new InvalidOperationException("Lookup must never start an interactive login.");
    }
}
