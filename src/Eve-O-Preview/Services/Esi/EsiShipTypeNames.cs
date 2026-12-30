#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using EveOPreview.Services.StaticData;

namespace EveOPreview.Services.Esi;

/// <summary>Resolve hull types across pilots without ever handling character credentials or ship nicknames.</summary>
internal sealed class EsiShipTypeNames : IDisposable
{
    private const string Group = "universe-names";
    private readonly StaticDataService? _data;
    private readonly HttpClient _http;
    private readonly EsiRateLimits _limits;
    private readonly Func<DateTimeOffset> _now;
    private readonly Dictionary<long, Entry> _cache = new();
    private readonly SemaphoreSlim[] _slots = Enumerable.Range(0, 8).Select(_ => new SemaphoreSlim(1, 1)).ToArray();
    private sealed record Entry(int? Build, string? Name, DateTimeOffset FreshUntil);
    private sealed record PublicName([property: JsonPropertyName("id")] long Id,
        [property: JsonPropertyName("category")] string Category, [property: JsonPropertyName("name")] string Name);

    public EsiShipTypeNames(StaticDataService staticData)
        : this(staticData, EsiHttp.CreateClient(), EsiHttp.Limits, () => DateTimeOffset.UtcNow) { }

    internal EsiShipTypeNames(StaticDataService? data, HttpClient http, EsiRateLimits limits, Func<DateTimeOffset> now)
        => (_data, _http, _limits, _now) = (data, http, limits, now);

    public async Task<string?> GetNameAsync(long typeId, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (typeId <= 0) return null;
        // Waiting pilots share the completed lookup. Cancelling a waiter leaves the active lookup alone.
        var slot = _slots[typeId % _slots.Length];
        await slot.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            var build = _data?.Build;
            var now = _now();
            lock (_cache)
            {
                if (_cache.TryGetValue(typeId, out var entry) && entry.Build == build && entry.FreshUntil > now)
                    return entry.Name;
                _cache.Remove(typeId);
            }
            if (build != null && LocalName(typeId) is { } local)
            {
                Store(typeId, new(build, local, DateTimeOffset.MaxValue));
                return local;
            }
            if (_limits.Remaining(0, Group, now) != null) return null;
            return await PublicNameAsync(typeId, build, cancellation).ConfigureAwait(false);
        }
        finally { slot.Release(); }
    }

    private string? LocalName(long typeId)
    {
        try
        {
            using var doc = _data?.ReadRecord("types", typeId.ToString(CultureInfo.InvariantCulture));
            if (doc != null && doc.RootElement.TryGetProperty("_key", out var key) && key.TryGetInt64(out var id)
                && id == typeId && doc.RootElement.TryGetProperty("name", out var names)
                && names.TryGetProperty("en", out var english)) return ValidName(english.GetString());
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or Microsoft.Data.Sqlite.SqliteException
            or InvalidOperationException or InvalidCastException or ArgumentOutOfRangeException or OverflowException)
        {
            // The optional installed record is unreadable. Use the same public fallback as a missing type.
        }
        return null;
    }

    private async Task<string?> PublicNameAsync(long typeId, int? build, CancellationToken cancellation)
    {
        try
        {
            using var request = EsiHttp.CreateRequest(HttpMethod.Post, "/universe/names");
            request.Headers.AcceptLanguage.ParseAdd("en");
            request.Content = new StringContent(FormattableString.Invariant($"[{typeId}]"), Encoding.UTF8, "application/json");
            using var response = await _http.SendAsync(request, cancellation).ConfigureAwait(false);
            var now = _now();
            _limits.Observe(0, Group, response, now);
            if (response.StatusCode == HttpStatusCode.OK)
            {
                var bytes = await response.Content.ReadAsByteArrayAsync(cancellation).ConfigureAwait(false);
                if (JsonSerializer.Deserialize<PublicName[]>(bytes) is [{ Category: "inventory_type" } item]
                    && item.Id == typeId && ValidName(item.Name) is { } name)
                {
                    // This is a POST. Refetch on expiry instead of assuming conditional GET semantics.
                    if (EsiCachePolicy.Read(response, now, TimeSpan.FromDays(1)) is { } policy && policy.FreshUntil > now)
                        Store(typeId, new(build, name, policy.FreshUntil));
                    return name;
                }
            }
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { }
        catch (Exception ex) when (ex is HttpRequestException or JsonException) { }

        // Avoid repeating a missing or malformed lookup on every preview poll. Server cooldowns take precedence.
        var failedAt = _now();
        if (_limits.Remaining(0, Group, failedAt) == null)
            Store(typeId, new(build, null, failedAt.AddMinutes(1)));
        return null;
    }

    private static string? ValidName(string? name) =>
        string.IsNullOrWhiteSpace(name) || name.Length > 256 || name.Any(char.IsControl) ? null : name.Trim();

    private void Store(long id, Entry entry)
    {
        lock (_cache)
        {
            if (_cache.Count >= 512) _cache.Remove(_cache.MinBy(pair => pair.Value.FreshUntil).Key);
            _cache[id] = entry;
        }
    }

    public void Dispose()
    {
        _http.Dispose();
        lock (_cache) _cache.Clear();
    }
}
