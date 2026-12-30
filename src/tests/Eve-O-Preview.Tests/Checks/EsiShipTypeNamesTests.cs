using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using EveOPreview.Services.Esi;
using EveOPreview.Services.StaticData;
using Serilog;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed class EsiShipTypeNamesTests
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;
    private const string Raven = """[{"id":638,"category":"inventory_type","name":"Raven"}]""";

    [Fact]
    public async Task PilotsShareOnePublicLookupAndCancellingAWaiterDoesNotCancelTheRequest()
    {
        var pending = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var http = new Handler { Reply = _ => pending.Task };
        using var names = http.Create();
        var first = names.GetNameAsync(638, Stop);
        var second = names.GetNameAsync(638, Stop);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Stop);
        var cancelled = names.GetNameAsync(638, stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        pending.SetResult(Answer());
        Assert.Equal("Raven", await first);
        Assert.Equal("Raven", await second);
        http.Now = http.Now.AddHours(1);
        Assert.Equal("Raven", await names.GetNameAsync(638, Stop));
        Assert.Equal("[638]", Assert.Single(http.Bodies));
    }

    [Fact]
    public async Task PublicLookupHonorsFreshnessAndRefetchesWithoutPostValidators()
    {
        var http = new Handler();
        using var names = http.Create();
        var initial = Answer();
        initial.Headers.CacheControl = new() { MaxAge = TimeSpan.FromMinutes(1) };
        initial.Headers.Age = TimeSpan.FromSeconds(20);
        initial.Headers.ETag = new("\"type\"");
        initial.Content.Headers.Expires = http.Now.AddHours(1);
        http.Reply = _ => Task.FromResult(initial);
        Assert.Equal("Raven", await names.GetNameAsync(638, Stop));
        http.Now = http.Now.AddSeconds(39);
        Assert.Equal("Raven", await names.GetNameAsync(638, Stop));
        Assert.Single(http.Bodies);
        http.Now = http.Now.AddSeconds(1);
        http.Reply = _ =>
        {
            var response = Answer();
            response.Headers.CacheControl = new() { NoStore = true };
            return Task.FromResult(response);
        };
        Assert.Equal("Raven", await names.GetNameAsync(638, Stop));
        Assert.Equal("Raven", await names.GetNameAsync(638, Stop));
        Assert.Equal(3, http.Bodies.Count);
    }

    [Theory]
    [InlineData("not JSON")]
    [InlineData("[]")]
    [InlineData("""[{"id":638,"category":"character","name":"Pilot"}]""")]
    [InlineData("""[{"id":587,"category":"inventory_type","name":"Rifter"}]""")]
    [InlineData("""[{"id":638,"category":"inventory_type","ship_name":"Nickname"}]""")]
    [InlineData("""[{"id":638,"category":"inventory_type","name":"   "}]""")]
    public async Task InvalidResultsNeverSupplyLabelsAndBackOffBeforeRetry(string body)
    {
        var http = new Handler { Reply = _ => Task.FromResult(Answer(body)) };
        using var names = http.Create();
        Assert.Null(await names.GetNameAsync(0, Stop));
        Assert.Null(await names.GetNameAsync(-1, Stop));
        Assert.Null(await names.GetNameAsync(638, Stop));
        Assert.Null(await names.GetNameAsync(638, Stop));
        Assert.Single(http.Bodies);
        http.Now = http.Now.AddMinutes(1);
        http.Reply = _ => Task.FromResult(Answer());
        Assert.Equal("Raven", await names.GetNameAsync(638, Stop));
        Assert.Equal(2, http.Bodies.Count);
    }

    [Fact]
    public async Task RateLimitIsSharedAcrossHullTypesAndServerRetryAfterControlsTheNextAttempt()
    {
        var http = new Handler
        {
            Reply = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                { Headers = { RetryAfter = new(TimeSpan.FromSeconds(15)) } })
        };
        using var names = http.Create();
        Assert.Null(await names.GetNameAsync(587, Stop));
        http.Now = http.Now.AddSeconds(14);
        Assert.Null(await names.GetNameAsync(638, Stop));
        Assert.Single(http.Bodies);
        http.Now = http.Now.AddSeconds(1);
        http.Reply = _ => Task.FromResult(Answer());
        Assert.Equal("Raven", await names.GetNameAsync(638, Stop));
        Assert.Equal(2, http.Bodies.Count);
    }

    [Fact]
    public async Task ActiveCancellationReleasesTheLookupAndNetworkFailureLeavesTheNameUnknown()
    {
        var http = new Handler
        {
            Reply = async token =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return Answer();
            }
        };
        using var names = http.Create();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Stop);
        var pending = names.GetNameAsync(638, stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        http.Reply = _ => throw new HttpRequestException("offline");
        Assert.Null(await names.GetNameAsync(638, Stop));
        Assert.Null(await names.GetNameAsync(638, Stop));
        Assert.Equal(2, http.Bodies.Count);
    }

    private static HttpResponseMessage Answer(string body = Raven) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    internal sealed class Handler : HttpMessageHandler
    {
        internal readonly List<string> Bodies = [];
        internal DateTimeOffset Now = DateTimeOffset.UtcNow;
        internal Func<CancellationToken, Task<HttpResponseMessage>> Reply = _ => Task.FromResult(Answer());
        internal EsiShipTypeNames Create(StaticDataService data = null) =>
            new(data, EsiHttp.CreateClient(this), new EsiRateLimits(), () => Now);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://esi.evetech.net/universe/names", request.RequestUri.AbsoluteUri);
            Assert.Null(request.Headers.Authorization);
            Assert.Empty(request.Headers.IfNoneMatch);
            Assert.Null(request.Headers.IfModifiedSince);
            Assert.Equal(EsiHttp.UserAgent, request.Headers.UserAgent.ToString());
            Assert.Equal(EsiHttp.CompatibilityDate, Assert.Single(request.Headers.GetValues("X-Compatibility-Date")));
            Assert.Equal("en", request.Headers.AcceptLanguage.ToString());
            Assert.Equal("application/json", request.Content.Headers.ContentType.MediaType);
            Bodies.Add(await request.Content.ReadAsStringAsync(cancellationToken));
            return await Reply(cancellationToken);
        }
    }
}

public sealed partial class StaticDataTests
{
    [Fact]
    public async Task EsiShipTypeNamesPreferTheInstalledEnglishRecordAsSoonAsDataBecomesAvailable()
    {
        var root = Directory.CreateTempSubdirectory("eve-ship-names-");
        using var logger = new LoggerConfiguration().CreateLogger();
        try
        {
            using var data = new StaticDataService(root.FullName, logger, new ExportHandler());
            var http = new EsiShipTypeNamesTests.Handler
            {
                Reply = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""[{"id":20,"category":"inventory_type","name":"Previous type name"}]""")
                })
            };
            using var names = http.Create(data);
            var cancellation = TestContext.Current.CancellationToken;
            Assert.Equal("Previous type name", await names.GetNameAsync(20, cancellation));
            Assert.True((await data.UpdateStaticDataAsync()).Success);
            Assert.Equal("Sample Missile", await names.GetNameAsync(20, cancellation));
            Assert.Equal("Sample Laser", await names.GetNameAsync(30, cancellation));
            Assert.Equal("[20]", Assert.Single(http.Bodies));
        }
        finally { root.Delete(recursive: true); }
    }
}
