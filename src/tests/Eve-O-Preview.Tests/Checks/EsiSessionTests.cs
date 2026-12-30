using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EveOPreview.Services.Esi;
using Microsoft.Data.Sqlite;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed class EsiSessionTests : IDisposable
{
    private const string Online = "esi-location.read_online.v1";
    private const string Mail = "esi-mail.send_mail.v1";
    private readonly string _root = Directory.CreateTempSubdirectory("EveOPreview-Esi-").FullName;
    private string Database => Path.Combine(_root, "Esi.sqlite");
    private EsiStore Store() => new(Database);
    private readonly Clock _clock = new();
    private readonly Sso _sso = new();
    private EsiSessions Sessions() => new(Store(), _sso, _clock, automatic: false);
    private static CancellationToken Stop => TestContext.Current.CancellationToken;
    private EsiGrant Grant(long id = 42, string suffix = "one") => new(id, "Pilot " + id, "owner", [Online],
        _clock.Now.AddMinutes(20), "access-" + suffix, "refresh-" + suffix);

    [Fact]
    public async Task RecommendedPermissionsAreIndependentOfSavedChoicesAndExistingGrants()
    {
        using (var sessions = Sessions())
        {
            await sessions.Ready;
            var snapshot = sessions.Read();
            Assert.Distinct(snapshot.AvailableScopes);
            Assert.Null(snapshot.PreferredScopes);
            Assert.Contains(Online, snapshot.RecommendedScopes);
            Assert.Contains("esi-location.read_ship_type.v1", snapshot.RecommendedScopes);
            Assert.Contains("esi-clones.read_implants.v1", snapshot.RecommendedScopes);
            Assert.Contains("esi-assets.read_assets.v1", snapshot.RecommendedScopes);
            Assert.Contains("esi-fittings.read_fittings.v1", snapshot.RecommendedScopes);
            Assert.Contains("esi-skills.read_skillqueue.v1", snapshot.RecommendedScopes);
            Assert.Contains("esi-corporations.read_starbases.v1", snapshot.RecommendedScopes);
            Assert.Contains("esi-corporations.read_structures.v1", snapshot.RecommendedScopes);
            Assert.DoesNotContain(snapshot.RecommendedScopes, scope =>
                scope.StartsWith("esi-mail.", StringComparison.Ordinal) || scope.StartsWith("esi-wallet.", StringComparison.Ordinal));
            Assert.Equal(new[] { "esi-fittings.write_fittings.v1", "esi-fleets.write_fleet.v1", "esi-ui.write_waypoint.v1" },
                snapshot.RecommendedScopes.Where(scope => !scope.Contains(".read_", StringComparison.Ordinal)
                    && scope != "esi-search.search_structures.v1").Order(StringComparer.Ordinal));

            var all = snapshot.AvailableScopes.ToArray();
            await sessions.ConnectAsync(Grant() with { Scopes = all }, all, Stop);
            await sessions.ConnectAsync(Grant(43), null, Stop);
        }

        using var restored = Sessions();
        await restored.Ready;
        var current = restored.Read();
        Assert.Equal(EsiScopes.Recommended, current.RecommendedScopes);
        Assert.Equal(EsiScopes.All, current.PreferredScopes);
        Assert.Equal(EsiScopes.All, current.Characters.Single(c => c.CharacterId == 42).Scopes);
        Assert.Equal(new[] { Online }, current.Characters.Single(c => c.CharacterId == 43).Scopes);
    }

    [Fact]
    public async Task OnlyProtectedRefreshDataSurvivesRestartAndUnaffectedRowsSurviveDamage()
    {
        using (var sessions = Sessions())
        {
            await sessions.Ready;
            Assert.False(File.Exists(Database));
            await sessions.ConnectAsync(Grant(), [Online], Stop);
            await sessions.ConnectAsync(Grant(43, "two"), null, Stop);
            Assert.DoesNotContain("access-", Grant().ToString());
            Assert.DoesNotContain("refresh-", Store().Load().Characters[0].ToString());
        }

        var bytes = await File.ReadAllBytesAsync(Database, Stop);
        Assert.Equal(-1, bytes.AsSpan().IndexOf("access-one"u8));
        Assert.Equal(-1, bytes.AsSpan().IndexOf("refresh-one"u8));
        Assert.Equal(-1, bytes.AsSpan().IndexOf("Pilot 42"u8));
        Assert.Equal(-1, bytes.AsSpan().IndexOf("esi-location"u8));
        Assert.Empty(Directory.GetFiles(_root, "*.json"));
        Assert.Equal("refresh-one", Store().Load(42).Characters.Single().RefreshToken);
        // DPAPI context binds each blob to its row. Simulate a copied or damaged record.
        Sql("UPDATE authorizations SET protected = (SELECT protected FROM authorizations WHERE id=43) WHERE id=42");
        using var restored = Sessions();
        await restored.Ready;
        Assert.Equal(new[] { Online }, restored.Read().PreferredScopes);
        Assert.True(restored.Read().Characters.Single(c => c.CharacterId == 42).NeedsLogin);
        Assert.False(restored.Read().Characters.Single(c => c.CharacterId == 43).NeedsLogin);
        await Assert.ThrowsAsync<EsiException>(() => restored.GetAccessAsync(42, [Online], null, Stop));
        Assert.Empty(_sso.Uses);
        await restored.DisconnectAsync(42, Stop);
        Assert.Equal(43, Assert.Single(Store().Load().Characters).CharacterId);
    }

    [Fact]
    public async Task RefreshIsSingleFlightAndAnAlreadyReplacedTokenCannotTriggerAnotherExchange()
    {
        using var sessions = Sessions();
        await sessions.ConnectAsync(Grant(), [Online], Stop);
        var first = await sessions.GetAccessAsync(42, [Online], null, Stop);
        _clock.Now = _clock.Now.AddMinutes(19);
        _sso.Refresh = _ => Task.FromResult(Grant(suffix: "rotated"));
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => sessions.GetAccessAsync(42, [Online], null, Stop)));
        Assert.All(results, x => Assert.Equal(new EsiAccess("access-rotated", first.AuthorizationId), x));
        Assert.Equal("refresh-one", Assert.Single(_sso.Uses));
        Assert.Equal("refresh-rotated", Assert.Single(Store().Load().Characters).RefreshToken);
        await sessions.GetAccessAsync(42, [Online], first.Token, Stop);
        Assert.Single(_sso.Uses);
        _sso.Refresh = _ => Task.FromResult(Grant(suffix: "forced"));
        await sessions.GetAccessAsync(42, [Online], results[0].Token, Stop);
        Assert.Equal("refresh-rotated", _sso.Uses.Last());
        await sessions.ConnectAsync(Grant(suffix: "new-login"), null, Stop, first.AuthorizationId);
        Assert.NotEqual(first.AuthorizationId, (await sessions.GetAccessAsync(42, [Online], null, Stop)).AuthorizationId);
    }

    [Fact]
    public async Task IndependentSessionsShareRotationAndCannotResurrectDisconnectedGrants()
    {
        using var first = Sessions();
        await first.ConnectAsync(Grant(), [Online], Stop);
        using var second = Sessions();
        await second.Ready;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _sso.Refresh = async token =>
        {
            if (token == "refresh-one")
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(5), Stop);
                return Grant(suffix: "two");
            }
            return Grant(suffix: "three");
        };
        var rotating = first.GetAccessAsync(42, [Online], "access-one", Stop);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), Stop);
        var waiting = second.GetAccessAsync(42, [Online], null, Stop);
        await Task.Delay(150, Stop);
        release.SetResult();
        await Task.WhenAll(rotating, waiting);
        Assert.Equal(new[] { "refresh-one", "refresh-two" }, _sso.Uses);
        Assert.Equal("refresh-three", Assert.Single(Store().Load().Characters).RefreshToken);
        await first.DisconnectAsync(42, Stop);
        await Assert.ThrowsAsync<EsiException>(() => second.GetAccessAsync(42, [Online], null, Stop));
        Assert.Empty(Store().Load().Characters);
        Assert.Empty(second.Read().Characters);
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("subject")]
    [InlineData("expanded")]
    [InlineData("revoked")]
    public async Task RejectedRenewalRemovesInvalidCredentialAndStopsRetryAcrossRestart(string reason)
    {
        using var sessions = Sessions();
        await sessions.ConnectAsync(Grant(), null, Stop);
        _sso.Refresh = _ => Task.FromResult(reason switch
        {
            "owner" => Grant() with { Owner = "other" },
            "subject" => Grant(43),
            "expanded" => Grant() with { Scopes = [Online, Mail] },
            _ => throw new EsiException("invalid grant", true)
        });
        var error = await Assert.ThrowsAsync<EsiException>(() => sessions.GetAccessAsync(42, [Online], "access-one", Stop));
        Assert.True(error.NeedsLogin);
        Assert.Null(Assert.Single(Store().Load().Characters).RefreshToken);
        using var restored = Sessions();
        await restored.Ready;
        Assert.True(Assert.Single(restored.Read().Characters).NeedsLogin);
        await Assert.ThrowsAsync<EsiException>(() => restored.GetAccessAsync(42, [Online], null, Stop));
        Assert.Single(_sso.Uses);
    }

    [Fact]
    public async Task ScopeChecksRunBeforeRenewalAndAfterNarrowing()
    {
        using var sessions = Sessions();
        await sessions.ConnectAsync(Grant() with { Scopes = [Online, Mail] }, null, Stop);
        _clock.Now = _clock.Now.AddMinutes(25);
        Assert.True(sessions.CanAccess(42, [Online, Mail]));
        Assert.False(sessions.CanAccess(42, [Online, "esi-location.read_location.v1"]));
        Assert.False(sessions.CanAccess(42, [Online.ToUpperInvariant()]));
        Assert.False(sessions.CanAccess(42, []));
        Assert.False(sessions.CanAccess(43, [Online]));
        await Assert.ThrowsAsync<EsiException>(() => sessions.GetAccessAsync(42, ["esi-assets.read_assets.v1"], null, Stop));
        Assert.Empty(_sso.Uses);
        _sso.Refresh = _ => Task.FromResult(Grant(suffix: "narrowed"));
        await Assert.ThrowsAsync<EsiException>(() => sessions.GetAccessAsync(42, [Mail], null, Stop));
        Assert.False(sessions.CanAccess(42, [Mail]));
        Assert.True(sessions.CanAccess(42, [Online]));
        Assert.Equal("access-narrowed", (await sessions.GetAccessAsync(42, [Online], null, Stop)).Token);
        Assert.Equal(new[] { Online }, Assert.Single(sessions.Read().Characters).Scopes);
        Assert.Single(_sso.Uses);
    }

    [Fact]
    public async Task RetryAfterPreservesConnectionAndDelaysAllCallers()
    {
        using var sessions = Sessions();
        await sessions.ConnectAsync(Grant(), null, Stop);
        _clock.Now = _clock.Now.AddMinutes(21);
        _sso.Refresh = _ => throw new EsiException("Too busy", retryAfter: TimeSpan.FromMinutes(5));
        await Assert.ThrowsAsync<EsiException>(() => sessions.GetAccessAsync(42, [Online], null, Stop));
        Assert.Equal("Retry scheduled", Assert.Single(sessions.Read().Characters).Status);
        _clock.Now = _clock.Now.AddMinutes(4);
        await Assert.ThrowsAsync<EsiException>(() => sessions.GetAccessAsync(42, [Online], null, Stop));
        Assert.Single(_sso.Uses);
        _clock.Now = _clock.Now.AddMinutes(1);
        _sso.Refresh = _ => Task.FromResult(Grant(suffix: "restored"));
        Assert.Equal("access-restored", (await sessions.GetAccessAsync(42, [Online], null, Stop)).Token);
        Assert.Equal("Connected", Assert.Single(sessions.Read().Characters).Status);
    }

    [Fact]
    public async Task FailedWriteRetriesRotatedCredentialWithoutReusingOldRefreshToken()
    {
        using var sessions = Sessions();
        await sessions.ConnectAsync(Grant(), null, Stop);
        Sql("CREATE TRIGGER fail_write BEFORE INSERT ON authorizations BEGIN SELECT RAISE(FAIL, 'full'); END;");
        _sso.Refresh = _ => Task.FromResult(Grant(suffix: "new"));
        await Assert.ThrowsAsync<EsiException>(() => sessions.GetAccessAsync(42, [Online], "access-one", Stop));
        Assert.Equal("Storage error", Assert.Single(sessions.Read().Characters).Status);
        Sql("DROP TRIGGER fail_write");
        _clock.Now = _clock.Now.AddMinutes(1);
        Assert.Equal("access-new", (await sessions.GetAccessAsync(42, [Online], null, Stop)).Token);
        Assert.Equal("refresh-new", Assert.Single(Store().Load().Characters).RefreshToken);
        Assert.Single(_sso.Uses);
    }

    [Fact]
    public async Task AutomaticRenewalLoadsSavedConnectionsWithoutOpeningTheWorkspace()
    {
        using (var sessions = Sessions())
            await sessions.ConnectAsync(Grant(), null, Stop);
        _sso.Refresh = _ => Task.FromResult(Grant(suffix: "automatic"));
        using var restarted = new EsiSessions(Store(), _sso, _clock, automatic: true);
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Observe()
        {
            if (restarted.Read().Characters.SingleOrDefault()?.Status == "Connected") changed.TrySetResult();
        }
        restarted.Changed += Observe;
        Observe();
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(5), Stop);
        var current = await restarted.GetAccessAsync(42, [Online], null, Stop);
        Assert.Equal("access-automatic", current.Token);
        Assert.Equal("refresh-automatic", Assert.Single(Store().Load().Characters).RefreshToken);
        Assert.Single(_sso.Uses);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PendingReconnectCannotOverwriteAnotherSessionsDecision(bool remove)
    {
        using var first = Sessions();
        await first.ConnectAsync(Grant(), [Online], Stop);
        using var client = new EsiClient(first);
        using var workspace = new EsiWorkspace(first, client, _sso);
        Assert.True((await workspace.ConnectAsync([Online], 42)).Success);
        var save = await _sso.Connect.Task.WaitAsync(TimeSpan.FromSeconds(3), Stop);
        using var other = Sessions();
        if (remove) await other.DisconnectAsync(42, Stop);
        else await other.ConnectAsync(Grant(suffix: "other"), null, Stop, first.AuthorizationFor(42));
        await Assert.ThrowsAsync<EsiException>(() => save(Grant(suffix: "stale")));
        if (remove) Assert.Empty(Store().Load().Characters);
        else Assert.Equal("refresh-other", Assert.Single(Store().Load().Characters).RefreshToken);
    }

    [Fact]
    public async Task AddingAnAlreadyConnectedCharacterPreservesTheExistingGrantAndSelection()
    {
        using var sessions = Sessions();
        await sessions.Ready;
        using var other = Sessions();
        await other.ConnectAsync(Grant(), [Online], Stop);
        var saved = other.AuthorizationFor(42);
        using var client = new EsiClient(sessions);
        using var workspace = new EsiWorkspace(sessions, client, _sso);
        Assert.True((await workspace.ConnectAsync([Mail])).Success);
        var save = await _sso.Connect.Task.WaitAsync(TimeSpan.FromSeconds(3), Stop);
        Assert.False(_sso.PrivateWindow);
        var wrong = await Assert.ThrowsAsync<EsiDuplicateException>(() => save(Grant(suffix: "other") with { Scopes = [Mail] }));
        Assert.Contains("Pilot 42 is already connected", wrong.Message);
        var snapshot = Store().Load();
        var kept = Assert.Single(snapshot.Characters);
        Assert.Equal(saved, kept.AuthorizationId);
        Assert.Equal("refresh-one", kept.RefreshToken);
        Assert.Equal(new[] { Online }, snapshot.PreferredScopes);
        await save(Grant(43, "intended") with { Scopes = [Mail] });
        Assert.Equal(2, Store().Load().Characters.Count);
        Assert.Equal("refresh-intended", Assert.Single(Store().Load(43).Characters).RefreshToken);
    }

    [Fact]
    public async Task ConfirmedReplacementCountsAsConnectedAndPersistsTheNewSelectionOnlyOnce()
    {
        using var sessions = Sessions();
        await sessions.ConnectAsync(Grant(), [Online], Stop);
        var original = sessions.AuthorizationFor(42);
        using var client = new EsiClient(sessions);
        using var workspace = new EsiWorkspace(sessions, client, _sso);
        Assert.True((await workspace.ConnectAsync([Online, Mail])).Success);
        var save = await _sso.Connect.Task.WaitAsync(TimeSpan.FromSeconds(3), Stop);
        var pending = await Assert.ThrowsAsync<EsiDuplicateException>(() =>
            save(Grant(suffix: "replacement") with { Scopes = [Mail] }));
        Assert.DoesNotContain("access-replacement", pending.ToString());
        Assert.DoesNotContain("refresh-replacement", pending.ToString());
        Assert.Equal(original, sessions.AuthorizationFor(42));
        Assert.Equal("Pilot 42", await pending.ReplaceAsync(Stop));
        var replacement = sessions.AuthorizationFor(42);
        Assert.NotEqual(original, replacement);
        await Assert.ThrowsAsync<EsiException>(() => pending.ReplaceAsync(Stop));
        var snapshot = Store().Load();
        var saved = Assert.Single(snapshot.Characters);
        Assert.Equal(replacement, saved.AuthorizationId);
        Assert.Equal("refresh-replacement", saved.RefreshToken);
        Assert.Equal(new[] { Mail }, saved.Scopes);
        Assert.Equal(new[] { Online, Mail }, snapshot.PreferredScopes);
        Assert.Equal(snapshot.PreferredScopes, workspace.Read().PreferredScopes);
        Assert.Equal("access-replacement", (await sessions.GetAccessAsync(42, [Mail], null, Stop)).Token);
        Assert.Empty(_sso.Uses);

        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        workspace.Changed += () => { if (!workspace.Read().Connecting) stopped.TrySetResult(); };
        _sso.Finish.TrySetResult();
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(3), Stop);
        Assert.Equal("Sign-in complete.", workspace.Read().Message);
    }

    [Theory]
    [InlineData("disconnect")]
    [InlineData("reconnect")]
    [InlineData("expiry")]
    [InlineData("cancel")]
    public async Task StalePendingReplacementCannotChangeTheSavedConnectionOrSelection(string reason)
    {
        using var sessions = Sessions();
        await sessions.ConnectAsync(Grant(), [Online], Stop);
        using var batch = CancellationTokenSource.CreateLinkedTokenSource(Stop);
        var pending = await Assert.ThrowsAsync<EsiDuplicateException>(() =>
            sessions.ConnectAsync(Grant(suffix: "pending") with { Scopes = [Mail] }, [Mail], batch.Token));
        using var other = Sessions();
        if (reason == "disconnect") await other.DisconnectAsync(42, Stop);
        if (reason == "reconnect")
            await other.ConnectAsync(Grant(suffix: "newer"), null, Stop, sessions.AuthorizationFor(42));
        if (reason == "expiry") _clock.Now = _clock.Now.AddMinutes(20);
        if (reason == "cancel")
        {
            await batch.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.ReplaceAsync(Stop));
        }
        else await Assert.ThrowsAsync<EsiException>(() => pending.ReplaceAsync(Stop));
        var snapshot = Store().Load();
        Assert.Equal(new[] { Online }, snapshot.PreferredScopes);
        if (reason == "disconnect") Assert.Empty(snapshot.Characters);
        else Assert.Equal(reason == "reconnect" ? "refresh-newer" : "refresh-one",
            Assert.Single(snapshot.Characters).RefreshToken);
    }

    [Fact]
    public async Task WorkspaceValidatesScopeSelectionAndReconnectIdentityThenAllowsMoreCharacters()
    {
        using var sessions = Sessions();
        using var client = new EsiClient(sessions);
        using var workspace = new EsiWorkspace(sessions, client, _sso);
        await sessions.ConnectAsync(Grant(), [Online], Stop);
        Assert.False((await workspace.ConnectAsync([])).Success);
        Assert.False((await workspace.ConnectAsync(["unregistered"])).Success);
        Assert.False((await workspace.ConnectAsync([Online], 54)).Success);
        Assert.True((await workspace.ConnectAsync([Online], 42, privateWindow: true)).Success);
        var save = await _sso.Connect.Task.WaitAsync(TimeSpan.FromSeconds(3), Stop);
        Assert.True(_sso.PrivateWindow);
        Assert.False((await workspace.ConnectAsync([Online])).Success);
        workspace.RestartSignIn();
        await _sso.Restarted.Task.WaitAsync(TimeSpan.FromSeconds(3), Stop);
        Assert.True(workspace.Read().Connecting);
        await Assert.ThrowsAsync<EsiException>(() => save(Grant(43)));
        Assert.Single(workspace.Read().Characters);
        await save(Grant(42, "updated"));
        await save(Grant(43, "second"));
        Assert.Equal(2, workspace.Read().Characters.Count);
        Assert.DoesNotContain("access-", System.Text.Json.JsonSerializer.Serialize(workspace.Read()));
        Assert.DoesNotContain("refresh-", System.Text.Json.JsonSerializer.Serialize(workspace.Read()));
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        workspace.Changed += () => { if (!workspace.Read().Connecting) stopped.TrySetResult(); };
        workspace.Cancel();
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(3), Stop);
        Assert.True((await workspace.DisconnectAsync(43)).Success);
        Assert.Equal(42, Assert.Single(workspace.Read().Characters).CharacterId);
    }

    private void Sql(string text)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Database, Pooling = false }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = text;
        command.ExecuteNonQuery();
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Sso : IEveSso
    {
        public readonly TaskCompletionSource<Func<EsiGrant, Task>> Connect = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Restarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool PrivateWindow;
        public readonly List<string> Uses = [];
        public Func<string, Task<EsiGrant>> Refresh;

        public Task<EsiGrant> RefreshAsync(string refreshToken, CancellationToken cancellation)
        {
            Uses.Add(refreshToken);
            return Refresh(refreshToken);
        }

        public async Task RunAsync(IReadOnlyList<string> scopes, Func<EsiGrant, Task> connected, Action<string> status,
            EsiSignIn signIn)
        {
            PrivateWindow = signIn.PrivateWindow;
            Connect.TrySetResult(connected);
            var restart = signIn.WaitForRestartAsync(signIn.Token).AsTask();
            if (await Task.WhenAny(restart, Finish.Task) == Finish.Task) return;
            await restart;
            Restarted.TrySetResult();
            await Finish.Task.WaitAsync(signIn.Token);
        }
    }
}
