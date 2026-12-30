#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EveOPreview.UI;

namespace EveOPreview.Services.Esi;

/// <summary>One access token per character in this process. Each renewal reads the latest
/// protected refresh token under the same machine-wide lock as connect and disconnect.</summary>
internal sealed class EsiSessions : IEsiAccessProvider, IDisposable
{
    private sealed record Session(SavedCharacter Saved, EsiAccess? Access = null, DateTimeOffset? Expiry = null,
        int Failures = 0, DateTimeOffset RetryAt = default, bool Refreshing = false,
        SavedCharacter? Uncommitted = null)
    {
        internal EsiCharacter Snapshot()
        {
            bool reconnect = Saved.RefreshToken == null;
            string status = Uncommitted != null ? "Storage error" : reconnect ? "Reconnect required"
                : Failures > 0 ? "Retry scheduled" : Refreshing || Access == null ? "Refreshing" : "Connected";
            return new(Saved.CharacterId, Saved.Name, Array.AsReadOnly(Saved.Scopes), Saved.LastRefresh, Expiry,
                status, reconnect);
        }
    }

    private const string StorageError = "Cannot access Esi.sqlite. Check the folder permissions and free space.";
    private readonly IEveSso _sso;
    private readonly EsiStore _store;
    private readonly TimeProvider _clock;
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<long, Session> _sessions = new();
    // Avoid blocking UI reads behind disk activity. Only worker threads take this lock.
    private readonly object _disk = new();
    private DateTime _lastWrite;
    private volatile string[]? _preferred;
    private volatile bool _loading = true, _unavailable;
    internal Task Ready { get; }
    internal event Action? Changed;

    public EsiSessions(EsiStore store, IEveSso sso) : this(store, sso, TimeProvider.System, true) { }

    internal EsiSessions(EsiStore store, IEveSso sso, TimeProvider clock, bool automatic)
    {
        (_store, _sso, _clock) = (store, sso, clock);
        Ready = Task.Run(Reload);
        if (automatic) _ = Task.Run(MaintainAsync);
    }

    public EsiSnapshot Read() => new(EsiScopes.All, _sessions.Values.Select(s => s.Snapshot()).ToArray(),
        EsiScopes.Recommended, Message: _unavailable ? StorageError : "", Loading: _loading,
        PreferredScopes: _preferred is { } scopes ? Array.AsReadOnly(scopes) : null);

    private void Reload()
    {
        try
        {
            lock (_disk)
            {
                var stamp = _store.LastWrite;
                if (!_loading && !_unavailable && _lastWrite == stamp) return;
                var (characters, preferred) = _store.Load();
                foreach (long id in _sessions.Keys.Except(characters.Select(c => c.CharacterId)))
                    _sessions.TryRemove(id, out _);
                foreach (var character in characters) Reconcile(character);
                _preferred = preferred;
                _lastWrite = stamp;
                _unavailable = false;
            }
        }
        catch { _unavailable = true; }
        _loading = false;
        Changed?.Invoke();
    }

    private Session Reconcile(SavedCharacter saved)
    {
        // Another session can rotate a refresh credential without invalidating our access token.
        if (!_sessions.TryGetValue(saved.CharacterId, out var session)
            || saved.AuthorizationId != session.Saved.AuthorizationId || saved.RefreshToken == null)
            session = new(saved);
        else if (session.Saved.LastRefresh != saved.LastRefresh || session.Saved.RefreshToken != saved.RefreshToken)
            session = session with { Saved = saved, Uncommitted = null, Failures = 0, RetryAt = default };
        _sessions[saved.CharacterId] = session;
        return session;
    }

    internal Guid? AuthorizationFor(long id) =>
        _sessions.TryGetValue(id, out var session) ? session.Saved.AuthorizationId : null;

    // Cheap preflight for optional work. GetAccessAsync still checks the latest
    // protected row under the character lease before issuing a bearer token.
    internal bool CanAccess(long characterId, IReadOnlyList<string> required) =>
        !_loading && !_unavailable && !_stop.IsCancellationRequested && required.Count > 0 &&
        _sessions.TryGetValue(characterId, out var session) && session.Uncommitted == null &&
        session.Saved.RefreshToken != null && EsiScopes.Allows(session.Saved.Scopes, required);

