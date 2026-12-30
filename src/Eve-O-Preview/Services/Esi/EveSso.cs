using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace EveOPreview.Services.Esi;

/// <summary>Public native client. The verifier is held only for its own browser round trip.</summary>
internal sealed class EveSso : IEveSso, IDisposable
{
    internal const string ClientId = "a2910d87958541ab85bd9a3bb32427f0";
    // Must match the portal registration. Stay below the default Windows dynamic TCP range.
    internal const int CallbackPort = 37268;
    private const string DiscoveryUrl = "https://login.eveonline.com/.well-known/oauth-authorization-server";
    private const string LoginHost = "login.eveonline.com";
    private static readonly string[] Issuers = [LoginHost, "https://" + LoginHost, "https://" + LoginHost + "/"];
    private readonly HttpClient _http;
    private readonly Action<Uri, bool> _launch;
    private readonly int _port;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Metadata _metadata;
    private DateTimeOffset _retryAt;

    public EveSso() : this(EsiHttp.CreateClient(), EsiBrowser.Open, CallbackPort) { }

    internal EveSso(HttpClient http, Action<Uri, bool> launch, int port)
    {
        _http = http;
        _launch = launch;
        _port = port;
    }

    public async Task RunAsync(IReadOnlyList<string> scopes, Func<EsiGrant, Task> connected,
        Action<string> status, EsiSignIn signIn)
    {
        var requested = scopes.Distinct(StringComparer.Ordinal).ToArray();
        if (requested.Length == 0 || requested.Any(s => string.IsNullOrWhiteSpace(s) || s.Any(char.IsWhiteSpace)))
            throw new EsiException("Select at least one valid ESI permission.");

        var metadata = await WithSsoAsync(Task.FromResult, signIn.Token).ConfigureAwait(false);
        var login = new LoopbackLogin(_port, _launch);
        await login.RunAsync(metadata.Authorize, requested, async (code, verifier, redirect, token) =>
        {
            var grant = await WithSsoAsync(m => ExchangeAsync(m, new()
            {
                ["grant_type"] = "authorization_code",
                ["client_id"] = ClientId,
                ["redirect_uri"] = redirect,
                ["code"] = code,
                ["code_verifier"] = verifier
            }, token), token).ConfigureAwait(false);
            if (grant.Scopes.Any(s => s != "publicData" && !requested.Contains(s, StringComparer.Ordinal)))
                throw new EsiException("EVE returned permissions outside your selection. Check your authorized applications.");
            token.ThrowIfCancellationRequested();
            await connected(grant).ConfigureAwait(false);
            return grant.Name;
        }, status, signIn).ConfigureAwait(false);
    }

