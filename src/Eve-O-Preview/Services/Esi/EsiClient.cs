#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace EveOPreview.Services.Esi;

/// <summary>Typed ESI operations. Keep paths, scopes, rate groups and
/// fallback TTLs together in each typed method, as specified by ESI's OpenAPI schema.</summary>
internal sealed partial class EsiClient : IDisposable
{
    private readonly IEsiAccessProvider _access;
    private readonly HttpClient _http;
    private readonly EsiRateLimits _limits;
    private readonly Func<DateTimeOffset> _now;
    private readonly Dictionary<(long Character, string Path), Cached> _cache = new();
    // Serialize overlapping requests for the same character without an unbounded lock map.
    private readonly SemaphoreSlim[] _slots = Enumerable.Range(0, 16).Select(_ => new SemaphoreSlim(1, 1)).ToArray();
    private readonly SemaphoreSlim _publicSlot = new(1, 1);

    private sealed record Cached(Guid Authorization, object Value, DateTimeOffset FreshUntil,
        TimeSpan Lifetime, EntityTagHeaderValue? ETag, DateTimeOffset? LastModified, bool CanPersist);

    public EsiClient(IEsiAccessProvider access)
        : this(access, EsiHttp.CreateClient(), EsiHttp.Limits, () => DateTimeOffset.UtcNow) { }

    internal EsiClient(IEsiAccessProvider access, HttpClient http, EsiRateLimits limits, Func<DateTimeOffset> now)
        => (_access, _http, _limits, _now) = (access, http, limits, now);

    // Ignore login counts and timestamps. The connection check only needs this one field.
    private sealed record OnlineStatus([property: JsonRequired, JsonPropertyName("online")] bool Online);

    public async Task<bool> GetOnlineAsync(long characterId, CancellationToken cancellation)
    {
        var status = await GetAsync<OnlineStatus>(characterId, FormattableString.Invariant($"/characters/{characterId}/online"),
            "char-location", EsiScopes.ReadOnline, TimeSpan.FromMinutes(1), cancellation).ConfigureAwait(false);
        return status.Online;
    }

    // Validate during deserialization, before the shared cache accepts a value or its validators.
    internal sealed record CharacterLocation(
        [property: JsonRequired, JsonPropertyName("solar_system_id")] long SolarSystemId,
        [property: JsonPropertyName("station_id")] long? StationId = null,
        [property: JsonPropertyName("structure_id")] long? StructureId = null) : IJsonOnDeserialized
    {
        [JsonIgnore] public bool IsDocked => StationId.HasValue || StructureId.HasValue;
        [JsonIgnore] internal DateTimeOffset RequestedAt { get; init; }

        public void OnDeserialized()
        {
            if (SolarSystemId <= 0 || StationId is <= 0 || StructureId is <= 0) throw new JsonException();
        }
    }

    public Task<CharacterLocation> GetLocationAsync(long characterId, CancellationToken cancellation) =>
        GetAsync<CharacterLocation>(characterId, FormattableString.Invariant($"/characters/{characterId}/location"),
            "char-location", EsiScopes.ReadLocation, TimeSpan.FromSeconds(5), cancellation);

    // The thumbnail needs the hull type only. Never retain the ship's name or item ID.
    private sealed record CharacterShip([property: JsonRequired, JsonPropertyName("ship_type_id")] long ShipTypeId)
        : IJsonOnDeserialized
    {
        public void OnDeserialized()
        {
            if (ShipTypeId <= 0) throw new JsonException();
        }
    }

    public async Task<long> GetShipTypeIdAsync(long characterId, CancellationToken cancellation)
    {
        var ship = await GetAsync<CharacterShip>(characterId, FormattableString.Invariant($"/characters/{characterId}/ship"),
            "char-location", EsiScopes.ReadShipType, TimeSpan.FromSeconds(5), cancellation).ConfigureAwait(false);
        return ship.ShipTypeId;
    }

    public async Task<IReadOnlyList<long>> GetImplantsAsync(long characterId, CancellationToken cancellation)
    {
        var ids = await GetAsync<long[]>(characterId, FormattableString.Invariant($"/characters/{characterId}/implants"),
            "char-detail", EsiScopes.ReadImplants, TimeSpan.FromMinutes(2), cancellation,
            static values => values.All(id => id > 0)).ConfigureAwait(false);
        return Array.AsReadOnly(ids);
    }