    internal long? FindAuthorizedCharacter(string name, long? knownId, IReadOnlyList<string> required)
    {
        // A name can outlive an identity change. Never guess between matching grants.
        SavedCharacter? match = null;
        foreach (var session in _sessions)
        {
            var saved = session.Value.Saved;
            if (!string.Equals(saved.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
            if (match != null || knownId.HasValue && saved.CharacterId != knownId) return null;
            match = saved;
        }
        return match != null && CanAccess(match.CharacterId, required) ? match.CharacterId : null;
    }

    internal Task ConnectAsync(EsiGrant grant, string[]? preferred, CancellationToken cancellation,
        Guid? reconnect = null, Action? onConnected = null) =>
        LockedAsync(grant.CharacterId, () =>
        {
            lock (_disk)
            {
                var existing = _store.Load(grant.CharacterId).Characters.SingleOrDefault();
                cancellation.ThrowIfCancellationRequested();
                if (grant.ExpiresAt <= _clock.GetUtcNow())
                    throw new EsiException("This sign-in expired. Sign in again to connect this character.");
                if (reconnect == null && existing != null)
                {
                    // Release the lease while awaiting confirmation. Replace takes it again and
                    // checks the exact authorization seen here, even across Windows sessions.
                    var expected = existing.AuthorizationId;
                    if (expected == Guid.Empty)
                        throw new EsiException("This connection could not be read. Use Reconnect to restore it.");
                    throw new EsiDuplicateException(grant.Name, async token =>
                    {
                        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, token);
                        await ConnectAsync(grant, preferred, linked.Token, expected, onConnected).ConfigureAwait(false);
                        return grant.Name;
                    });
                }
                if (reconnect.HasValue && existing?.AuthorizationId != reconnect)
                    throw new EsiException("The connection changed during sign-in. Return to EVE-O and select the character again.");
                var session = Verified(grant, Guid.NewGuid());
                _store.Save(session.Saved, preferred);
                _sessions[grant.CharacterId] = session;
                if (preferred != null) _preferred = preferred;
            }
            onConnected?.Invoke();
            Changed?.Invoke();
            return Task.FromResult(true);
        }, cancellation);

    internal Task DisconnectAsync(long id, CancellationToken cancellation) => LockedAsync(id, () =>
    {
        lock (_disk)
        {
            _store.Remove(id);
            _sessions.TryRemove(id, out _);
        }
        Changed?.Invoke();
        return Task.FromResult(true);
    }, cancellation);

    private Session Verified(EsiGrant grant, Guid authorization)
    {
        var saved = new SavedCharacter(grant.CharacterId, authorization, grant.Name, grant.Owner,
            grant.Scopes, _clock.GetUtcNow(), grant.RefreshToken);
        return new(saved, new(grant.AccessToken, authorization), grant.ExpiresAt);
    }

    private Task<T> LockedAsync<T>(long id, Func<Task<T>> action, CancellationToken cancellation) => Task.Run(async () =>
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, cancellation);
        await Ready.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            using var lease = await _store.LockAsync(id, linked.Token).ConfigureAwait(false);
            return await action().ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch (EsiException) { throw; }
        catch { throw new EsiException(StorageError); }
    }, cancellation);

    public Task<EsiAccess> GetAccessAsync(long characterId, IReadOnlyList<string> requiredScopes,
        string? rejectedAccessToken, CancellationToken cancellation) => LockedAsync(characterId, async () =>
    {
        Session session;
        lock (_disk)
        {
            var current = _store.Load(characterId).Characters.SingleOrDefault();
            if (current == null)
            {
                _sessions.TryRemove(characterId, out _);
                throw new EsiException("This character is disconnected.", needsLogin: true);
            }
            session = Reconcile(current);
        }
        var now = _clock.GetUtcNow();
        if (session.RetryAt > now)
            throw new EsiException(session.Uncommitted != null ? StorageError : "EVE sign-in will retry automatically.",
                retryAfter: session.RetryAt - now);
        if (session.Uncommitted != null)
            session = await PersistRefreshAsync(session, session.Uncommitted, session.Access, session.Expiry).ConfigureAwait(false);
        CheckPermissions(session.Saved, requiredScopes);
        if (session.Access != null && session.Access.Token != rejectedAccessToken && !Due(session, now))
            return session.Access;

        _sessions[characterId] = session with { Refreshing = true, Failures = 0 };
        Changed?.Invoke();
        var previous = session.Saved;
        EsiGrant grant;
        try
        {
            // Once the exchange starts, finish recording a rotated token even if the API caller leaves.
            grant = await _sso.RefreshAsync(previous.RefreshToken!, _stop.Token).ConfigureAwait(false);
            if (grant.CharacterId != characterId || (previous.Owner.Length > 0 && grant.Owner != previous.Owner)
                || grant.Scopes.Except(previous.Scopes).Any())
                throw new EsiException("EVE returned a different identity or permissions. Reconnect this character.", true);
        }
        catch (EsiException ex) when (ex.NeedsLogin)
        {
            await PersistRefreshAsync(session, previous with { RefreshToken = null }, null, null).ConfigureAwait(false);
            throw;
        }
        catch (EsiException ex)
        {
            Retry(session, ex.RetryAfter);
            throw;
        }
        var result = Verified(grant, previous.Scopes.Except(grant.Scopes).Any() ? Guid.NewGuid() : previous.AuthorizationId);
        await PersistRefreshAsync(session, result.Saved, result.Access, result.Expiry).ConfigureAwait(false);
        CheckPermissions(result.Saved, requiredScopes);
        return result.Access!;
    }, cancellation);

    private async Task<Session> PersistRefreshAsync(Session previous, SavedCharacter saved, EsiAccess? access, DateTimeOffset? expiry)
    {
        var committed = new Session(saved, access, expiry);
        try
        {
            // Keep the character lease during brief disk failures. Another Windows session must
            // not try to exchange the old refresh credential while the replacement is being saved.
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    lock (_disk)
                    {
                        _store.Save(saved);
                        _sessions[saved.CharacterId] = committed;
                    }
                    break;
                }
                catch when (attempt < 2)
                {
                    await Task.Delay(250 << attempt).ConfigureAwait(false);
                }
            }
        }
        catch
        {
            // Keep the rotated credential in memory and retry the write before another exchange.
            Retry(previous with { Uncommitted = saved, Access = access, Expiry = expiry }, null);
            throw new EsiException(StorageError);
        }
        Changed?.Invoke();
        return committed;
    }

    private void Retry(Session session, TimeSpan? minimum)
    {
        var now = _clock.GetUtcNow();
        var delay = TimeSpan.FromSeconds(30 << Math.Min(session.Failures, 5));
        if (minimum > delay) delay = minimum.Value;
        var until = delay >= DateTimeOffset.MaxValue - now ? DateTimeOffset.MaxValue : now + delay;
        _sessions[session.Saved.CharacterId] = session with { Failures = session.Failures + 1, RetryAt = until, Refreshing = false };
        Changed?.Invoke();
    }

    private static void CheckPermissions(SavedCharacter saved, IReadOnlyList<string> required)
    {
        if (saved.RefreshToken == null) throw new EsiException("Reconnect required", needsLogin: true);
        if (!EsiScopes.Allows(saved.Scopes, required))
            throw new EsiException("Reconnect this character to grant the required permissions.");
    }

    private static bool Due(Session session, DateTimeOffset now) => session.Uncommitted != null ||
        session.Access == null || session.Expiry <= now.AddSeconds(90 + session.Saved.CharacterId % 30);

    private async Task MaintainAsync()
    {
        try
        {
            await Ready.ConfigureAwait(false);
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30), _clock);
            do
            {
                Reload();
                foreach (var session in _sessions.Values)
                {
                    var now = _clock.GetUtcNow();
                    if (_unavailable || session.Saved.RefreshToken == null || session.RetryAt > now || !Due(session, now)) continue;
                    try { await GetAccessAsync(session.Saved.CharacterId, [], null, _stop.Token).ConfigureAwait(false); }
                    catch (EsiException) { /* Expose the per-character state and continue with the others. */ }
                    await Task.Delay(TimeSpan.FromMilliseconds(500), _clock, _stop.Token).ConfigureAwait(false);
                }
            } while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
    }

    public void Dispose() => _stop.Cancel();
}
