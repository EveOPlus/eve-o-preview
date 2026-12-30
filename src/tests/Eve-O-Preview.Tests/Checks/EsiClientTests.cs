using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using EveOPreview.Services.Esi;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed partial class EsiClientTests
{
    [Theory]
    [InlineData("https://example.org/online")]
    [InlineData("//example.org/online")]
    [InlineData("/\\example.org/online")]
    [InlineData("/online#fragment")]
    public void OperationsCannotChooseAnAlternateOrigin(string input)
    {
        Assert.Throws<ArgumentException>(() => EsiHttp.CreateRequest(HttpMethod.Get, input));
    }

    [Fact]
    public async Task OnlineRequestIsScopedAndKeepsTheTokenOutOfUrlsAndDefaults()
    {
        using var fixture = new Fixture();
        using var client = EsiHttp.CreateClient();
        Assert.Equal(EsiHttp.UserAgent, client.DefaultRequestHeaders.UserAgent.ToString());
        Assert.Null(client.DefaultRequestHeaders.Authorization);
        Assert.Contains($"Eve-O-Preview-Plus/{typeof(EsiClient).Assembly.GetName().Version}", EsiHttp.UserAgent);
        Assert.Contains("Eve-O Preview Plus", EsiHttp.UserAgent);
        Assert.Contains("https://github.com/EveOPlus/eve-o-preview", EsiHttp.UserAgent);
        fixture.Reply = request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("https://esi.evetech.net/characters/42/online", request.RequestUri.AbsoluteUri);
            Assert.Equal("Bearer mock-access", request.Headers.Authorization.ToString());
            Assert.Equal(EsiHttp.UserAgent, request.Headers.UserAgent.ToString());
            Assert.Equal("2026-11-19", Assert.Single(request.Headers.GetValues("X-Compatibility-Date")));
            return Online();
        };
        Assert.True(await fixture.Check());
        Assert.True(await fixture.Check());
        Assert.Equal(1, fixture.Sends);
        Assert.Equal(2, fixture.Grants); // Once per read, including cache hits.
        fixture.Denied = true;
        await Assert.ThrowsAsync<EsiException>(() => fixture.Check());
        Assert.Equal(1, fixture.Sends);
        fixture.Denied = false;
        fixture.Authorization = Guid.NewGuid();
        fixture.Reply = request =>
        {
            Assert.Empty(request.Headers.IfNoneMatch);
            return Online(false);
        };
        Assert.False(await fixture.Check());
        Assert.Equal(2, fixture.Sends);
    }

    [Fact]
    public async Task LocationTracksStationStructureAndUndockWithItsOwnScopeAndFiveSecondCache()
    {
        using var fixture = new Fixture();
        Assert.True(await fixture.Check());
        fixture.ExpectedScope = "esi-location.read_location.v1";
        fixture.Reply = request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("https://esi.evetech.net/characters/42/location", request.RequestUri.AbsoluteUri);
            Assert.Equal("Bearer mock-access", request.Headers.Authorization.ToString());
            Assert.Empty(request.Headers.IfNoneMatch);
            return Location("""{"solar_system_id":30000142,"station_id":60003760}""");
        };
        var station = await fixture.Position();
        Assert.Equal(fixture.Now, station.RequestedAt);
        Assert.Equal(30000142L, station.SolarSystemId);
        Assert.True(station.IsDocked);
        Assert.Equal(60003760L, station.StationId);
        Assert.Null(station.StructureId);
        fixture.Now = fixture.Now.AddSeconds(4);
        fixture.Denied = true;
        await Assert.ThrowsAsync<EsiException>(() => fixture.Position());
        fixture.Denied = false;
        Assert.Equal(station, await fixture.Position());
        Assert.Equal(2, fixture.Sends);
        fixture.Now = fixture.Now.AddSeconds(1);
        fixture.Reply = _ => Location("""{"solar_system_id":30000144,"structure_id":1000000000001}""");
        var structure = await fixture.Position();
        Assert.Equal(fixture.Now, structure.RequestedAt);
        Assert.Equal(30000144L, structure.SolarSystemId);
        Assert.True(structure.IsDocked);
        Assert.Null(structure.StationId);
        Assert.Equal(1000000000001L, structure.StructureId);
        fixture.Now = fixture.Now.AddSeconds(5);
        fixture.Reply = _ => Location("""{"solar_system_id":30000144}""");
        var space = await fixture.Position();
        Assert.Equal(structure.SolarSystemId, space.SolarSystemId);
        Assert.False(space.IsDocked);
        Assert.Null(space.StationId);
        Assert.Null(space.StructureId);
        Assert.Equal(4, fixture.Sends);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"solar_system_id":null}""")]
    [InlineData("""{"solar_system_id":"30000142"}""")]
    [InlineData("""{"solar_system_id":1.5}""")]
    [InlineData("""{"solar_system_id":0}""")]
    [InlineData("""{"solar_system_id":-1}""")]
    [InlineData("""{"solar_system_id":30000142,"station_id":0}""")]
    [InlineData("""{"solar_system_id":30000142,"structure_id":-1}""")]
    [InlineData("""{"solar_system_id":30000142,"structure_id":"invalid"}""")]
    public async Task InvalidLocationNeverEntersTheCache(string body)
    {
        using var fixture = new Fixture { ExpectedScope = "esi-location.read_location.v1" };
        fixture.Reply = _ => Location(body);
        await Assert.ThrowsAsync<EsiException>(() => fixture.Position());
        fixture.Reply = request =>
        {
            Assert.Empty(request.Headers.IfNoneMatch);
            return Location("""{"solar_system_id":30000142}""");
        };
        Assert.Equal(30000142L, (await fixture.Position()).SolarSystemId);
        Assert.Equal(2, fixture.Sends);
    }

    [Fact]
    public async Task ShipTypeChecksItsOwnScopeAndCachesOnlyTheHullTypeForFiveSeconds()
    {
        using var fixture = new Fixture { ExpectedScope = "esi-location.read_ship_type.v1" };
        fixture.Reply = request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("https://esi.evetech.net/characters/42/ship", request.RequestUri.AbsoluteUri);
            Assert.Equal("Bearer mock-access", request.Headers.Authorization.ToString());
            return Ship("""{"ship_type_id":587,"ship_name":"Custom name","ship_item_id":1000000000001}""");
        };
        Assert.Equal(587L, await fixture.ShipTypeId());
        fixture.Now = fixture.Now.AddSeconds(4);
        fixture.Denied = true;
        await Assert.ThrowsAsync<EsiException>(() => fixture.ShipTypeId());
        fixture.Denied = false;
        Assert.Equal(587L, await fixture.ShipTypeId());
        Assert.Equal(1, fixture.Sends);
        fixture.Now = fixture.Now.AddSeconds(1);
        fixture.Reply = request =>
        {
            Assert.Equal("\"ship\"", Assert.Single(request.Headers.IfNoneMatch).ToString());
            return Ship("""{"ship_type_id":670}""");
        };
        Assert.Equal(670L, await fixture.ShipTypeId());
        Assert.Equal(2, fixture.Sends);
    }

    [Theory]
    [InlineData("""{"ship_name":"Custom name","ship_item_id":1000000000001}""")]
    [InlineData("""{"ship_type_id":null}""")]
    [InlineData("""{"ship_type_id":"587"}""")]
    [InlineData("""{"ship_type_id":1.5}""")]
    [InlineData("""{"ship_type_id":0}""")]
    [InlineData("""{"ship_type_id":-1}""")]
    public async Task InvalidShipTypeCannotPopulateTheCache(string body)
    {
        using var fixture = new Fixture { ExpectedScope = "esi-location.read_ship_type.v1" };
        fixture.Reply = _ => Ship(body);
        var error = await Assert.ThrowsAsync<EsiException>(() => fixture.ShipTypeId());
        Assert.DoesNotContain("Custom name", error.ToString());
        fixture.Reply = request =>
        {
            Assert.Empty(request.Headers.IfNoneMatch);
            return Ship("""{"ship_type_id":587}""");
        };
        Assert.Equal(587L, await fixture.ShipTypeId());
        Assert.Equal(2, fixture.Sends);
    }

    [Fact]
    public async Task ImplantsCheckPermissionOnEveryReadAndRevalidateAfterTwoMinutes()
    {
        using var fixture = new Fixture { ExpectedScope = "esi-clones.read_implants.v1" };
        fixture.Reply = request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("https://esi.evetech.net/characters/42/implants", request.RequestUri.AbsoluteUri);
            Assert.Equal("Bearer mock-access", request.Headers.Authorization.ToString());
            return Implants("[10208,10209]");
        };
        var ids = await fixture.ImplantIds();
        Assert.Equal(new long[] { 10208, 10209 }, ids);
        Assert.Throws<NotSupportedException>(() => { ((IList<long>)ids)[0] = 1; });
        fixture.Now = fixture.Now.AddSeconds(119);
        fixture.Denied = true;
        await Assert.ThrowsAsync<EsiException>(() => fixture.ImplantIds());
        fixture.Denied = false;
        Assert.Equal(new long[] { 10208, 10209 }, await fixture.ImplantIds());
        Assert.Equal(1, fixture.Sends);
        fixture.Now = fixture.Now.AddSeconds(1);
        fixture.Reply = request =>
        {
            Assert.Equal("\"implants\"", Assert.Single(request.Headers.IfNoneMatch).ToString());
            return Implants("[]");
        };
        Assert.Empty(await fixture.ImplantIds());
        Assert.Empty(await fixture.ImplantIds());
        Assert.Equal(2, fixture.Sends);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[null]")]
    [InlineData("[10208,0]")]
    [InlineData("[-1]")]
    [InlineData("[1.5]")]
    [InlineData("""["10208"]""")]
    public async Task MalformedImplantsNeverEnterTheCache(string body)
    {
        using var fixture = new Fixture { ExpectedScope = "esi-clones.read_implants.v1" };
        fixture.Reply = _ => Implants(body);
        await Assert.ThrowsAsync<EsiException>(() => fixture.ImplantIds());
        fixture.Reply = request =>
        {
            Assert.Empty(request.Headers.IfNoneMatch);
            return Implants("[10208]");
        };
        Assert.Equal(10208L, Assert.Single(await fixture.ImplantIds()));
        Assert.Equal(2, fixture.Sends);
    }

    [Fact]
    public async Task SkillsKeepTrainedAndActiveLevelsSeparateAndProtectTheCachedArray()
    {
        using var fixture = new Fixture { ExpectedScope = "esi-skills.read_skills.v1" };
        fixture.Reply = request =>
        {
            Assert.Equal("/characters/42/skills", request.RequestUri.AbsolutePath);
            return Training("""
                {"total_sp":3000000000,"unallocated_sp":7000,"skills":[
                    {"skill_id":3300,"trained_skill_level":5,"active_skill_level":4,"skillpoints_in_skill":256000},
                    {"skill_id":3301,"trained_skill_level":0,"active_skill_level":1,"skillpoints_in_skill":0}
                ]}
                """);
        };
        var skills = await fixture.Skills();
        Assert.Equal(3000000000L, skills.TotalSp);
        Assert.Equal(7000L, skills.UnallocatedSp);
        Assert.Equal(new EsiClient.Skill(3300, 5, 4, 256000), skills.Skills[0]);
        Assert.Equal(new EsiClient.Skill(3301, 0, 1, 0), skills.Skills[1]);
        Array.Reverse(skills.Skills);
        fixture.Now = fixture.Now.AddSeconds(59);
        fixture.Denied = true;
        await Assert.ThrowsAsync<EsiException>(() => fixture.Skills());
        fixture.Denied = false;
        Assert.Equal(3300L, (await fixture.Skills()).Skills[0].SkillId);
        Assert.Equal(1, fixture.Sends);
        fixture.Now = fixture.Now.AddSeconds(1);
        fixture.Reply = _ => Training("""{"total_sp":0,"skills":[]}""");
        Assert.Null((await fixture.Skills()).UnallocatedSp);
        Assert.Equal(2, fixture.Sends);
    }

    [Fact]
    public async Task QueuePreservesCompletedAndPausedEntriesAndRequiresOnlyItsOwnScope()
    {
        using var fixture = new Fixture { ExpectedScope = "esi-skills.read_skillqueue.v1" };
        fixture.Reply = request =>
        {
            Assert.Equal("/characters/42/skillqueue", request.RequestUri.AbsolutePath);
            return Training("""
                [
                    {"skill_id":3300,"queue_position":0,"finished_level":1,"finish_date":"2026-11-19T11:00:00Z"},
                    {"skill_id":3300,"queue_position":1,"finished_level":2,
                     "start_date":"2026-11-19T11:00:00Z","finish_date":"2026-11-19T13:00:00Z",
                     "training_start_sp":500,"level_start_sp":250,"level_end_sp":1415},
                    {"skill_id":3301,"queue_position":2,"finished_level":5}
                ]
                """);
        };
        var queue = await fixture.SkillQueue();
        Assert.Equal(new EsiClient.QueueEntry(3300, 0, 1, FinishDate: fixture.Now.AddHours(-1)), queue[0]);
        Assert.Equal(new EsiClient.QueueEntry(3300, 1, 2, fixture.Now.AddHours(-1), fixture.Now.AddHours(1), 500, 250, 1415), queue[1]);
        Assert.Equal(new EsiClient.QueueEntry(3301, 2, 5), queue[2]);
        Assert.Throws<NotSupportedException>(() => { ((IList<EsiClient.QueueEntry>)queue)[0] = queue[1]; });
        fixture.Now = fixture.Now.AddSeconds(59);
        fixture.Denied = true;
        await Assert.ThrowsAsync<EsiException>(() => fixture.SkillQueue());
        fixture.Denied = false;
        Assert.Equal(queue, await fixture.SkillQueue());
        Assert.Equal(1, fixture.Sends);
        fixture.Now = fixture.Now.AddSeconds(1);
        fixture.Reply = _ => Training("[]");
        Assert.Empty(await fixture.SkillQueue());
        Assert.Equal(2, fixture.Sends);
    }

    [Theory]
    [InlineData("""{"skills":[]}""")]
    [InlineData("""{"total_sp":0,"skills":null}""")]
    [InlineData("""{"total_sp":0,"skills":[null]}""")]
    [InlineData("""{"total_sp":0,"skills":[],"unallocated_sp":-1}""")]
    [InlineData("""{"total_sp":0,"skills":[{"skill_id":1,"trained_skill_level":0,"skillpoints_in_skill":0}]}""")]
    [InlineData("""{"total_sp":0,"skills":[{"skill_id":1,"trained_skill_level":6,"active_skill_level":0,"skillpoints_in_skill":0}]}""")]
    public async Task MalformedSkillsNeverEnterTheCache(string body)
    {
        using var fixture = new Fixture { ExpectedScope = "esi-skills.read_skills.v1" };
        fixture.Reply = _ => Training(body);
        await Assert.ThrowsAsync<EsiException>(() => fixture.Skills());
        fixture.Reply = _ => Training("""{"total_sp":0,"skills":[]}""");
        Assert.Empty((await fixture.Skills()).Skills);
        Assert.Equal(2, fixture.Sends);
    }

    [Theory]
    [InlineData("[null]")]
    [InlineData("""[{"skill_id":1,"finished_level":1}]""")]
    [InlineData("""[{"skill_id":0,"queue_position":0,"finished_level":1}]""")]
    [InlineData("""[{"skill_id":1,"queue_position":-1,"finished_level":1}]""")]
    [InlineData("""[{"skill_id":1,"queue_position":0,"finished_level":0}]""")]
    [InlineData("""[{"skill_id":1,"queue_position":0,"finished_level":1,"level_end_sp":-1}]""")]
    [InlineData("""[{"skill_id":1,"queue_position":0,"finished_level":1,"start_date":"bad-date"}]""")]
    public async Task MalformedQueuesNeverEnterTheCache(string body)
    {
        using var fixture = new Fixture { ExpectedScope = "esi-skills.read_skillqueue.v1" };
        fixture.Reply = _ => Training(body);
        await Assert.ThrowsAsync<EsiException>(() => fixture.SkillQueue());
        fixture.Reply = _ => Training("[]");
        Assert.Empty(await fixture.SkillQueue());
        Assert.Equal(2, fixture.Sends);
    }

    [Fact]
    public async Task SkillsQueueAndImplantsShareTheCharacterDetailBudget()
    {
        using var fixture = new Fixture { ExpectedScope = "esi-skills.read_skills.v1" };
        fixture.Reply = _ => new(HttpStatusCode.TooManyRequests)
        {
            Headers = { RetryAfter = new(TimeSpan.FromSeconds(12)) }
        };
        await Assert.ThrowsAsync<EsiException>(() => fixture.Skills());
        fixture.ExpectedScope = "esi-skills.read_skillqueue.v1";
        var queue = await Assert.ThrowsAsync<EsiException>(() => fixture.SkillQueue());
        Assert.Equal(TimeSpan.FromSeconds(12), queue.RetryAfter);
        fixture.ExpectedScope = "esi-clones.read_implants.v1";
        await Assert.ThrowsAsync<EsiException>(() => fixture.ImplantIds());
        Assert.Equal(1, fixture.Sends);
    }

    [Fact]
    public async Task OnlineCooldownAppliesToLocationAndShipButLeavesImplantsAvailable()
    {
        using var fixture = new Fixture();
        fixture.Reply = _ => new(HttpStatusCode.TooManyRequests)
        {
            Headers = { RetryAfter = new(TimeSpan.FromSeconds(12)) }
        };
        await Assert.ThrowsAsync<EsiException>(() => fixture.Check());
        fixture.ExpectedScope = "esi-location.read_location.v1";
        var error = await Assert.ThrowsAsync<EsiException>(() => fixture.Position());
        Assert.Equal(TimeSpan.FromSeconds(12), error.RetryAfter);
        fixture.ExpectedScope = "esi-location.read_ship_type.v1";
        var shipError = await Assert.ThrowsAsync<EsiException>(() => fixture.ShipTypeId());
        Assert.Equal(TimeSpan.FromSeconds(12), shipError.RetryAfter);
        Assert.Equal(1, fixture.Sends);
        fixture.ExpectedScope = "esi-clones.read_implants.v1";
        fixture.Reply = _ => Implants("[]");
        Assert.Empty(await fixture.ImplantIds());
        Assert.Equal(2, fixture.Sends);
    }

    [Fact]
    public async Task RevalidationPreservesWeakTagAndReusesValueAcrossTokenRenewal()
    {
        using var fixture = new Fixture();
        fixture.Reply = _ =>
        {
            var result = Online();
            result.Headers.CacheControl = new() { MaxAge = TimeSpan.FromSeconds(60) };
            result.Headers.Age = TimeSpan.FromSeconds(20);
            result.Content.Headers.Expires = fixture.Now.AddHours(1);
            return result;
        };
        Assert.True(await fixture.Check());
        fixture.Now = fixture.Now.AddSeconds(39);
        fixture.Token = "replacement";
        Assert.True(await fixture.Check());
        Assert.Equal(1, fixture.Sends);
        fixture.Reply = request =>
        {
            Assert.Equal("replacement", request.Headers.Authorization.Parameter);
            Assert.Equal("W/\"online\"", Assert.Single(request.Headers.IfNoneMatch).ToString());
            return new(HttpStatusCode.NotModified);
        };
        fixture.Now = fixture.Now.AddSeconds(1);
        Assert.True(await fixture.Check());
        fixture.Now = fixture.Now.AddSeconds(59);
        Assert.True(await fixture.Check());
        Assert.Equal(2, fixture.Sends);
        fixture.Now = fixture.Now.AddSeconds(1);
        Assert.True(await fixture.Check());
        Assert.Equal(3, fixture.Sends);
    }

    [Fact]
    public async Task ExpiresAndLastModifiedAreFallbacksAndNoStoreDiscardsValidators()
    {
        using var fixture = new Fixture();
        var lastModified = fixture.Now.AddHours(-1);
        fixture.Reply = _ =>
        {
            var result = Online();
            result.Headers.ETag = null;
            result.Content.Headers.Expires = fixture.Now.AddMinutes(3);
            result.Content.Headers.LastModified = lastModified;
            return result;
        };
        Assert.True(await fixture.Check());
        fixture.Now = fixture.Now.AddMinutes(2);
        Assert.True(await fixture.Check());
        Assert.Equal(1, fixture.Sends);
        fixture.Now = fixture.Now.AddMinutes(1);
        fixture.Reply = request =>
        {
            Assert.Equal(lastModified, request.Headers.IfModifiedSince);
            var result = Online(false);
            result.Headers.CacheControl = new() { NoStore = true };
            return result;
        };
        Assert.False(await fixture.Check());
        fixture.Reply = request =>
        {
            Assert.Empty(request.Headers.IfNoneMatch);
            Assert.Null(request.Headers.IfModifiedSince);
            var result = Online();
            result.Headers.CacheControl = new() { NoCache = true };
            return result;
        };
        Assert.True(await fixture.Check());
        fixture.Reply = _ => Online(false);
        Assert.False(await fixture.Check());
        Assert.Equal(4, fixture.Sends);
    }

    [Fact]
    public async Task DuplicateReadsWaitForOneResponseAndCancellingAWaiterDoesNotCancelIt()
    {
        using var fixture = new Fixture();
        var pending = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Pending = pending.Task;
        var first = fixture.Check();
        var second = fixture.Check();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var cancelled = fixture.Client.GetOnlineAsync(42, stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        pending.SetResult(Online());
        Assert.True(await first);
        Assert.True(await second);
        Assert.Equal(1, fixture.Sends);
    }

    [Theory]
    [InlineData(401, 2, true)]
    [InlineData(403, 1, false)]
    [InlineData(302, 1, false)]
    [InlineData(200, 1, false)]
    public async Task RejectedOrInvalidResultsNeverLoopOrExposeBodies(int status, int sends, bool needsLogin)
    {
        using var fixture = new Fixture();
        fixture.Reply = _ => new((HttpStatusCode)status) { Content = new StringContent("{\"secret\":\"untrusted-body\"}") };
        var error = await Assert.ThrowsAsync<EsiException>(() => fixture.Check());
        Assert.Equal(needsLogin, error.NeedsLogin);
        Assert.DoesNotContain("untrusted-body", error.ToString());
        Assert.DoesNotContain("mock-access", error.ToString());
        Assert.Equal(sends, fixture.Sends);
        Assert.Equal(sends - 1, fixture.Refreshes);
    }

    [Fact]
    public async Task UnauthorizedReadCanRetryWithOneRenewedToken()
    {
        using var fixture = new Fixture();
        fixture.Reply = request => request.Headers.Authorization.Parameter == "renewed"
            ? Online() : new(HttpStatusCode.Unauthorized);
        Assert.True(await fixture.Check());
        Assert.Equal(1, fixture.Refreshes);
        Assert.Equal(2, fixture.Sends);
    }

    [Fact]
    public async Task AReplacedGrantCannotReplayAnEarlierRequest()
    {
        using var fixture = new Fixture();
        fixture.Reply = _ =>
        {
            fixture.Authorization = Guid.NewGuid();
            return new(HttpStatusCode.Unauthorized);
        };
        var error = await Assert.ThrowsAsync<EsiException>(() => fixture.Check());
        Assert.False(error.NeedsLogin);
        Assert.Equal(1, fixture.Sends);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SuccessfulResponseUsesOneGrantCheckAndNewGrantsIgnoreOldCache(bool revalidate)
    {
        using var fixture = new Fixture();
        if (revalidate)
        {
            Assert.True(await fixture.Check());
            fixture.Now = fixture.Now.AddMinutes(1);
        }
        fixture.Reply = _ => revalidate ? new(HttpStatusCode.NotModified) : Online();
        Assert.True(await fixture.Check());
        Assert.Equal(revalidate ? 2 : 1, fixture.Sends);
        Assert.Equal(fixture.Sends, fixture.Grants);
        fixture.Authorization = Guid.NewGuid();
        fixture.Reply = _ => Online(false);
        Assert.False(await fixture.Check());
        Assert.Equal(0, fixture.Refreshes);
        Assert.Equal(revalidate ? 3 : 2, fixture.Sends);
    }

    [Fact]
    public async Task OversizedAndFailedResponsesDoNotReachThePageOrTheCache()
    {
        using var fixture = new Fixture();
        fixture.Reply = _ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[1024 * 1024 + 1]) };
        await Assert.ThrowsAsync<EsiException>(() => fixture.Check());
        fixture.Reply = _ => throw new HttpRequestException("untrusted transport details");
        var error = await Assert.ThrowsAsync<EsiException>(() => fixture.Check());
        Assert.DoesNotContain("untrusted", error.ToString());
        fixture.Reply = _ => Online();
        Assert.True(await fixture.Check());
        Assert.Equal(3, fixture.Sends);
    }

    [Theory]
    [InlineData(429, 77)]
    [InlineData(503, 77)]
    [InlineData(520, 60)]
    public async Task ServerCooldownBlocksTheAffectedCharacterOnly(int status, int seconds)
    {
        using var fixture = new Fixture();
        fixture.Reply = _ =>
        {
            var error = new HttpResponseMessage((HttpStatusCode)status);
            if (status == 429) error.Headers.RetryAfter = new(TimeSpan.FromSeconds(seconds));
            if (status == 503) error.Headers.RetryAfter = new(fixture.Now.AddSeconds(seconds));
            return error;
        };
        var original = await Assert.ThrowsAsync<EsiException>(() => fixture.Check());
        Assert.Equal(TimeSpan.FromSeconds(seconds), original.RetryAfter);
        fixture.Reply = _ => Online();
        Assert.True(await fixture.Check(43));
        fixture.Now = fixture.Now.AddSeconds(seconds - 1);
        var delayed = await Assert.ThrowsAsync<EsiException>(() => fixture.Check());
        Assert.Equal(TimeSpan.FromSeconds(1), delayed.RetryAfter);
        Assert.Equal(2, fixture.Sends);
        fixture.Now = fixture.Now.AddSeconds(1);
        Assert.True(await fixture.Check());
    }

    [Fact]
    public async Task LowErrorBudgetBlocksOtherCharactersButAllowsFreshCache()
    {
        using var fixture = new Fixture();
        fixture.Reply = _ =>
        {
            var response = Online();
            response.Headers.Add("X-ESI-Error-Limit-Remain", "4");
            response.Headers.Add("X-ESI-Error-Limit-Reset", "42");
            return response;
        };
        Assert.True(await fixture.Check());
        Assert.True(await fixture.Check());
        var error = await Assert.ThrowsAsync<EsiException>(() => fixture.Check(43));
        Assert.Equal(TimeSpan.FromSeconds(42), error.RetryAfter);
        Assert.Equal(1, fixture.Sends);
    }

    [Fact]
    public void GroupHeadersPaceTheAffectedBudgetBeforeAnError()
    {
        var limits = new EsiRateLimits();
        using var result = Online();
        result.Headers.Add("X-Ratelimit-Limit", "1200/15m");
        result.Headers.Add("X-Ratelimit-Group", "char-location");
        result.Headers.Add("X-Ratelimit-Remaining", "4");
        var now = DateTimeOffset.UtcNow;
        limits.Observe(42, "char-location", result, now);
        Assert.Equal(TimeSpan.FromSeconds(450), limits.Remaining(42, "char-location", now));
        Assert.Null(limits.Remaining(42, "char-skills", now));
        Assert.Null(limits.Remaining(43, "char-location", now));
    }

    private static HttpResponseMessage Online(bool online = true)
    {
        var result = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(online ? "{\"online\":true}" : "{\"online\":false}")
        };
        result.Headers.ETag = new EntityTagHeaderValue("\"online\"", isWeak: true);
        return result;
    }

    private static HttpResponseMessage Location(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body),
        Headers = { ETag = new EntityTagHeaderValue("\"location\"") }
    };

    private static HttpResponseMessage Ship(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body),
        Headers = { ETag = new EntityTagHeaderValue("\"ship\"") }
    };

    private static HttpResponseMessage Implants(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body),
        Headers = { ETag = new EntityTagHeaderValue("\"implants\"") }
    };

    private static HttpResponseMessage Training(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private sealed class Fixture : IEsiAccessProvider, IDisposable
    {
        public EsiClient Client { get; }
        public int Sends, Grants, Refreshes;
        public long LastGrantCharacter;
        public bool Denied;
        public string Token = "mock-access";
        public string ExpectedScope = "esi-location.read_online.v1";
        public Guid Authorization = Guid.NewGuid();
        public DateTimeOffset Now = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);
        public Func<HttpRequestMessage, HttpResponseMessage> Reply = _ => Online();
        public Task<HttpResponseMessage> Pending;

        public Fixture() => Client = new(this, EsiHttp.CreateClient(new Handler(this)), new(), () => Now);
        public void Dispose() => Client.Dispose();
        public Task<bool> Check(long id = 42) => Client.GetOnlineAsync(id, TestContext.Current.CancellationToken);
        public Task<EsiClient.CharacterLocation> Position() => Client.GetLocationAsync(42, TestContext.Current.CancellationToken);
        public Task<long> ShipTypeId() => Client.GetShipTypeIdAsync(42, TestContext.Current.CancellationToken);
        public Task<IReadOnlyList<long>> ImplantIds() => Client.GetImplantsAsync(42, TestContext.Current.CancellationToken);
        public Task<EsiClient.CharacterSkills> Skills() => Client.GetSkillsAsync(42, TestContext.Current.CancellationToken);
        public Task<IReadOnlyList<EsiClient.QueueEntry>> SkillQueue() => Client.GetSkillQueueAsync(42, TestContext.Current.CancellationToken);
        public Task<EsiAccess> GetAccessAsync(long characterId, IReadOnlyList<string> requiredScopes,
            string rejectedAccessToken, CancellationToken cancellation)
        {
            Grants++;
            LastGrantCharacter = characterId;
            Assert.Equal(ExpectedScope, Assert.Single(requiredScopes));
            if (Denied) throw new EsiException("Access denied.");
            if (rejectedAccessToken != null)
            {
                Assert.Equal(Token, rejectedAccessToken);
                Refreshes++;
                Token = "renewed";
            }
            return Task.FromResult(new EsiAccess(Token, Authorization));
        }

        private sealed class Handler(Fixture owner) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                owner.Sends++;
                return owner.Pending ?? Task.FromResult(owner.Reply(request));
            }
        }
    }
}
