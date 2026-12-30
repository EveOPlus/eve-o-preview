#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EveOPreview.Services.Implementation;
using EveOPreview.Services.Logs;
using EveOPreview.Services.StaticData;

namespace EveOPreview.Services.Esi;

public interface IImplantWarningSource
{
    event Action<string, bool, string[]>? ImplantWarning;
}

/// <summary>Observe authorized EVE clients off the UI thread. The first location establishes a
/// baseline. Only a docked-to-space transition triggers undock work, regardless of system.</summary>
internal sealed partial class EsiPreviewLookup : IImplantWarningSource, IDisposable
{
    internal readonly record struct Target(string Name, nint Handle, bool System, bool Ship);

    private sealed class Lookup(long characterId, nint handle, Guid authorization, int? build)
    {
        internal readonly long CharacterId = characterId;
        internal readonly nint Handle = handle;
        internal readonly Guid Authorization = authorization;
        internal readonly int? Build = build;
        internal readonly CancellationTokenSource Stop = new();
        internal DateTimeOffset RetryAt;
        internal Task Work = Task.CompletedTask;
        internal int Failures;
        internal bool WasDocked;
        internal long ShipTypeId;
        internal long SystemId;
        internal string? SystemName;
    }

    private readonly Dictionary<string, Lookup> _locations = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Lookup> _ships = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Target> _targets = new(StringComparer.OrdinalIgnoreCase);
    private readonly EsiSessions _sessions;
    private readonly EsiClient _client;
    private readonly CombatLogService _logs;
    private readonly CharacterIdentityCache? _identities;
    private readonly StaticDataService _data;
    private readonly Func<long, CancellationToken, Task<string?>> _resolveShip;
    private readonly Func<nint> _foreground;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Func<DateTimeOffset> _now;
    private readonly SemaphoreSlim _slots = new(2);
    private readonly object _gate = new();
    private CancellationTokenSource? _shipTimer;
    private bool _warn;
    private bool _disposed;

    internal event Action<long>? Undocked;
    public event Action<string, bool, string[]>? ImplantWarning;

    public EsiPreviewLookup(EsiSessions sessions, EsiClient client, CombatLogService logs, CharacterIdentityCache identities,
        EsiShipTypeNames shipTypes, StaticDataService data, IWindowManager windows)
        : this(sessions, client, logs, identities, data, shipTypes.GetNameAsync, windows.GetForegroundWindowHandle, Task.Delay) { }

    internal EsiPreviewLookup(EsiSessions sessions, EsiClient client, CombatLogService logs, CharacterIdentityCache? identities,
        StaticDataService data, Func<long, CancellationToken, Task<string?>> resolveShip, Func<nint> foreground,
        Func<TimeSpan, CancellationToken, Task> delay, Func<DateTimeOffset>? now = null)
    {
        (_sessions, _client, _logs, _identities, _data) = (sessions, client, logs, identities, data);
        (_resolveShip, _foreground, _delay) = (resolveShip, foreground, delay);
        _now = now ?? (() => DateTimeOffset.UtcNow);
        sessions.Changed += Refresh;
        data.DataReplaced += Refresh;
        if (identities != null) identities.Changed += Refresh;
    }

    internal void SetTargets(IEnumerable<Target> clients, bool warn = false)
    {
        lock (_gate)
        {
            if (_disposed) return;
            _warn = warn;
            _targets.Clear();
            foreach (var client in clients)
                if (!string.IsNullOrWhiteSpace(client.Name) && client.Handle != 0) _targets.TryAdd(client.Name, client);
            Refresh();
        }
    }

    private void Refresh()
    {
        lock (_gate)
        {
            if (_disposed) return;
            var build = _data.Build;
            Reconcile(_ships, EsiScopes.ReadShipType, build);
            Reconcile(_locations, EsiScopes.ReadLocation, build);
            if (_ships.Count == 0)
            {
                _shipTimer?.CancelAsync();
                _shipTimer = null;
            }
            else if (_shipTimer == null)
            {
                _shipTimer = new();
                _ = PollForegroundAsync(_shipTimer.Token);
            }
        }
    }

