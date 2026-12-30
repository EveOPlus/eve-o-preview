#nullable enable
using System;
using System.Net.Http;

namespace EveOPreview.Services.Esi;

/// <summary>Shared ESI response freshness. Each operation owns its cache key and revalidation rules.</summary>
internal static class EsiCachePolicy
{
    internal static (DateTimeOffset FreshUntil, TimeSpan Lifetime)? Read(HttpResponseMessage response,
        DateTimeOffset now, TimeSpan fallbackLifetime)
    {
        var headers = response.Headers;
        var policy = headers.CacheControl;
        if (policy?.NoStore == true || headers.Vary.Contains("*")) return null;
        var date = headers.Date ?? now;
        var lifetime = policy?.NoCache == true ? TimeSpan.Zero :
            policy?.MaxAge ?? response.Content.Headers.Expires - date ?? fallbackLifetime;
        var age = headers.Age ?? TimeSpan.Zero;
        if (now - date > age) age = now - date;
        var remaining = lifetime > age ? lifetime - age : TimeSpan.Zero;
        return (remaining > DateTimeOffset.MaxValue - now ? DateTimeOffset.MaxValue : now + remaining, lifetime);
    }
}
