#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using EveOPreview.UI;
using ICSharpCode.SharpZipLib;
using ICSharpCode.SharpZipLib.BZip2;

namespace EveOPreview.Services.Esi;

/// <summary>Fetch a single public, universe-wide baseline when the map missed the previous
/// ESI refresh. The dedicated client never receives a character, token or system ID.</summary>
internal sealed class EveRefHistory : IDisposable
{
    private const int MaxBytes = 1024 * 1024;
    private readonly HttpClient _http;

    public EveRefHistory() : this(EsiHttp.CreateClient()) { }
    internal EveRefHistory(HttpClient http) => _http = http;
    public void Dispose() => _http.Dispose();

    private sealed record Index([property: JsonPropertyName("files")] Entry[] Files);
    private sealed record Entry([property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("file_time")] DateTimeOffset CapturedAt,
        [property: JsonPropertyName("type")] string Type);

    // Last-Modified marks the start of the current ESI cache interval. A scrape
    // during the hour *before* that refresh likely observed the previous report.
    // Allow for scrape latency at either boundary. This is still an estimate.
    internal static bool IsPriorCapture(DateTimeOffset refresh, DateTimeOffset capture) =>
        (refresh - capture).TotalSeconds is >= 30 and <= 3570;

    internal async Task<MapActivity> BackfillAsync(MapActivity activity, DateTimeOffset now, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (activity.KillsAsOf is not { } refresh || activity.Stale(HuntMode.Ratters, now) ||
            activity.HasDelta() || !activity.Systems.Values.Any(x => x.Npc.HasValue))
            return activity;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            var capture = await FindAsync(refresh.ToUniversalTime(), timeout.Token).ConfigureAwait(false);
            if (capture == null) return activity;
            var bytes = await DownloadAsync(DirectoryUrl(capture.Value) + FileName(capture.Value), timeout.Token)
                .ConfigureAwait(false);
            if (bytes == null) return activity;
            var rows = Decode(bytes, timeout.Token);
            if (rows is not { Length: > 0 and <= 20000 } || !EsiClient.ValidKills(rows)) return activity;

            var systems = new Dictionary<int, SystemStats>(activity.Systems);
            bool changed = false;
            foreach (var row in rows)
            {
                if (row.SystemId > int.MaxValue || !systems.TryGetValue((int)row.SystemId, out var current) ||
                    current.Npc is not int npc) continue;
                int delta = npc - row.NpcKills;
                changed |= delta != 0;
                systems[(int)row.SystemId] = current with { Delta = delta };
            }
            // A repeated universe snapshot cannot establish an hour of zero change.
            return changed ? activity with { Systems = systems, ArchiveCapturedAt = capture } : activity;
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { return activity; }
        catch (Exception e) when (e is HttpRequestException or IOException or JsonException or SharpZipBaseException
            or InvalidDataException or IndexOutOfRangeException or ArgumentException or OverflowException)
        {
            return activity;
        }
    }

    private async Task<DateTimeOffset?> FindAsync(DateTimeOffset refresh, CancellationToken cancellation)
    {
        // The first UTC hour can straddle two daily indexes, including New Year.
        for (var day = refresh; day.Date >= refresh.AddHours(-1).Date; day = day.AddDays(-1))
        {
            var bytes = await DownloadAsync(DirectoryUrl(day) + "index.json", cancellation).ConfigureAwait(false);
            if (bytes == null) continue;
            var files = JsonSerializer.Deserialize<Index>(bytes)?.Files;
            if (files == null) continue;
            // Never follow URLs or paths supplied by the index.
            var best = files.Where(file => file is { Type: "system-kills" } &&
                    file.CapturedAt.UtcDateTime.Date == day.Date && IsPriorCapture(refresh, file.CapturedAt) &&
                    file.Name == FileName(file.CapturedAt.ToUniversalTime()))
                .MaxBy(file => file.CapturedAt);
            if (best != null) return best.CapturedAt.ToUniversalTime();
        }
        return null;
    }

    private static string DirectoryUrl(DateTimeOffset utc) =>
        FormattableString.Invariant($"https://data.everef.net/system-kills/history/{utc:yyyy}/{utc:yyyy-MM-dd}/");

    private static string FileName(DateTimeOffset utc) =>
        FormattableString.Invariant($"system-kills-{utc:yyyy-MM-dd_HH-mm-ss}.json.bz2");

    private async Task<byte[]?> DownloadAsync(string url, CancellationToken cancellation)
    {
        using var response = await _http.GetAsync(url, cancellation).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        if (response.Headers.CacheControl?.NoStore == true || response.Headers.Vary.Contains("*")) return null;
        return await response.Content.ReadAsByteArrayAsync(cancellation).ConfigureAwait(false);
    }

    private static EsiClient.KillRow[]? Decode(byte[] bytes, CancellationToken cancellation)
    {
        using var input = new BZip2InputStream(new MemoryStream(bytes, writable: false));
        using var output = new MemoryStream();
        var buffer = new byte[16384];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            if (output.Length + read > MaxBytes) return null;
            output.Write(buffer, 0, read);
        }
        return JsonSerializer.Deserialize<EsiClient.KillRow[]>(output.GetBuffer().AsSpan(0, (int)output.Length));
    }
}