    private void Reconcile(Dictionary<string, Lookup> group, IReadOnlyList<string> scopes, int? build)
    {
        var ships = group == _ships;
        foreach (var (name, lookup) in group.ToArray())
            if (!_targets.ContainsKey(name)) Remove(name, lookup);

        foreach (var target in _targets.Values)
        {
            var name = target.Name;
            long? id = _sessions.FindAuthorizedCharacter(name, _identities?.GetCachedCharacterId(name), scopes);
            bool needed = ships ? target.Ship && build.HasValue : _mapVisible || target.System || _ships.ContainsKey(name)
                || (_warn && build.HasValue && id is long pilot && _sessions.CanAccess(pilot, EsiScopes.ReadImplants));
            // Reconnect or Replace can restore a stopped lookup for the same pilot and window.
            // Ordinary token refreshes keep the authorization and the current polling schedule.
            var authorization = needed && id.HasValue ? _sessions.AuthorizationFor(id.Value) : null;
            bool wasDocked = false;
            if (group.TryGetValue(name, out var previous))
            {
                if (previous.CharacterId == id && previous.Handle == target.Handle && previous.Authorization == authorization)
                {
                    if (previous.Build == build) continue;
                    // New names need a fresh lookup. Preserve the dock baseline across SDE replacement.
                    wasDocked = previous.WasDocked;
                }
                Remove(name, previous);
            }
            if (id == null || authorization == null) continue;
            var lookup = new Lookup(id.Value, target.Handle, authorization.Value, build) { WasDocked = wasDocked };
            group.Add(name, lookup);
            Queue(name, lookup, ships);
        }

        void Remove(string name, Lookup lookup)
        {
            group.Remove(name);
            _ = lookup.Stop.CancelAsync();
            if (ships) _logs.SetShipType(name, null);
            else if (_logs.CurrentSystems.ForgetFallback(name)) _logs.RefreshSystemDisplay();
        }
    }

    private void Queue(string name, Lookup lookup, bool ship) =>
        lookup.Work = Task.Run(() => ReadAsync(name, lookup, ship));

    internal Task WhenIdleAsync()
    {
        lock (_gate) return Task.WhenAll(_locations.Values.Concat(_ships.Values).Select(lookup => lookup.Work));
    }

    private async Task ReadAsync(string name, Lookup lookup, bool ship)
    {
        var stop = lookup.Stop.Token;
        try
        {
            if (!ship) await _logs.FirstSnapshot.WaitAsync(stop).ConfigureAwait(false);
            bool undocked = false;
            await _slots.WaitAsync(stop).ConfigureAwait(false);
            try
            {
                if (ship) await ReadShipAsync(name, lookup, stop).ConfigureAwait(false);
                else undocked = await ReadLocationAsync(name, lookup, stop).ConfigureAwait(false);
            }
            finally { _slots.Release(); }
            lookup.Failures = 0;
            if (!ship) _ = ScheduleLocationAsync(name, lookup, TimeSpan.FromSeconds(10));
            if (undocked && !stop.IsCancellationRequested) await OnUndockAsync(name, lookup, stop).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        catch (EsiException error)
        {
            lock (_gate)
            {
                if (stop.IsCancellationRequested) return;
                if (ship)
                {
                    lookup.ShipTypeId = 0;
                    _logs.SetShipType(name, null);
                }
            }
            var delay = TimeSpan.FromMinutes(1 << Math.Min(lookup.Failures++, 4));
            if (error.RetryAfter > delay) delay = error.RetryAfter.Value;
            if (ship)
            {
                var now = _now();
                lookup.RetryAt = error.NeedsLogin || delay > DateTimeOffset.MaxValue - now
                    ? DateTimeOffset.MaxValue : now + delay;
            }
            else if (!error.NeedsLogin) _ = ScheduleLocationAsync(name, lookup, delay);
        }
    }

    private async Task<bool> ReadLocationAsync(string name, Lookup lookup, CancellationToken stop)
    {
        var location = await _client.GetLocationAsync(lookup.CharacterId, stop).ConfigureAwait(false);
        var id = location.SolarSystemId;
        if (lookup.SystemId != id)
        {
            lookup.SystemId = id;
            lookup.SystemName = _data.FindEnglishName("mapSolarSystems", id) ?? id.ToString(CultureInfo.InvariantCulture);
        }
        lock (_gate)
        {
            if (stop.IsCancellationRequested) return false;
            if (_logs.CurrentSystems.ObserveEsi(name, id, lookup.SystemName!, location.RequestedAt)) _logs.RefreshSystemDisplay();
            bool undocked = lookup.WasDocked && !location.IsDocked;
            lookup.WasDocked = location.IsDocked;
            return undocked;
        }
    }

    private async Task ReadShipAsync(string name, Lookup lookup, CancellationToken stop)
    {
        var typeId = await _client.GetShipTypeIdAsync(lookup.CharacterId, stop).ConfigureAwait(false);
        if (lookup.ShipTypeId == typeId) return;
        var type = await _resolveShip(typeId, stop).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(type)) throw new EsiException("Ship type unavailable.");
        lock (_gate)
        {
            if (stop.IsCancellationRequested) return;
            lookup.ShipTypeId = typeId;
            _logs.SetShipType(name, type);
        }
    }

