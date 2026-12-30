#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;

namespace EveOPreview.Services.Esi;

internal static class EsiHttp
{
    private static readonly Uri Origin = new("https://esi.evetech.net/");
    internal const string CompatibilityDate = "2026-11-19";
    internal static readonly string UserAgent =
        $"Eve-O-Preview-Plus/{typeof(EsiHttp).Assembly.GetName().Version} (Eve-O Preview Plus; +https://github.com/EveOPlus/eve-o-preview)";

    // Public identity requests and authenticated requests share the legacy IP error budget.
    internal static readonly EsiRateLimits Limits = new();

    internal static HttpClient CreateClient() => CreateClient(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        MaxConnectionsPerServer = 4,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli
    });

    internal static HttpClient CreateClient(HttpMessageHandler handler)
    {
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(20),
            MaxResponseContentBufferSize = 1024 * 1024
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        return client;
    }

    // Only host-side operation implementations construct paths. No redirect, caller-supplied
    // authority, or default Authorization header may carry a token to a different service.
    internal static HttpRequestMessage CreateRequest(HttpMethod method, string path)
    {
        if (!path.StartsWith('/') || path.StartsWith("//", StringComparison.Ordinal) || path.Contains('\\')
            || path.Contains('#') || !Uri.TryCreate(Origin, path, out var uri) || !Origin.IsBaseOf(uri))
            throw new ArgumentException("Expected a path on the ESI service.", nameof(path));
        var request = new HttpRequestMessage(method, uri);
        request.Headers.UserAgent.ParseAdd(UserAgent);
        request.Headers.Add("X-Compatibility-Date", CompatibilityDate);
        request.Headers.Accept.ParseAdd("application/json");
        return request;
    }

    internal static TimeSpan? RetryAfter(HttpResponseMessage response, DateTimeOffset now)
    {
        var retry = response.Headers.RetryAfter;
        var duration = retry?.Delta ?? retry?.Date - now;
        if (duration is null) return null;
        if (duration <= TimeSpan.Zero) return TimeSpan.Zero;
        return duration > DateTimeOffset.MaxValue - now ? DateTimeOffset.MaxValue - now : duration;
    }
}

/// <summary>
/// Legacy errors can block every ESI route. Newer routes share a rolling budget per
/// rate-limit group and character (zero denotes public traffic). Never sleep on the UI
/// thread or keep queued operations alive for a possibly long Retry-After.
/// </summary>
internal sealed class EsiRateLimits
{
    private readonly object _gate = new();
    private readonly Dictionary<(long Id, string Group), DateTimeOffset> _blocked = new();
    private readonly Dictionary<string, string> _groups = new(StringComparer.Ordinal);
    private DateTimeOffset _all;

    internal TimeSpan? Remaining(long id, string group, DateTimeOffset now)
    {
        lock (_gate)
        {
            var until = Max(_all, _blocked.GetValueOrDefault((id, _groups.GetValueOrDefault(group, group))));
            return until > now ? until - now : null;
        }
    }

    internal void Observe(long id, string group, HttpResponseMessage response, DateTimeOffset now)
    {
        string? Header(string key) => response.Headers.TryGetValues(key, out var values) ? values.FirstOrDefault() : null;
        int? Number(string key) => int.TryParse(Header(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : null;

        int code = (int)response.StatusCode;
        var retry = EsiHttp.RetryAfter(response, now);
        var reportedGroup = Header("X-Ratelimit-Group");
        var delay = TimeSpan.Zero;
        if (code == 429 || code >= 500 || (code >= 400 && retry.HasValue))
            delay = retry is { TotalSeconds: > 0 } ? retry.Value : TimeSpan.FromSeconds(code is 429 or 520 ? 60 : 5);
        else if (Number("X-Ratelimit-Remaining") is int left)
            delay = Pace(left, Header("X-Ratelimit-Limit"));

        lock (_gate)
        {
            int? errorsLeft = Number("X-ESI-Error-Limit-Remain");
            int? resetSeconds = Number("X-ESI-Error-Limit-Reset");
            if (code == 420 || errorsLeft <= 5 || (code >= 400 && errorsLeft == null && resetSeconds.HasValue))
            {
                var reset = TimeSpan.FromSeconds(Math.Max(1, resetSeconds ?? 60));
                _all = Max(_all, now + (retry > reset ? retry.Value : reset));
            }

            if (!string.IsNullOrWhiteSpace(reportedGroup)) _groups[group] = reportedGroup;
            if (delay <= TimeSpan.Zero) return;
            if (_blocked.Count >= 256)
                foreach (var pair in _blocked.Where(p => p.Value <= now).ToArray()) _blocked.Remove(pair.Key);
            var key = (id, _groups.GetValueOrDefault(group, group));
            _blocked[key] = Max(_blocked.GetValueOrDefault(key), now + delay);
        }
    }

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;

    private static TimeSpan Pace(int left, string? limit)
    {
        // The next successful GET costs two tokens. Slow down in the last 5% of the
        // advertised window rather than driving the bucket all the way to a 429.
        var parts = limit?.Split('/');
        if (parts is not [var size, { Length: >= 2 } window]
            || !int.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out var tokens)
            || !int.TryParse(window.AsSpan(0, window.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var units)
            || units is < 1 or > 1440 || window[^1] is not ('m' or 'h'))
            return TimeSpan.FromSeconds(left < 2 ? 60 : left <= 5 ? 5 : 0);
        if (left > Math.Max(5, tokens / 20)) return TimeSpan.Zero;
        var span = window[^1] == 'h' ? TimeSpan.FromHours(units) : TimeSpan.FromMinutes(units);
        return span / Math.Max(1, left / 2);
    }
}
