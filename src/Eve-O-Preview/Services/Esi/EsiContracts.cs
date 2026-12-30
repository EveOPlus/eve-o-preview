#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace EveOPreview.Services.Esi;

// Only verified token responses may cross this boundary. Never log or bind these objects.
internal sealed record EsiGrant(long CharacterId, string Name, string Owner, string[] Scopes,
    DateTimeOffset ExpiresAt, string AccessToken, string RefreshToken)
{
    public override string ToString() => nameof(EsiGrant);
}

internal sealed record EsiAccess(string Token, Guid AuthorizationId)
{
    public override string ToString() => nameof(EsiAccess);
}

internal interface IEveSso
{
    Task RunAsync(IReadOnlyList<string> scopes, Func<EsiGrant, Task> connected,
        Action<string> status, EsiSignIn signIn);
    Task<EsiGrant> RefreshAsync(string refreshToken, CancellationToken cancellation);
}

// A batch spans multiple browser attempts. Coalesce pending retries and keep them
// local to this batch so a late click cannot start a different sign-in.
internal sealed class EsiSignIn(CancellationToken parent, bool privateWindow) : IDisposable
{
    private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(parent);
    private readonly Channel<bool> _restarts = Channel.CreateBounded<bool>(1);
    internal bool PrivateWindow { get; } = privateWindow;
    internal CancellationToken Token => _stop.Token;
    internal void Restart() => _restarts.Writer.TryWrite(true);
    internal ValueTask<bool> WaitForRestartAsync(CancellationToken cancellation) => _restarts.Reader.ReadAsync(cancellation);
    internal void Cancel() => _stop.Cancel();
    public void Dispose() => _stop.Dispose();
}

internal interface IEsiAccessProvider
{
    Task<EsiAccess> GetAccessAsync(long characterId, IReadOnlyList<string> requiredScopes,
        string? rejectedAccessToken, CancellationToken cancellation);
}

// Messages must be suitable for display. Do not include response bodies or raw exception messages.
internal class EsiException(string message, bool needsLogin = false, TimeSpan? retryAfter = null)
    : Exception(message)
{
    public bool NeedsLogin { get; } = needsLogin;
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

// Keep the pending grant behind an in-process action. Only the message crosses into the receipt.
internal sealed class EsiDuplicateException(string name, Func<CancellationToken, Task<string>> replaceAsync)
    : EsiException($"{name} is already connected. Replace this connection, choose another character or use Reconnect.")
{
    internal Func<CancellationToken, Task<string>> ReplaceAsync { get; } = replaceAsync;
}