    private async Task OnUndockAsync(string name, Lookup location, CancellationToken stop)
    {
        Undocked?.Invoke(location.CharacterId);
        Task shipCheck = Task.CompletedTask;
        bool implants;
        lock (_gate)
        {
            if (stop.IsCancellationRequested) return;
            if (_ships.TryGetValue(name, out var ship)) shipCheck = RefreshShip(name, ship);
            implants = _warn && location.Build.HasValue && _sessions.CanAccess(location.CharacterId, EsiScopes.ReadImplants);
        }
        if (implants) await CheckImplantsAsync(name, location, stop).ConfigureAwait(false);
        await shipCheck.ConfigureAwait(false);
    }

    private async Task CheckImplantsAsync(string name, Lookup location, CancellationToken stop)
    {
        try
        {
            var catalog = await _data.ReadEsiCatalogAsync(stop).ConfigureAwait(false);
            if (catalog.Build != location.Build || catalog.Implants.Count == 0) return;
            await _slots.WaitAsync(stop).ConfigureAwait(false);
            IReadOnlyList<long> ids;
            try { ids = await _client.GetImplantsAsync(location.CharacterId, stop).ConfigureAwait(false); }
            finally { _slots.Release(); }
            var warning = ImplantWarnings.Classify(ids, catalog);
            if (!warning.Training && warning.SpecialSets.Length == 0) return;
            lock (_gate)
            {
                if (stop.IsCancellationRequested || !_warn || catalog.Build != _data.Build) return;
            }
            ImplantWarning?.Invoke(name, warning.Training, warning.SpecialSets);
        }
        catch (EsiException) { } // An optional check must never interrupt the location schedule.
    }

    private Task RefreshShip(string name, Lookup ship)
    {
        if (ship.Work.IsCompleted && ship.RetryAt <= _now()) Queue(name, ship, true);
        return ship.Work;
    }

    // A single clock for the entire fleet. Switching clients never starts a ship read or another timer.
    private async Task PollForegroundAsync(CancellationToken stop)
    {
        try
        {
            while (true)
            {
                await _delay(TimeSpan.FromMinutes(1), stop).ConfigureAwait(false);
                lock (_gate)
                {
                    if (stop.IsCancellationRequested) return;
                    var handle = _foreground();
                    foreach (var (name, ship) in _ships)
                    {
                        if (ship.Handle != handle) continue;
                        _ = RefreshShip(name, ship);
                        break;
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task ScheduleLocationAsync(string name, Lookup lookup, TimeSpan delay)
    {
        if (delay > TimeSpan.FromMilliseconds(uint.MaxValue - 1)) return;
        try
        {
            await _delay(delay, lookup.Stop.Token).ConfigureAwait(false);
            lock (_gate)
            {
                if (!lookup.Stop.IsCancellationRequested) Queue(name, lookup, false);
            }
        }
        catch (OperationCanceledException) { }
    }

    public void Dispose()
    {
        _sessions.Changed -= Refresh;
        _data.DataReplaced -= Refresh;
        if (_identities != null) _identities.Changed -= Refresh;
        lock (_gate)
        {
            _mapVisible = false;
            SetTargets([]);
            _disposed = true;
        }
    }
}