    internal sealed record Skill(
        [property: JsonRequired, JsonPropertyName("skill_id")] long SkillId,
        [property: JsonRequired, JsonPropertyName("trained_skill_level")] int TrainedSkillLevel,
        [property: JsonRequired, JsonPropertyName("active_skill_level")] int ActiveSkillLevel,
        [property: JsonRequired, JsonPropertyName("skillpoints_in_skill")] long SkillpointsInSkill);

    internal sealed record CharacterSkills(
        [property: JsonRequired, JsonPropertyName("total_sp")] long TotalSp,
        [property: JsonPropertyName("unallocated_sp")] long? UnallocatedSp,
        [property: JsonRequired, JsonPropertyName("skills")] Skill[] Skills);

    public async Task<CharacterSkills> GetSkillsAsync(long characterId, CancellationToken cancellation)
    {
        var result = await GetAsync<CharacterSkills>(characterId, FormattableString.Invariant($"/characters/{characterId}/skills"),
            "char-detail", EsiScopes.ReadSkills, TimeSpan.FromMinutes(1), cancellation,
            static data => data.TotalSp >= 0 && data.UnallocatedSp is null or >= 0 && data.Skills != null &&
                data.Skills.All(skill => skill is
                {
                    SkillId: > 0, SkillpointsInSkill: >= 0,
                    TrainedSkillLevel: >= 0 and <= 5, ActiveSkillLevel: >= 0 and <= 5
                })).ConfigureAwait(false);
        // Callers can reorder their copy without mutating the cached snapshot.
        return result with { Skills = (Skill[])result.Skills.Clone() };
    }

    internal sealed record QueueEntry(
        [property: JsonRequired, JsonPropertyName("skill_id")] long SkillId,
        [property: JsonRequired, JsonPropertyName("queue_position")] int QueuePosition,
        [property: JsonRequired, JsonPropertyName("finished_level")] int FinishedLevel,
        [property: JsonPropertyName("start_date")] DateTimeOffset? StartDate = null,
        [property: JsonPropertyName("finish_date")] DateTimeOffset? FinishDate = null,
        [property: JsonPropertyName("training_start_sp")] long? TrainingStartSp = null,
        [property: JsonPropertyName("level_start_sp")] long? LevelStartSp = null,
        [property: JsonPropertyName("level_end_sp")] long? LevelEndSp = null);

    public async Task<IReadOnlyList<QueueEntry>> GetSkillQueueAsync(long characterId, CancellationToken cancellation)
    {
        // Paused queues can omit dates and SP. Completed entries may remain until the next login.
        var queue = await GetAsync<QueueEntry[]>(characterId, FormattableString.Invariant($"/characters/{characterId}/skillqueue"),
            "char-detail", EsiScopes.ReadSkillQueue, TimeSpan.FromMinutes(1), cancellation,
            static entries => entries.All(entry => entry is
            {
                SkillId: > 0, QueuePosition: >= 0, FinishedLevel: >= 1 and <= 5,
                TrainingStartSp: null or >= 0, LevelStartSp: null or >= 0, LevelEndSp: null or >= 0
            })).ConfigureAwait(false);
        return Array.AsReadOnly(queue);
    }

