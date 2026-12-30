#nullable enable
using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace EveOPreview.Services.Esi;

internal sealed partial class EsiClient
{
    // Both feeds are sparse. Keep row presence distinct from an unavailable feed
    // (default timestamp), particularly for systems outside the ESI coverage area.
    internal readonly record struct SystemActivity(int NpcKills, int ShipKills, int PodKills, int Jumps,
        bool HasKills, bool HasJumps);

    internal sealed record SystemActivitySnapshot(
        IReadOnlyDictionary<long, SystemActivity> Systems, DateTimeOffset KillsAsOf,
        DateTimeOffset JumpsAsOf, DateTimeOffset FreshUntil, string? Error = null, bool CanPersist = true);

    internal sealed record KillRow(
        [property: JsonRequired, JsonPropertyName("system_id")] long SystemId,
        [property: JsonRequired, JsonPropertyName("npc_kills")] int NpcKills,
        [property: JsonRequired, JsonPropertyName("ship_kills")] int ShipKills,
        [property: JsonRequired, JsonPropertyName("pod_kills")] int PodKills);

    private sealed record JumpRow(
        [property: JsonRequired, JsonPropertyName("system_id")] long SystemId,
        [property: JsonRequired, JsonPropertyName("ship_jumps")] int Jumps);

    internal static bool ValidKills(KillRow[] rows) =>
        rows.All(r => r is { SystemId: > 0, NpcKills: >= 0, ShipKills: >= 0, PodKills: >= 0 }) &&
        rows.DistinctBy(r => r.SystemId).Count() == rows.Length;

    public async Task<SystemActivitySnapshot> GetSystemActivityAsync(CancellationToken cancellation)
    {
        // Last-Modified ends the observed hour. Expires and validators differ
        // between the two datasets, even when retrieved on the same map refresh.
        var (kills, killError) = await ReadFeedAsync<KillRow>("/universe/system_kills",
            ValidKills).ConfigureAwait(false);
        var (jumps, jumpError) = await ReadFeedAsync<JumpRow>("/universe/system_jumps",
            rows => rows.All(r => r is { SystemId: > 0, Jumps: >= 0 }) &&
                rows.DistinctBy(r => r.SystemId).Count() == rows.Length).ConfigureAwait(false);
        if (killError != null && jumpError != null)
            throw killError.RetryAfter > (jumpError.RetryAfter ?? TimeSpan.Zero) ? killError : jumpError;

        var activity = new Dictionary<long, SystemActivity>();
        if (kills?.Value is KillRow[] killRows)
            foreach (var row in killRows)
                activity.Add(row.SystemId, new(row.NpcKills, row.ShipKills, row.PodKills, 0, true, false));
        if (jumps?.Value is JumpRow[] jumpRows)
            foreach (var row in jumpRows)
                activity[row.SystemId] = activity.GetValueOrDefault(row.SystemId) with { Jumps = row.Jumps, HasJumps = true };

        var failed = killError ?? jumpError;
        var now = _now();
        var delay = failed?.RetryAfter is { TotalMinutes: > 1 } wait ? wait : TimeSpan.FromMinutes(1);
        var retryAt = delay > DateTimeOffset.MaxValue - now ? DateTimeOffset.MaxValue : now + delay;
        var killExpiry = kills?.FreshUntil ?? retryAt;
        var jumpExpiry = jumps?.FreshUntil ?? retryAt;
        return new(activity.ToFrozenDictionary(), kills?.LastModified ?? default, jumps?.LastModified ?? default,
            killExpiry < jumpExpiry ? killExpiry : jumpExpiry, failed?.Message,
            kills?.CanPersist != false && jumps?.CanPersist != false);

        async Task<(Cached? Data, EsiException? Error)> ReadFeedAsync<T>(string path, Func<T[], bool> valid)
        {
            try
            {
                // No rate group in the pinned schema. Keep route-specific backoff
                // until a group is reported, sharing the global IP error budget.
                var feed = await ReadAsync(0, path, path, [], TimeSpan.FromHours(1),
                    cancellation, valid, requireLastModified: true).ConfigureAwait(false);
                return (feed, null);
            }
            catch (EsiException ex) { return (null, ex); }
        }
    }

    private readonly HashSet<long> _pendingWaypoints = [];

    // Only Set destination replaces the route. EVE may have applied either action
    // before a response was lost, so never replay the POST.
    public async Task PostWaypointAsync(long characterId, long solarSystemId, Guid authorizationId,
        bool clearOtherWaypoints, CancellationToken cancellation)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(characterId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(solarSystemId);
        const string group = "ui";
        const string uncertain = "Waypoint status unknown. Check your route in EVE before trying again.";
        lock (_pendingWaypoints)
            if (!_pendingWaypoints.Add(characterId))
                throw new EsiException("A waypoint request is already in progress for this character.");
        try
        {
            cancellation.ThrowIfCancellationRequested();
            var access = await _access.GetAccessAsync(characterId, EsiScopes.WriteWaypoint, null, cancellation)
                .ConfigureAwait(false);
            if (authorizationId == Guid.Empty || access.AuthorizationId != authorizationId)
                throw new EsiException("Character access changed. Check the connection again.");
            if (_limits.Remaining(characterId, group, _now()) is { } wait) throw Cooldown(wait);

            string clear = clearOtherWaypoints ? "true" : "false";
            using var request = EsiHttp.CreateRequest(HttpMethod.Post, FormattableString.Invariant(
                $"/ui/autopilot/waypoint?add_to_beginning=false&clear_other_waypoints={clear}&destination_id={solarSystemId}"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access.Token);
            cancellation.ThrowIfCancellationRequested();
            using var response = await _http.SendAsync(request, cancellation).ConfigureAwait(false);
            var now = _now();
            _limits.Observe(characterId, group, response, now);
            if (response.StatusCode == HttpStatusCode.NoContent) return;

            var retry = _limits.Remaining(characterId, group, now);
            throw response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => new EsiException("EVE rejected the connection. Reconnect this character.", needsLogin: true),
                HttpStatusCode.Forbidden => new EsiException("EVE denied access. Check the waypoint permission."),
                _ when (int)response.StatusCode is >= 400 and < 500 => retry.HasValue ? Cooldown(retry.Value) :
                    new EsiException($"ESI rejected the waypoint (HTTP {(int)response.StatusCode})."),
                _ => new EsiException(uncertain, retryAfter: retry)
            };
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        { throw new EsiException(uncertain); }
        catch (HttpRequestException) { throw new EsiException(uncertain); }
        finally { lock (_pendingWaypoints) _pendingWaypoints.Remove(characterId); }
    }
}
