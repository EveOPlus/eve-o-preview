using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using EveOPreview.Services.Esi;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed partial class EsiClientTests
{
    private const string KillPath = "/universe/system_kills";
    private const string JumpPath = "/universe/system_jumps";
    private const string Kills = """
        [{"system_id":1,"npc_kills":30,"ship_kills":2,"pod_kills":1},
         {"system_id":2,"npc_kills":50,"ship_kills":1,"pod_kills":0}]
        """;
    private const string Jumps = """[{"system_id":1,"ship_jumps":21},{"system_id":3,"ship_jumps":7}]""";

    private static HttpResponseMessage Feed(string body, DateTimeOffset timestamp)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
        response.Content.Headers.LastModified = timestamp;
        return response;
    }

    private static Task<EsiClient.SystemActivitySnapshot> Activity(Fixture fixture) =>
        fixture.Client.GetSystemActivityAsync(TestContext.Current.CancellationToken);

    [Fact]
    public async Task PublicActivityMergesSparseHoursAndRevalidatesEachAtItsOwnExpiry()
    {
        using var fixture = new Fixture { Denied = true };
        var start = fixture.Now;
        var killStamp = start.AddMinutes(-5);
        var jumpStamp = start.AddMinutes(-8);
        fixture.Reply = request =>
        {
            Assert.Null(request.Headers.Authorization);
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("esi.evetech.net", request.RequestUri.Host);
            Assert.Empty(request.RequestUri.Query);
            Assert.Equal(EsiHttp.CompatibilityDate, Assert.Single(request.Headers.GetValues("X-Compatibility-Date")));
            if (request.RequestUri.AbsolutePath == KillPath)
            {
                var response = Feed(Kills, killStamp);
                response.Headers.ETag = new("\"kills\"", isWeak: true);
                response.Content.Headers.Expires = start.AddMinutes(55);
                return response;
            }
            Assert.Equal(JumpPath, request.RequestUri.AbsolutePath);
            var jumps = Feed(Jumps, jumpStamp);
            jumps.Headers.CacheControl = new() { MaxAge = TimeSpan.FromMinutes(52) };
            return jumps;
        };
        var first = await Activity(fixture);
        Assert.Null(first.Error);
        Assert.True(first.CanPersist);
        Assert.Equal(killStamp, first.KillsAsOf);
        Assert.Equal(jumpStamp, first.JumpsAsOf);
        Assert.Equal(start.AddMinutes(52), first.FreshUntil);
        Assert.Equal(3, first.Systems.Count);
        Assert.Equal(new EsiClient.SystemActivity(30, 2, 1, 21, true, true), first.Systems[1]);
        Assert.Equal(new EsiClient.SystemActivity(50, 1, 0, 0, true, false), first.Systems[2]);
        Assert.Equal(new EsiClient.SystemActivity(0, 0, 0, 7, false, true), first.Systems[3]);

        fixture.Now = first.FreshUntil.AddSeconds(-1);
        await Activity(fixture);
        Assert.Equal(2, fixture.Sends);
        fixture.Now = first.FreshUntil;
        fixture.Reply = request =>
        {
            Assert.Equal(JumpPath, request.RequestUri.AbsolutePath);
            Assert.Equal(jumpStamp, request.Headers.IfModifiedSince);
            return new(HttpStatusCode.NotModified);
        };
        var second = await Activity(fixture);
        Assert.Equal(jumpStamp, second.JumpsAsOf);
        Assert.Equal(start.AddMinutes(55), second.FreshUntil);
        Assert.Equal(21, second.Systems[1].Jumps);
        fixture.Now = second.FreshUntil;
        fixture.Reply = request =>
        {
            Assert.Equal(KillPath, request.RequestUri.AbsolutePath);
            Assert.Equal("W/\"kills\"", Assert.Single(request.Headers.IfNoneMatch).ToString());
            return Feed("[]", fixture.Now);
        };
        var third = await Activity(fixture);
        Assert.Equal(fixture.Now, third.KillsAsOf);
        Assert.False(third.Systems[1].HasKills);
        Assert.Equal(4, fixture.Sends);
        Assert.Equal(0, fixture.Grants);
    }

    [Theory]
    [InlineData("[null]")]
    [InlineData("""[{"system_id":1,"npc_kills":-1,"ship_kills":1,"pod_kills":1}]""")]
    [InlineData("""[{"system_id":1,"npc_kills":1,"ship_kills":1}]""")]
    [InlineData("""[{"system_id":1,"npc_kills":1,"ship_kills":1,"pod_kills":0},{"system_id":1,"npc_kills":2,"ship_kills":1,"pod_kills":0}]""")]
    [InlineData(null)]
    public async Task MissingTimestampOrMalformedKillsDoNotHideJumpsOrPoisonTheCache(string body)
    {
        using var fixture = new Fixture();
        fixture.Reply = request => request.RequestUri.AbsolutePath == JumpPath
            ? Feed(Jumps, fixture.Now) : body == null ? Training(Kills) : Feed(body, fixture.Now);
        var partial = await Activity(fixture);
        Assert.NotNull(partial.Error);
        Assert.Equal(default, partial.KillsAsOf);
        Assert.Equal(fixture.Now, partial.JumpsAsOf);
        Assert.False(partial.Systems[1].HasKills);
        fixture.Now = partial.FreshUntil;
        fixture.Reply = _ => Feed(Kills, fixture.Now);
        var recovered = await Activity(fixture);
        Assert.Null(recovered.Error);
        Assert.Equal(fixture.Now, recovered.KillsAsOf);
        Assert.Equal(partial.JumpsAsOf, recovered.JumpsAsOf);
        Assert.Equal(3, fixture.Sends);
    }

    [Fact]
    public async Task NoStoreOnOneFeedExcludesTheCombinedHourFromDiskAndDropsItsValidator()
    {
        using var fixture = new Fixture();
        fixture.Reply = request =>
        {
            Assert.Null(request.Headers.IfModifiedSince);
            if (request.RequestUri.AbsolutePath == KillPath) return Feed(Kills, fixture.Now);
            var jumps = Feed(Jumps, fixture.Now);
            jumps.Headers.CacheControl = new() { NoStore = true };
            return jumps;
        };
        Assert.False((await Activity(fixture)).CanPersist);
        Assert.False((await Activity(fixture)).CanPersist);
        Assert.Equal(3, fixture.Sends);
    }

    [Fact]
    public async Task ActivityHonorsCooldownPerRouteAndNeverRetriesWithAPilotToken()
    {
        using var fixture = new Fixture();
        fixture.Reply = request => request.RequestUri.AbsolutePath == KillPath
            ? new(HttpStatusCode.ServiceUnavailable) { Headers = { RetryAfter = new(TimeSpan.FromMinutes(5)) } }
            : Feed(Jumps, fixture.Now);
        var partial = await Activity(fixture);
        Assert.Equal(fixture.Now.AddMinutes(5), partial.FreshUntil);
        Assert.NotNull(partial.Error);
        Assert.Equal(21, partial.Systems[1].Jumps);
        await Activity(fixture);
        Assert.Equal(2, fixture.Sends);
        fixture.Now = fixture.Now.AddHours(1);
        fixture.Reply = _ => new(HttpStatusCode.Unauthorized);
        await Assert.ThrowsAsync<EsiException>(() => Activity(fixture));
        Assert.Equal(4, fixture.Sends);
        Assert.Equal(0, fixture.Grants);
    }

    private static Task Waypoint(Fixture fixture, bool clear) =>
        fixture.Client.PostWaypointAsync(42, 30000142, fixture.Authorization, clear, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(false, "false")]
    [InlineData(true, "true")]
    public async Task WaypointChecksTheSelectedGrantAndUsesTheRequestedRouteAction(bool clear, string expectedFlag)
    {
        using var fixture = new Fixture { ExpectedScope = "esi-ui.write_waypoint.v1", Denied = true };
        var cancellation = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            fixture.Client.PostWaypointAsync(0, 30000142, fixture.Authorization, clear, cancellation));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            fixture.Client.PostWaypointAsync(42, 0, fixture.Authorization, clear, cancellation));
        Assert.Equal(0, fixture.Grants);
        await Assert.ThrowsAsync<EsiException>(() => Waypoint(fixture, clear));
        fixture.Denied = false;
        foreach (var invalid in new[] { Guid.Empty, Guid.NewGuid() })
            await Assert.ThrowsAsync<EsiException>(() =>
                fixture.Client.PostWaypointAsync(42, 30000142, invalid, clear, cancellation));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            fixture.Client.PostWaypointAsync(42, 30000142, fixture.Authorization, clear, stop.Token));
        Assert.Equal(0, fixture.Sends);
        fixture.Reply = request =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal($"https://esi.evetech.net/ui/autopilot/waypoint?add_to_beginning=false&clear_other_waypoints={expectedFlag}&destination_id=30000142",
                request.RequestUri.AbsoluteUri);
            Assert.Equal("Bearer mock-access", request.Headers.Authorization.ToString());
            Assert.Null(request.Content);
            return new(HttpStatusCode.NoContent);
        };
        await Waypoint(fixture, clear);
        Assert.Equal(42, fixture.LastGrantCharacter);
        Assert.Equal(1, fixture.Sends);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(429)]
    [InlineData(503)]
    [InlineData(200)]
    [InlineData(302)]
    [InlineData(0)]
    public async Task WaypointFailuresDoNotReplayWritesOrExposeSecrets(int status)
    {
        foreach (bool clear in new[] { false, true })
        {
            using var fixture = new Fixture { ExpectedScope = "esi-ui.write_waypoint.v1" };
            fixture.Reply = _ => status == 0 ? throw new HttpRequestException("untrusted transport") :
                new((HttpStatusCode)status) { Content = new StringContent("untrusted body") };
            var error = await Assert.ThrowsAsync<EsiException>(() => Waypoint(fixture, clear));
            Assert.DoesNotContain("untrusted", error.ToString());
            Assert.DoesNotContain(fixture.Token, error.ToString());
            Assert.Equal(0, fixture.Refreshes);
            Assert.Equal(1, fixture.Sends);
            if (status is 429 or 503)
            {
                await Assert.ThrowsAsync<EsiException>(() => Waypoint(fixture, !clear));
                Assert.Equal(1, fixture.Sends);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WaypointRejectsOverlappingWritesForTheSamePilotAcrossBothActions(bool clear)
    {
        using var fixture = new Fixture { ExpectedScope = "esi-ui.write_waypoint.v1" };
        var pending = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Pending = pending.Task;
        var first = Waypoint(fixture, clear);
        fixture.Pending = null;
        fixture.Reply = _ => new(HttpStatusCode.NoContent);
        await Assert.ThrowsAsync<EsiException>(() => Waypoint(fixture, clear));
        await Assert.ThrowsAsync<EsiException>(() => Waypoint(fixture, !clear));
        pending.SetResult(new(HttpStatusCode.NoContent));
        await first;
        Assert.Equal(1, fixture.Sends);
        await Waypoint(fixture, !clear);
        Assert.Equal(2, fixture.Sends);
    }
}