    private async Task<T> GetAsync<T>(long id, string path, string group, IReadOnlyList<string> scopes,
        TimeSpan fallbackLifetime, CancellationToken cancellation, Func<T, bool>? isValid = null) where T : class
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(id);
        if (scopes.Count == 0) throw new ArgumentException("Authenticated operations must declare their scopes.", nameof(scopes));
        return (T)(await ReadAsync(id, path, group, scopes, fallbackLifetime, cancellation, isValid).ConfigureAwait(false)).Value;
    }

    // Character zero is reserved for public requests. They never acquire an access
    // token, block a pilot's location check or retry a 401 with credentials.
    private async Task<Cached> ReadAsync<T>(long id, string path, string group, IReadOnlyList<string> scopes,
        TimeSpan fallbackLifetime, CancellationToken cancellation, Func<T, bool>? isValid,
        bool requireLastModified = false) where T : class
    {
        var slot = id == 0 ? _publicSlot : _slots[id % _slots.Length];
        await slot.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            // Check the active grant and required scopes even on a fresh cache hit.
            var access = id == 0 ? null : await _access.GetAccessAsync(id, scopes, null, cancellation).ConfigureAwait(false);
            var authorization = access?.AuthorizationId ?? Guid.Empty;
            var key = (id, path);
            Cached? cached;
            lock (_cache)
            {
                cached = _cache.GetValueOrDefault(key);
                if (cached != null && cached.Authorization != authorization)
                {
                    _cache.Remove(key);
                    cached = null;
                }
            }
            if (cached != null && cached.FreshUntil > _now()) return cached;

            for (int attempt = 0; ; attempt++)
            {
                if (_limits.Remaining(id, group, _now()) is { } remaining) throw Cooldown(remaining);
                using var request = EsiHttp.CreateRequest(HttpMethod.Get, path);
                if (access != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access.Token);
                if (cached?.ETag != null) request.Headers.IfNoneMatch.Add(cached.ETag);
                else if (cached?.LastModified != null) request.Headers.IfModifiedSince = cached.LastModified;

                var requestedAt = _now();
                using var response = await _http.SendAsync(request, cancellation).ConfigureAwait(false);
                var now = _now();
                _limits.Observe(id, group, response, now);
                T value;
                if (response.StatusCode == HttpStatusCode.NotModified && cached != null)
                    value = (T)cached.Value;
                else if (response.StatusCode == HttpStatusCode.OK)
                {
                    cached = null; // A 200 replaces all metadata, including missing validators.
                    if (requireLastModified && response.Content.Headers.LastModified == null) throw new JsonException();
                    value = JsonSerializer.Deserialize<T>(await response.Content.ReadAsByteArrayAsync(cancellation)
                        .ConfigureAwait(false)) ?? throw new JsonException();
                    if (isValid != null && !isValid(value)) throw new JsonException();
                }
                else
                {
                    if (_limits.Remaining(id, group, now) is { } delay) throw Cooldown(delay);
                    if (access == null) throw new EsiException($"Public ESI data returned HTTP {(int)response.StatusCode}.");
                    if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
                    {
                        var refreshed = await _access.GetAccessAsync(id, scopes, access.Token, cancellation).ConfigureAwait(false);
                        RequireSameGrant(access, refreshed);
                        access = refreshed;
                        continue;
                    }
                    throw response.StatusCode switch
                    {
                        HttpStatusCode.Unauthorized => new EsiException("EVE rejected the renewed connection. Reconnect this character.", needsLogin: true),
                        HttpStatusCode.Forbidden => new EsiException("EVE denied access. Review this character's permissions."),
                        _ => new EsiException($"ESI returned HTTP {(int)response.StatusCode}. Try again later.")
                    };
                }

                // Reopening the map can hit a cached position from before a logged jump.
                // Only an HTTP response (including revalidation) advances the observation.
                object result = value is CharacterLocation location ? location with { RequestedAt = requestedAt } : value;
                return Store(key, authorization, response, result, now, cached, fallbackLifetime);
            }
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        { throw new EsiException("ESI timed out. Try again later."); }
        catch (HttpRequestException)
        { throw new EsiException("Could not reach ESI. Check your connection and try again."); }
        catch (JsonException)
        { throw new EsiException("ESI returned an invalid response. Try again later."); }
        finally { slot.Release(); }
    }

    private static void RequireSameGrant(EsiAccess original, EsiAccess current)
    {
        if (original.AuthorizationId != current.AuthorizationId)
            throw new EsiException("Character access changed. Check the connection again.");
    }

    private Cached Store((long Character, string Path) key, Guid authorization, HttpResponseMessage response,
        object value, DateTimeOffset now, Cached? previous, TimeSpan fallbackLifetime)
    {
        // A 304 may omit cache metadata. Keep the original lifetime and validators in that case.
        var policy = EsiCachePolicy.Read(response, now, previous?.Lifetime ?? fallbackLifetime);
        var entry = new Cached(authorization, value, policy?.FreshUntil ?? now, policy?.Lifetime ?? TimeSpan.Zero,
            response.Headers.ETag ?? previous?.ETag, response.Content.Headers.LastModified ?? previous?.LastModified,
            key.Character == 0 && policy.HasValue);
        lock (_cache)
        {
            if (policy == null)
            {
                _cache.Remove(key);
                return entry;
            }
            if (_cache.Count >= 512 && !_cache.ContainsKey(key))
                _cache.Remove(_cache.MinBy(p => p.Value.FreshUntil).Key);
            return _cache[key] = entry;
        }
    }

    private static EsiException Cooldown(TimeSpan delay) => new(
        $"ESI is temporarily unavailable. Try again in {Math.Ceiling(delay.TotalSeconds):0} seconds.", retryAfter: delay);

    public void Dispose()
    {
        _http.Dispose();
        lock (_cache) _cache.Clear();
    }
}