    public Task<EsiGrant> RefreshAsync(string refreshToken, CancellationToken cancellation) =>
        WithSsoAsync(m => ExchangeAsync(m, new()
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = ClientId,
            ["refresh_token"] = refreshToken
        }, cancellation), cancellation);

    // Keep SSO requests out of the ESI data cache. Serialize discovery and exchanges so that
    // even a burst of simultaneous renewals respects a single server-wide Retry-After.
    private async Task<T> WithSsoAsync<T>(Func<Metadata, Task<T>> operation, CancellationToken cancellation)
    {
        await _gate.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            var now = DateTimeOffset.UtcNow;
            if (_retryAt > now) throw RateLimited(_retryAt - now);
            if (_metadata == null || _metadata.ExpiresAt <= now)
                _metadata = await DiscoverAsync(cancellation).ConfigureAwait(false);
            return await operation(_metadata).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (EsiException) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            _retryAt = DateTimeOffset.UtcNow.AddSeconds(15);
            throw new EsiException("Could not reach EVE sign-in. Try again shortly.", retryAfter: TimeSpan.FromSeconds(15));
        }
        catch (Exception)
        {
            // Do not propagate JSON, HTTP or validation exceptions containing token material.
            throw new EsiException("The EVE sign-in response could not be verified.");
        }
        finally { _gate.Release(); }
    }

    private sealed record Metadata(Uri Authorize, Uri Token, SecurityKey[] Keys, DateTimeOffset ExpiresAt);

    private async Task<Metadata> DiscoverAsync(CancellationToken cancellation)
    {
        using var response = await _http.GetAsync(DiscoveryUrl, cancellation).ConfigureAwait(false);
        CheckResponse(response);
        using var metadata = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellation).ConfigureAwait(false));
        var root = metadata.RootElement;
        if (!Issuers.Contains(root.GetProperty("issuer").GetString())) throw InvalidToken();
        var authorize = Endpoint(root, "authorization_endpoint");
        var token = Endpoint(root, "token_endpoint");
        using var jwks = await _http.GetAsync(Endpoint(root, "jwks_uri"), cancellation).ConfigureAwait(false);
        CheckResponse(jwks);
        var set = new JsonWebKeySet(await jwks.Content.ReadAsStringAsync(cancellation).ConfigureAwait(false));
        var keys = set.Keys.Where(k => k.Use == "sig" && !string.IsNullOrEmpty(k.Kid)
            && k is { Kty: "RSA", Alg: SecurityAlgorithms.RsaSha256 }
                or { Kty: "EC", Crv: "P-256", Alg: SecurityAlgorithms.EcdsaSha256 })
            .Cast<SecurityKey>().ToArray();
        if (keys.Length == 0) throw InvalidToken();
        return new(authorize, token, keys, DateTimeOffset.UtcNow + TimeSpan.FromSeconds(
            Math.Min(CacheSeconds(response), CacheSeconds(jwks))));
    }

    private static Uri Endpoint(JsonElement root, string property)
    {
        var uri = new Uri(root.GetProperty(property).GetString(), UriKind.Absolute);
        if (uri.Scheme != Uri.UriSchemeHttps || uri.Host != LoginHost || !uri.IsDefaultPort
            || uri.UserInfo != "" || uri.Query != "" || uri.Fragment != "") throw InvalidToken();
        return uri;
    }

    private static double CacheSeconds(HttpResponseMessage response)
    {
        var cache = response.Headers.CacheControl;
        if (cache?.NoStore == true || cache?.NoCache == true) return 0;
        var lifetime = cache?.MaxAge - response.Headers.Age.GetValueOrDefault()
            ?? response.Content.Headers.Expires - DateTimeOffset.UtcNow ?? TimeSpan.FromMinutes(5);
        return Math.Clamp(lifetime.TotalSeconds, 0, 86400);
    }

    private async Task<EsiGrant> ExchangeAsync(Metadata metadata, Dictionary<string, string> form, CancellationToken cancellation)
    {
        using var content = new FormUrlEncodedContent(form);
        using var response = await _http.PostAsync(metadata.Token, content, cancellation).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
        {
            using var error = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellation).ConfigureAwait(false));
            if (error.RootElement.TryGetProperty("error", out var value) && value.GetString() == "invalid_grant"
                && form.ContainsKey("refresh_token"))
                throw new EsiException("EVE access expired or was revoked. Sign in again.", needsLogin: true);
            throw new EsiException("EVE declined the sign-in request. Check the permissions and try again.");
        }
        CheckResponse(response);
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellation).ConfigureAwait(false));
        var root = json.RootElement;
        if (!string.Equals(root.GetProperty("token_type").GetString(), "Bearer", StringComparison.OrdinalIgnoreCase))
            throw InvalidToken();
        string access = root.GetProperty("access_token").GetString();
        string refresh = root.TryGetProperty("refresh_token", out var rotated)
            ? rotated.GetString() : form.GetValueOrDefault("refresh_token");
        if (string.IsNullOrWhiteSpace(access) || string.IsNullOrWhiteSpace(refresh)) throw InvalidToken();

        var validation = await ValidateAsync(access, metadata).ConfigureAwait(false);
        if (!validation.IsValid && validation.Exception is SecurityTokenSignatureKeyNotFoundException or SecurityTokenInvalidSignatureException)
        {
            // Key rollover. Retry verification once with fresh keys, never replay the POST.
            _metadata = await DiscoverAsync(cancellation).ConfigureAwait(false);
            validation = await ValidateAsync(access, _metadata).ConfigureAwait(false);
        }
        const string prefix = "CHARACTER:EVE:";
        if (!validation.IsValid || validation.SecurityToken is not JsonWebToken jwt
            || jwt.TryGetPayloadValue<string>("azp", out var client) && client != ClientId
            || !jwt.Subject.StartsWith(prefix, StringComparison.Ordinal)
            || !long.TryParse(jwt.Subject.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out long id)
            || id <= 0 || !jwt.TryGetPayloadValue<string>("name", out var name) || string.IsNullOrWhiteSpace(name))
            throw InvalidToken();
        jwt.TryGetPayloadValue<string>("owner", out var owner);
        // IdentityModel flattens array claims. A single scope can also arrive as a string.
        var scopes = jwt.Claims.Where(c => c.Type == "scp").SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Distinct(StringComparer.Ordinal).ToArray();
        if (scopes.Length == 0) throw InvalidToken();
        return new(id, name, owner ?? "", scopes, jwt.ValidTo, access, refresh);
    }

    private static Task<TokenValidationResult> ValidateAsync(string token, Metadata metadata) =>
        new JsonWebTokenHandler().ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = metadata.Keys,
            TryAllIssuerSigningKeys = false,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256, SecurityAlgorithms.EcdsaSha256],
            ValidIssuers = Issuers,
            AudienceValidator = (audiences, _, _) => audiences != null
                && audiences.Contains(ClientId) && audiences.Contains("EVE Online"),
            RequireSignedTokens = true,
            RequireExpirationTime = true,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero,
            LogValidationExceptions = false,
            LogTokenId = false
        });

    private void CheckResponse(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode) return;
        var now = DateTimeOffset.UtcNow;
        var retry = EsiHttp.RetryAfter(response, now);
        if (retry != null || response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
        {
            _retryAt = now + (retry is { TotalSeconds: > 0 } ? retry.Value : TimeSpan.FromMinutes(1));
            throw RateLimited(_retryAt - now);
        }
        throw new EsiException("EVE sign-in is unavailable. Please try again later.");
    }

    private static EsiException RateLimited(TimeSpan delay) =>
        new("EVE sign-in is temporarily busy. Please try again later.", retryAfter: delay);
    private static EsiException InvalidToken() => new("The EVE sign-in response could not be verified.");
    public void Dispose() => _http.Dispose();
}
