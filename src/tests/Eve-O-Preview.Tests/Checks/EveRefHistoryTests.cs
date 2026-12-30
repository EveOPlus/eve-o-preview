using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EveOPreview.Services.Esi;
using EveOPreview.UI;
using ICSharpCode.SharpZipLib.BZip2;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed class EveRefHistoryTests
{
    private const string Root = "https://data.everef.net/system-kills/history/";
    private static readonly DateTimeOffset End = new(2026, 12, 30, 14, 48, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Capture = End.AddMinutes(-4);
    private static readonly byte[] Previous = Compress(Report(
        (30000001, 15), (30000002, 80), (30000003, 20), (30000005, 50), (30000006, 40)));

    private static string Report(params (int System, int Npc)[] kills) =>
        JsonSerializer.Serialize(kills.Select(row => new
            { system_id = row.System, npc_kills = row.Npc, ship_kills = 1, pod_kills = 0 }));

    private static MapActivity Current(int? delta = null) => new(new Dictionary<int, SystemStats>
    {
        [30000001] = new(40, 5, 2, 10, delta),
        [30000002] = new(0, 1, 0, null, null),
        [30000003] = new(20, 0, 0, 70, null),
        [30000004] = new(25, 0, 0, 20, null),
        [30000005] = new(null, null, null, 12, null)
    }, End, End.AddSeconds(13));

    [Fact]
    public async Task ColdStartComparesOnlySharedKillsAndPreservesLiveReports()
    {
        var activity = Current();
        var handler = new Handler(uri => uri.AbsolutePath.EndsWith("index.json")
            ? Index(File(End.AddSeconds(-10)), File(Capture), File(End.AddMinutes(-38)), File(End.AddHours(-1)))
            : Archive(Previous));
        using var history = new EveRefHistory(EsiHttp.CreateClient(handler));
        var result = await history.BackfillAsync(activity, End.AddMinutes(35), TestContext.Current.CancellationToken);

        Assert.Equal(Capture, result.ArchiveCapturedAt);
        Assert.Equal(activity.KillsAsOf, result.KillsAsOf);
        Assert.Equal(activity.JumpsAsOf, result.JumpsAsOf);
        Assert.Equal(activity.Systems.Count, result.Systems.Count);
        Assert.Equal(new SystemStats(40, 5, 2, 10, 25), result.Systems[30000001]);
        Assert.Equal(-80, result.Systems[30000002].Delta);
        Assert.Equal(0, result.Systems[30000003].Delta);
        Assert.Null(result.Systems[30000004].Delta);
        Assert.Null(result.Systems[30000005].Delta);
        Assert.Null(activity.Systems[30000001].Delta);
        Assert.Equal(new[] { Root + "2026/2026-12-30/index.json",
            Root + "2026/2026-12-30/system-kills-2026-12-30_14-44-00.json.bz2" }, handler.Urls);
        Assert.All(handler.Requests, request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Null(request.Content);
            Assert.Null(request.Headers.Authorization);
            Assert.False(request.Headers.Contains("Cookie"));
            Assert.False(request.Headers.Contains("X-Compatibility-Date"));
            Assert.NotEmpty(request.Headers.UserAgent);
        });
    }

    [Fact]
    public async Task PreviousCaptureCanBeInThePreviousUtcYear()
    {
        var end = new DateTimeOffset(2026, 1, 1, 0, 12, 0, TimeSpan.Zero);
        var capture = end.AddMinutes(-28);
        var handler = new Handler(uri => uri.AbsolutePath.EndsWith("index.json")
            ? uri.AbsolutePath.Contains("2026-01-01") ? Index(File(end.AddMinutes(32))) : Index(File(capture))
            : Archive(Previous));
        using var history = new EveRefHistory(EsiHttp.CreateClient(handler));
        var activity = Current() with { KillsAsOf = end.ToOffset(TimeSpan.FromHours(-5)), JumpsAsOf = null };
        var result = await history.BackfillAsync(activity, end.AddMinutes(40), TestContext.Current.CancellationToken);
        Assert.Equal(capture, result.ArchiveCapturedAt);
        Assert.Equal(new[] { Root + "2026/2026-01-01/index.json", Root + "2025/2025-12-31/index.json",
            Root + "2025/2025-12-31/system-kills-2025-12-31_23-44-00.json.bz2" }, handler.Urls);
    }

    [Fact]
    public async Task NoDownloadWhenKillsAreUnavailableStaleOrAlreadyCompared()
    {
        var handler = new Handler(_ => new(HttpStatusCode.ServiceUnavailable));
        using var history = new EveRefHistory(EsiHttp.CreateClient(handler));
        foreach (var activity in new[] { MapActivity.Empty, Current() with { KillsAsOf = null },
            Current() with { KillsAsOf = End.AddMinutes(-91) }, Current(0) })
            Assert.Same(activity, await history.BackfillAsync(activity, End, TestContext.Current.CancellationToken));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task RejectsUnsafeNamesAndCapturesOutsideThePreviousReport()
    {
        var handler = new Handler(_ => Index(File(End.AddMinutes(-60)), File(End.AddSeconds(-10)),
            File(End.AddMinutes(10)), File(Capture, "../system-kills-2026-12-30_14-44-00.json.bz2")));
        using var history = new EveRefHistory(EsiHttp.CreateClient(handler));
        var activity = Current();
        Assert.Same(activity, await history.BackfillAsync(activity, End, TestContext.Current.CancellationToken));
        Assert.Equal(Root + "2026/2026-12-30/index.json", Assert.Single(handler.Urls));
    }

    [Theory]
    [InlineData("no-store index")]
    [InlineData("no-store archive")]
    [InlineData("broken index")]
    [InlineData("missing archive")]
    [InlineData("network failure")]
    public async Task FailedOrUncacheableResponseKeepsLiveData(string failure)
    {
        var handler = new Handler(uri =>
        {
            bool index = uri.AbsolutePath.EndsWith("index.json");
            if (failure == "broken index") return new() { Content = new StringContent("{") };
            if (!index && failure == "missing archive") return new(HttpStatusCode.NotFound);
            if (!index && failure == "network failure") throw new HttpRequestException();
            var response = index ? Index(File(Capture)) : Archive(Previous);
            if (failure == (index ? "no-store index" : "no-store archive"))
                response.Headers.CacheControl = new() { NoStore = true };
            return response;
        });
        using var history = new EveRefHistory(EsiHttp.CreateClient(handler));
        var activity = Current();
        Assert.Same(activity, await history.BackfillAsync(activity, End, TestContext.Current.CancellationToken));
        Assert.NotEmpty(handler.Requests);
    }

    [Theory]
    [InlineData("corrupt bzip2")]
    [InlineData("broken JSON")]
    [InlineData("oversized")]
    [InlineData("negative")]
    [InlineData("missing NPC")]
    [InlineData("duplicate")]
    [InlineData("unrelated")]
    [InlineData("same NPC totals")]
    public async Task InvalidOrRepeatedArchiveCannotSupplyDeltas(string reason)
    {
        byte[] data = reason switch
        {
            "corrupt bzip2" => "not bzip2"u8.ToArray(),
            "broken JSON" => Compress("{"),
            "oversized" => Compress(Report((30000001, 10)) + new string(' ', 1024 * 1024)),
            "negative" => Compress(Report((30000001, 10), (30000002, -1))),
            "missing NPC" => Compress("""[{"system_id":30000001,"ship_kills":1,"pod_kills":0}]"""),
            "duplicate" => Compress(Report((30000001, 10), (30000001, 20))),
            "unrelated" => Compress(Report((30000006, 10))),
            "same NPC totals" => Compress(Report((30000003, 20), (30000001, 40), (30000004, 25), (30000002, 0))),
            _ => throw new ArgumentException(nameof(reason))
        };
        var handler = new Handler(uri => uri.AbsolutePath.EndsWith("index.json")
            ? Index(File(Capture, size: data.Length)) : Archive(data));
        using var history = new EveRefHistory(EsiHttp.CreateClient(handler));
        var activity = Current();
        Assert.Same(activity, await history.BackfillAsync(activity, End, TestContext.Current.CancellationToken));
        Assert.Contains(handler.Urls, url => url.EndsWith(".bz2"));
    }

    [Fact]
    public async Task ClosingMapCancelsDownload()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var handler = new Handler(_ =>
        {
            cancellation.Cancel();
            throw new OperationCanceledException(cancellation.Token);
        });
        using var history = new EveRefHistory(EsiHttp.CreateClient(handler));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            history.BackfillAsync(Current(), End, cancellation.Token));
    }

    private static object File(DateTimeOffset time, string name = null, int? size = null)
    {
        name ??= FormattableString.Invariant($"system-kills-{time:yyyy-MM-dd_HH-mm-ss}.json.bz2");
        return new { name, type = "system-kills", file_time = time.UtcDateTime, size = size ?? Previous.Length,
            url = "https://untrusted.invalid/" + name };
    }

    private static HttpResponseMessage Index(params object[] files) =>
        new() { Content = new StringContent(JsonSerializer.Serialize(new { files }), Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Archive(byte[] data) => new() { Content = new ByteArrayContent(data) };

    internal static byte[] Compress(string json)
    {
        using var output = new MemoryStream();
        byte[] data = Encoding.UTF8.GetBytes(json);
        using (var zip = new BZip2OutputStream(output, 1)) zip.Write(data, 0, data.Length);
        return output.ToArray();
    }

    private sealed class Handler(Func<Uri, HttpResponseMessage> respond) : HttpMessageHandler
    {
        internal List<HttpRequestMessage> Requests { get; } = [];
        internal IEnumerable<string> Urls => Requests.Select(request => request.RequestUri.AbsoluteUri);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(respond(request.RequestUri));
        }
    }
}
