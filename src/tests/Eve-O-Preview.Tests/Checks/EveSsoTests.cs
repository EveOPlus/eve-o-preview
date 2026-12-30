using System;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using System.Web;
using EveOPreview.Services.Esi;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed class EveSsoTests
{
    [Fact]
    public async Task BrowserSessionRejectsBadCallbacksAndConnectsTwoCharactersWithFreshPkce()
    {
        using var server = new SyntheticSso { Scopes = EsiScopes.All.ToArray() };
        using var login = server.Create();
        using var browser = Browser();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var batch = new EsiSignIn(stop.Token, privateWindow: true);
        var connected = new List<EsiGrant>();
        var scopes = EsiScopes.All;
        var session = login.RunAsync(scopes, grant =>
        {
            connected.Add(grant);
            return Task.CompletedTask;
        }, _ => { }, batch);

        var begin = await server.NextLaunch(stop.Token, path: "/account/");
        Assert.Equal("127.0.0.1", begin.Host);
        Assert.True(begin.AbsoluteUri.Length < 128);
        await ReadPage(browser, begin, "Choose character", stop.Token);
        await RejectInvalidActions(browser, begin, stop.Token);
        await ReadPage(browser, begin, "Choose character", stop.Token);
        var initial = await Choose(browser, begin, stop.Token);
        Assert.Empty(connected);
        Assert.Empty(server.Exchanges);
        using (var earlier = await browser.GetAsync(begin, stop.Token))
            Assert.Equal(HttpStatusCode.BadRequest, earlier.StatusCode);
        Assert.Equal("https://login.eveonline.com/v2/oauth/authorize", initial.GetLeftPart(UriPartial.Path));
        var query = HttpUtility.ParseQueryString(initial.Query);
        Assert.Contains("publicData+esi-calendar.", initial.Query);
        var callback = new Uri(query["redirect_uri"]);
        Assert.Equal(new Uri(begin, "/callback"), callback);
        Assert.Equal(EveSso.ClientId, query["client_id"]);
        Assert.Equal("code", query["response_type"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.Equal(string.Join(' ', scopes), query["scope"]);
        var state = query["state"];
        Assert.True(state.Length >= 43);
        foreach (var suffix in new[] { "?code=a", "?state=bad&code=a", $"?state={state}&state=bad&code=a",
            $"?state={state}&code=a&code=b", $"?state={state}&code=a&error=b" })
        {
            using var invalid = await browser.GetAsync(callback + suffix, stop.Token);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
        var success = new Uri(callback + $"?state={state}&code=first%2Bcode");
        using (var spoof = new HttpRequestMessage(HttpMethod.Get, success))
        {
            spoof.Headers.Host = "invalid.example";
            using var response = await browser.SendAsync(spoof, stop.Token);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        Assert.Empty(server.Exchanges);
        var receipt = await Redirect(browser, success, stop.Token);
        Assert.Empty(receipt.Query);
        var html = await ReadPage(browser, receipt, "Add another character", stop.Token);
        await RejectInvalidActions(browser, receipt, stop.Token, canSwitch: true);
        Assert.Contains("Pilot &amp; One", html);
        Assert.DoesNotContain(state, html);
        Assert.DoesNotContain("first+code", html);
        Assert.DoesNotContain("replacement-refresh", html);
        Assert.Equal(42, Assert.Single(connected).CharacterId);
        Assert.Equal(scopes, connected[0].Scopes);
        var form = HttpUtility.ParseQueryString(Assert.Single(server.Exchanges));
        Assert.Equal("authorization_code", form["grant_type"]);
        Assert.Equal(callback.AbsoluteUri, form["redirect_uri"]);
        Assert.Equal(EveSso.ClientId, form["client_id"]);
        Assert.Equal("first+code", form["code"]);
        Assert.Null(form["client_secret"]);
        Assert.Equal(query["code_challenge"],
            Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"]))));
        using var replay = await browser.GetAsync(success, stop.Token);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        Assert.Single(server.Exchanges);

        var another = await Choose(browser, receipt, stop.Token);
        using (var duplicate = await browser.PostAsync(receipt + "/another", null, stop.Token))
            Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
        Assert.Single(server.Exchanges);
        Assert.Single(connected);
        var nextQuery = HttpUtility.ParseQueryString(another.Query);
        Assert.NotEqual(state, nextQuery["state"]);
        Assert.NotEqual(query["code_challenge"], nextQuery["code_challenge"]);
        Assert.Equal(query["scope"], nextQuery["scope"]);
        server.Subject = "CHARACTER:EVE:43";
        receipt = await Redirect(browser, new Uri(callback + "?state=" + nextQuery["state"] + "&code=second"), stop.Token);
        using var done = await browser.PostAsync(receipt + "/done", null, stop.Token);
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        await session.WaitAsync(stop.Token);
        Assert.Equal(new long[] { 42, 43 }, connected.Select(g => g.CharacterId));
        Assert.Equal(2, server.Exchanges.Count);
        Assert.Equal(1, server.KeyReads);
        Assert.True(server.Identified);
        using var reopened = new TcpListener(IPAddress.Loopback, begin.Port) { ExclusiveAddressUse = true };
        reopened.Start();
    }

    [Theory]
    [InlineData(1400, "/start/")]
    [InlineData(1401, "/account/")]
    public async Task InitialRouteUsesEncodedScopeLength(int encodedLength, string path)
    {
        // Each literal colon expands to three bytes. Both raw lists are shorter than the budget.
        string scope = new string('x', encodedLength - 3) + ":";
        using var server = new SyntheticSso { Scopes = [scope] };
        using var login = server.Create();
        using var browser = Browser();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var batch = new EsiSignIn(stop.Token, privateWindow: true);
        var session = login.RunAsync(server.Scopes, _ => throw new InvalidOperationException(), _ => { }, batch);
        var start = await server.NextLaunch(stop.Token, path: path);
        if (path == "/account/") await ReadPage(browser, start, "Choose character", stop.Token);
        var request = path == "/start/" ? await Redirect(browser, start, stop.Token) : await Choose(browser, start, stop.Token);
        Assert.Equal(scope, HttpUtility.ParseQueryString(request.Query)["scope"]);
        Assert.Empty(server.Exchanges);
        batch.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task FullAccessBatchNeedsExactlyOneApprovalPerCharacter(bool privateWindow, bool switchAccounts) =>
        VerifyBatch(EsiScopes.All, privateWindow, switchAccounts, accountFirst: true);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task RecommendedBatchGoesDirectlyToConsent(bool privateWindow, bool switchAccounts)
    {
        var recommended = EsiScopes.Recommended;
        Assert.NotEmpty(recommended);
        Assert.Empty(recommended.Except(EsiScopes.All, StringComparer.Ordinal));
        Assert.NotEmpty(EsiScopes.All.Except(recommended, StringComparer.Ordinal));
        Assert.Distinct(recommended);
        await VerifyBatch(recommended, privateWindow, switchAccounts, accountFirst: false);
    }

    private static async Task VerifyBatch(IReadOnlyList<string> scopes, bool privateWindow, bool switchAccounts, bool accountFirst)
    {
        using var server = new SyntheticSso { Scopes = scopes.ToArray() };
        using var login = server.Create();
        using var browser = Browser();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var batch = new EsiSignIn(stop.Token, privateWindow);
        var connected = new List<long>();
        var session = login.RunAsync(server.Scopes, grant =>
        {
            connected.Add(grant.CharacterId);
            return Task.CompletedTask;
        }, _ => { }, batch);

        string path = accountFirst ? "/account/" : "/start/";
        var next = await server.NextLaunch(stop.Token, privateWindow, path);
        var pages = new HashSet<Uri> { next };
        var states = new HashSet<string>();
        var challenges = new HashSet<string>();
        var verifiers = new HashSet<string>();
        for (int i = 0; i < 36; i++)
        {
            if (i > 0)
            {
                await ReadPage(browser, next, "Add another character", stop.Token, privateWindow);
                if (switchAccounts && privateWindow)
                {
                    next = await SwitchAccount(server, browser, next, stop.Token, path);
                    Assert.True(pages.Add(next));
                }
                else if (switchAccounts)
                {
                    // The EVE account tab never visits loopback. Return to the same normal window.
                    await ReadPage(browser, next, "Add another character", stop.Token, privateWindow);
                }
            }
            bool launched = i == 0 || (switchAccounts && privateWindow);
            if (launched && accountFirst)
                await ReadPage(browser, next, "Choose character", stop.Token, privateWindow);
            bool direct = launched && !accountFirst;
            var request = direct ? await Redirect(browser, next, stop.Token) : await Choose(browser, next, stop.Token);
            using var replay = direct ? await browser.GetAsync(next, stop.Token)
                : await browser.PostAsync(next + "/another", null, stop.Token);
            Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
            Assert.Equal("https://login.eveonline.com/v2/oauth/authorize", request.GetLeftPart(UriPartial.Path));
            var query = HttpUtility.ParseQueryString(request.Query);
            Assert.Equal(EveSso.ClientId, query["client_id"]);
            Assert.Equal(new Uri(next, "/callback").AbsoluteUri, query["redirect_uri"]);
            Assert.Equal("S256", query["code_challenge_method"]);
            Assert.Equal(string.Join(' ', scopes), query["scope"]);
            Assert.True(states.Add(query["state"]));
            Assert.True(challenges.Add(query["code_challenge"]));
            server.Subject = $"CHARACTER:EVE:{1000 + i}";
            var callback = new Uri(query["redirect_uri"] + $"?state={query["state"]}&code=approval{i}");
            var receipt = await Redirect(browser, callback, stop.Token);
            Assert.True(receipt.IsLoopback);
            Assert.True(pages.Add(receipt));
            Assert.Equal(i + 1, connected.Count);
            Assert.Equal(1000L + i, connected[^1]);
            Assert.Equal(i + 1, server.Exchanges.Count);
            string verifier = HttpUtility.ParseQueryString(server.Exchanges[i])["code_verifier"];
            Assert.True(verifiers.Add(verifier));
            Assert.Equal(query["code_challenge"],
                Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))));
            next = receipt;
        }
        using var done = await browser.PostAsync(next + "/done", null, stop.Token);
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        await session.WaitAsync(stop.Token);
        Assert.False(server.Started.Reader.TryPeek(out _));
    }

    private static Task<Uri> Choose(HttpClient browser, Uri page, CancellationToken cancellation) =>
        Redirect(browser, new Uri(page + "/another"), cancellation, post: true);

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task OnlyExplicitSingleUsePostCanReplaceTheVerifiedDuplicate(bool privateWindow, bool changed)
    {
        using var server = new SyntheticSso();
        using var login = server.Create();
        using var browser = Browser();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var batch = new EsiSignIn(stop.Token, privateWindow);
        var statuses = new List<string>();
        EsiGrant pending = null, saved = null;
        int attempts = 0;
        var session = login.RunAsync(server.Scopes, grant =>
        {
            pending = grant;
            throw new EsiDuplicateException(grant.Name, token =>
            {
                token.ThrowIfCancellationRequested();
                Interlocked.Increment(ref attempts);
                if (changed) throw new EsiException("The connection changed during sign-in.");
                saved = grant;
                return Task.FromResult(grant.Name);
            });
        }, statuses.Add, batch);
        var receipt = await InitialReceipt(server, browser, batch, stop.Token);
        var html = await ReadPage(browser, receipt, "Choose another character", stop.Token, privateWindow, canReplace: true);
        Assert.Contains("Pilot &amp; One", html);
        Assert.Contains("already connected", html, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(receipt.Query);
        Assert.DoesNotContain("proof-for-42", html);
        foreach (var secret in new[] { pending.AccessToken, pending.RefreshToken })
        {
            Assert.DoesNotContain(secret, receipt.AbsoluteUri);
            Assert.DoesNotContain(secret, html);
            Assert.DoesNotContain(secret, string.Join(" ", statuses));
        }

        var replace = new Uri(receipt + "/replace");
        using var prefetch = await browser.GetAsync(replace, stop.Token);
        using var tampered = await browser.PostAsync(replace + "?characterId=43", null, stop.Token);
        Assert.Equal(HttpStatusCode.BadRequest, prefetch.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tampered.StatusCode);
        Assert.Equal(0, attempts);
        var responses = await Task.WhenAll(browser.PostAsync(replace, null, stop.Token), browser.PostAsync(replace, null, stop.Token));
        using var accepted = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.SeeOther);
        using var rejected = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.BadRequest);
        var result = new Uri(receipt, accepted.Headers.Location);
        Assert.NotEqual(receipt, result);
        Assert.Empty(result.Query);
        var page = await ReadPage(browser, result, changed ? "Try again" : "Add another character", stop.Token, privateWindow);
        Assert.Contains(changed ? "connection changed" : "Pilot &amp; One", page);
        using var unexpected = await browser.PostAsync(result + "/replace", null, stop.Token);
        Assert.Equal(HttpStatusCode.BadRequest, unexpected.StatusCode);
        using var done = await browser.PostAsync(result + "/done", null, stop.Token);
        await session.WaitAsync(stop.Token);
        Assert.Equal(1, attempts);
        if (changed) Assert.Null(saved); else Assert.Same(pending, saved);
        Assert.Single(server.Exchanges);
        Assert.False(server.Started.Reader.TryPeek(out _));
    }

    [Theory]
    [InlineData("another")]
    [InlineData("switch")]
    [InlineData("restart")]
    [InlineData("done")]
    [InlineData("cancel")]
    public async Task LeavingDuplicateReceiptDiscardsPendingReplacement(string action)
    {
        using var server = new SyntheticSso();
        using var login = server.Create();
        using var browser = Browser();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var batch = new EsiSignIn(stop.Token, privateWindow: true);
        int replacements = 0;
        var session = login.RunAsync(server.Scopes, grant => throw new EsiDuplicateException(grant.Name, _ =>
        {
            replacements++;
            return Task.FromResult(grant.Name);
        }), _ => { }, batch);
        var receipt = await InitialReceipt(server, browser, batch, stop.Token);
        await ReadPage(browser, receipt, "Choose another character", stop.Token, canReplace: true);
        if (action == "done")
        {
            using var done = await browser.PostAsync(receipt + "/done", null, stop.Token);
            await session.WaitAsync(stop.Token);
        }
        else
        {
            if (action == "another") await Choose(browser, receipt, stop.Token);
            if (action == "switch") await SwitchAccount(server, browser, receipt, stop.Token);
            if (action == "restart")
            {
                batch.Restart();
                var recovery = await server.NextLaunch(stop.Token, path: "/retry/");
                await ReadPage(browser, recovery, "Choose character", stop.Token);
            }
            if (action != "cancel")
            {
                using var stale = await browser.PostAsync(receipt + "/replace", null, stop.Token);
                Assert.Equal(HttpStatusCode.BadRequest, stale.StatusCode);
            }
            batch.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session);
        }
        Assert.Equal(0, replacements);
        Assert.Single(server.Exchanges);
    }

    private static async Task<Uri> InitialReceipt(SyntheticSso server, HttpClient browser, EsiSignIn batch, CancellationToken cancellation)
    {
        var start = await server.NextLaunch(cancellation, batch.PrivateWindow);
        var request = await Redirect(browser, start, cancellation);
        var state = HttpUtility.ParseQueryString(request.Query)["state"];
        return await Redirect(browser, new Uri(start, $"/callback?state={state}&code=proof-for-42"), cancellation);
    }

    private static async Task<Uri> SwitchAccount(SyntheticSso server, HttpClient browser, Uri receipt,
        CancellationToken cancellation, string path = "/start/")
    {
        Assert.True(receipt.IsLoopback);
        using var response = await browser.PostAsync(receipt + "/switch", null, cancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var closed = await response.Content.ReadAsStringAsync(cancellation);
        Assert.DoesNotContain("<form", closed, StringComparison.OrdinalIgnoreCase);
        var account = await server.NextLaunch(cancellation, path: path);
        Assert.Equal(receipt.Authority, account.Authority);
        Assert.DoesNotContain(account.AbsolutePath, closed);
        foreach (string suffix in new[] { "/switch", "/another", "/done" })
        {
            using var stale = await browser.PostAsync(receipt + suffix, null, cancellation);
            Assert.Equal(HttpStatusCode.BadRequest, stale.StatusCode);
        }
        return account;
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(24, false)]
    [InlineData(60, true)]
    public async Task FailedPrivateSwitchLeavesReceiptAvailableForRetry(int count, bool accountFirst)
    {
        var scopes = count == 1 ? new[] { "esi-location.read_online.v1" } : EsiScopes.All.Take(count).ToArray();
        var path = accountFirst ? "/account/" : "/start/";
        using var server = new SyntheticSso { Scopes = scopes };
        using var login = server.Create();
        using var browser = Browser();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var batch = new EsiSignIn(stop.Token, privateWindow: true);
        var session = login.RunAsync(server.Scopes, _ => Task.CompletedTask, _ => { }, batch);
        var begin = await server.NextLaunch(stop.Token, path: path);
        var request = await Authorize(begin);
        var state = HttpUtility.ParseQueryString(request.Query)["state"];
        var receipt = await Redirect(browser, new Uri(begin, $"/callback?state={state}&code=one"), stop.Token);
        await ReadPage(browser, receipt, "Add another character", stop.Token);

        server.FailLaunch = true;
        using var failure = await browser.PostAsync(receipt + "/switch", null, stop.Token);
        Assert.Equal(HttpStatusCode.OK, failure.StatusCode);
        string html = await failure.Content.ReadAsStringAsync(stop.Token);
        Assert.Contains($"\"{receipt.AbsolutePath}/switch\"", html);
        Assert.Contains($"\"{receipt.AbsolutePath}/another\"", html);
        Assert.Contains($"\"{receipt.AbsolutePath}/done\"", html);
        Assert.False(server.Started.Reader.TryPeek(out _));
        await ReadPage(browser, receipt, "Add another character", stop.Token);

        server.FailLaunch = false;
        var fresh = await SwitchAccount(server, browser, receipt, stop.Token, path);
        Assert.NotEqual(begin, fresh);
        var authorization = await Authorize(fresh);
        var nextState = HttpUtility.ParseQueryString(authorization.Query)["state"];
        Assert.NotEqual(state, nextState);
        var declined = await Redirect(browser, new Uri(fresh, $"/callback?state={nextState}&error=access_denied"), stop.Token);
        await ReadPage(browser, declined, "Try again", stop.Token);
        using var done = await browser.PostAsync(declined + "/done", null, stop.Token);
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        await session.WaitAsync(stop.Token);
        Assert.Single(server.Exchanges);

        async Task<Uri> Authorize(Uri start)
        {
            if (accountFirst) await ReadPage(browser, start, "Choose character", stop.Token);
            var consent = accountFirst ? await Choose(browser, start, stop.Token) : await Redirect(browser, start, stop.Token);
            Assert.Equal("https://login.eveonline.com/v2/oauth/authorize", consent.GetLeftPart(UriPartial.Path));
            Assert.Equal(string.Join(' ', scopes), HttpUtility.ParseQueryString(consent.Query)["scope"]);
            using var replay = await browser.GetAsync(start, stop.Token);
            Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
            return consent;
        }
    }

    private static async Task<string> ReadPage(HttpClient browser, Uri page, string action, CancellationToken cancellation,
        bool privateWindow = true, bool canReplace = false)
    {
        Assert.True(page.IsLoopback);
        using var response = await browser.GetAsync(page, cancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl.NoStore);
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        var html = await response.Content.ReadAsStringAsync(cancellation);
        bool result = page.AbsolutePath.StartsWith("/result/", StringComparison.Ordinal);
        if (privateWindow && result)
        {
            Assert.Contains("Switch account", html, StringComparison.OrdinalIgnoreCase);
            Assert.Contains($"\"{page.AbsolutePath}/switch\"", html);
            Assert.DoesNotContain("login.eveonline.com", html);
        }
        else
        {
            Assert.Contains("href=\"https://login.eveonline.com/\"", html);
            Assert.Contains("target=\"_blank\"", html);
            Assert.Contains("rel=\"noopener noreferrer\"", html);
            Assert.Contains(result ? "EVE account" : "Sign in to EVE", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(page.AbsolutePath + "/switch", html);
        }
        Assert.DoesNotContain("/account/logoff", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("client_id", html);
        Assert.DoesNotContain("/oauth/authorize", html);
        Assert.DoesNotContain("ReturnUrl", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(page.AbsolutePath + "/mfa", html);
        if (canReplace) Assert.Contains($"formaction=\"{page.AbsolutePath}/replace\">Replace</button>", html);
        else Assert.DoesNotContain(page.AbsolutePath + "/replace", html);
        Assert.Contains(action, html);
        Assert.Contains("Done", html);
        Assert.Contains("method=\"post\"", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains($"\"{page.AbsolutePath}/another\"", html);
        Assert.Contains($"\"{page.AbsolutePath}/done\"", html);
        return html;
    }

    private static async Task RejectInvalidActions(HttpClient browser, Uri page, CancellationToken cancellation, bool canSwitch = false)
    {
        foreach (string suffix in new[] { "/switch", "/mfa", "/replace" })
        {
            using var get = await browser.GetAsync(page + suffix, cancellation);
            Assert.Equal(HttpStatusCode.BadRequest, get.StatusCode);
            if (canSwitch && suffix == "/switch") continue;
            using var post = await browser.PostAsync(page + suffix, null, cancellation);
            Assert.Equal(HttpStatusCode.BadRequest, post.StatusCode);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecoveryCanFinishWithoutStartingAuthorization(bool privateWindow)
    {
        using var server = new SyntheticSso();
        using var login = server.Create();
        using var browser = Browser();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var batch = new EsiSignIn(stop.Token, privateWindow);
        var session = login.RunAsync(server.Scopes, _ => throw new InvalidOperationException(), _ => { }, batch);
        var start = await server.NextLaunch(stop.Token, privateWindow);
        batch.Restart();
        var previous = await server.NextLaunch(stop.Token, privateWindow, "/retry/");
        using var retired = await browser.GetAsync(start, stop.Token);
        Assert.Equal(HttpStatusCode.BadRequest, retired.StatusCode);
        await ReadPage(browser, previous, "Choose character", stop.Token, privateWindow);
        batch.Restart();
        var page = await server.NextLaunch(stop.Token, privateWindow, "/retry/");
        Assert.NotEqual(previous, page);
        using var stale = await browser.PostAsync(previous + "/another", null, stop.Token);
        Assert.Equal(HttpStatusCode.BadRequest, stale.StatusCode);
        using var oldDone = await browser.PostAsync(previous + "/done", null, stop.Token);
        Assert.Equal(HttpStatusCode.BadRequest, oldDone.StatusCode);
        using var prefetch = await browser.GetAsync(page + "/another", stop.Token);
        Assert.Equal(HttpStatusCode.BadRequest, prefetch.StatusCode);
        using var unsolicited = await browser.GetAsync(new Uri(page, "/callback?state=early&code=early"), stop.Token);
        Assert.Equal(HttpStatusCode.BadRequest, unsolicited.StatusCode);
        await ReadPage(browser, page, "Choose character", stop.Token, privateWindow);
        using var done = await browser.PostAsync(page + "/done", null, stop.Token);
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        await session.WaitAsync(stop.Token);
        Assert.Empty(server.Exchanges);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RestartOffersAccountLoginWithoutAnExtraCharacterAuthorization(bool privateWindow)
    {
        var scopes = EsiScopes.All.Where(scope => !scope.StartsWith("esi-mail.", StringComparison.Ordinal)).ToArray();
        using var server = new SyntheticSso { Scopes = scopes };
        using var login = server.Create();
        using var browser = Browser();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var batch = new EsiSignIn(stop.Token, privateWindow);
        var session = login.RunAsync(scopes, _ => throw new InvalidOperationException(), _ => { }, batch);
        var begin = await server.NextLaunch(stop.Token, privateWindow, "/account/");
        await ReadPage(browser, begin, "Choose character", stop.Token, privateWindow);
        var first = await Choose(browser, begin, stop.Token);
        var query = HttpUtility.ParseQueryString(first.Query);
        Assert.Equal(string.Join(' ', scopes), query["scope"]);
        var denied = await Redirect(browser, new Uri(begin, $"/callback?state={query["state"]}&error=access_denied"), stop.Token);
        Assert.True(denied.IsLoopback);
        Assert.Contains("declined", await ReadPage(browser, denied, "Try again", stop.Token, privateWindow));
        await RejectInvalidActions(browser, denied, stop.Token, canSwitch: privateWindow);
        batch.Restart();
        var retry = await server.NextLaunch(stop.Token, privateWindow, "/retry/");
        var page = await ReadPage(browser, retry, "Choose character", stop.Token, privateWindow);
        await RejectInvalidActions(browser, retry, stop.Token);
        using var refired = await browser.PostAsync(denied + "/another", null, stop.Token);
        Assert.Equal(HttpStatusCode.BadRequest, refired.StatusCode);
        using var oldDone = await browser.PostAsync(denied + "/done", null, stop.Token);
        Assert.Equal(HttpStatusCode.BadRequest, oldDone.StatusCode);
        Assert.DoesNotContain(query["state"], page);
        await ReadPage(browser, retry, "Choose character", stop.Token, privateWindow);
        var consent = await Choose(browser, retry, stop.Token);
        Assert.Equal("https://login.eveonline.com/v2/oauth/authorize", consent.GetLeftPart(UriPartial.Path));
        var retryQuery = HttpUtility.ParseQueryString(consent.Query);
        Assert.Equal(string.Join(' ', scopes), retryQuery["scope"]);
        Assert.NotEqual(query["state"], retryQuery["state"]);
        Assert.NotEqual(query["code_challenge"], retryQuery["code_challenge"]);
        using var repeated = await browser.PostAsync(retry + "/another", null, stop.Token);
        Assert.Equal(HttpStatusCode.BadRequest, repeated.StatusCode);
        using var staleDone = await browser.PostAsync(retry + "/done", null, stop.Token);
        Assert.Equal(HttpStatusCode.BadRequest, staleDone.StatusCode);
        await RejectInvalidActions(browser, retry, stop.Token);
        Assert.Empty(server.Exchanges);
        batch.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session);
    }

    [Fact]
    public async Task ExpiredBrowserAttemptCanRestartAfterTwoCharactersWithoutLosingTheBatch()
    {
        using var server = new SyntheticSso { Scopes = ["esi-location.read_online.v1"] };
        using var login = server.Create();
        using var browser = Browser();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var batch = new EsiSignIn(stop.Token, privateWindow: true);
        var connected = new List<long>();
        var session = login.RunAsync(server.Scopes, grant =>
        {
            connected.Add(grant.CharacterId);
            return Task.CompletedTask;
        }, _ => { }, batch);

        var start = await server.NextLaunch(stop.Token);
        var authorize = await Redirect(browser, start, stop.Token);
        var first = await Finish(authorize, 42);
        var second = await Finish(await Choose(browser, first, stop.Token), 43);
        await ReadPage(browser, second, "Add another character", stop.Token);
        var lost = await Choose(browser, second, stop.Token);
        var pending = HttpUtility.ParseQueryString(lost.Query);

        // A hosted login failure can leave the app waiting forever without a callback.
        batch.Restart();
        var retry = await server.NextLaunch(stop.Token, path: "/retry/");
        Assert.NotEqual(start, retry);
        Assert.Equal(start.Authority, retry.Authority);
        await ReadPage(browser, retry, "Choose character", stop.Token);
        var fresh = await Choose(browser, retry, stop.Token);
        var replacement = HttpUtility.ParseQueryString(fresh.Query);
        Assert.NotEqual(pending["state"], replacement["state"]);
        Assert.NotEqual(pending["code_challenge"], replacement["code_challenge"]);
        Assert.Equal(server.Scopes[0], replacement["scope"]);
        using var stale = await browser.GetAsync(new Uri(start, "/callback?state=" + pending["state"] + "&code=late"), stop.Token);
        Assert.Equal(HttpStatusCode.BadRequest, stale.StatusCode);
        using var oldDone = await browser.PostAsync(second + "/done", null, stop.Token);
        Assert.Equal(HttpStatusCode.BadRequest, oldDone.StatusCode);
        Assert.Equal(2, server.Exchanges.Count);
        var third = await Finish(fresh, 44);
        // Recovery is manual for one attempt. Switching accounts returns to direct authorization.
        var switched = await SwitchAccount(server, browser, third, stop.Token);
        var direct = await Redirect(browser, switched, stop.Token);
        Assert.Equal("https://login.eveonline.com/v2/oauth/authorize", direct.GetLeftPart(UriPartial.Path));
        var nextQuery = HttpUtility.ParseQueryString(direct.Query);
        Assert.NotEqual(replacement["state"], nextQuery["state"]);
        Assert.NotEqual(replacement["code_challenge"], nextQuery["code_challenge"]);
        Assert.Equal(server.Scopes[0], nextQuery["scope"]);
        var fourth = await Finish(direct, 45);
        using var done = await browser.PostAsync(fourth + "/done", null, stop.Token);
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        await session.WaitAsync(stop.Token);
        Assert.Equal(new long[] { 42, 43, 44, 45 }, connected);
        Assert.Equal(4, server.Exchanges.Count);

        Task<Uri> Finish(Uri request, long characterId)
        {
            server.Subject = "CHARACTER:EVE:" + characterId;
            var state = HttpUtility.ParseQueryString(request.Query)["state"];
            return Redirect(browser, new Uri(start, $"/callback?state={state}&code=test{characterId}"), stop.Token);
        }
    }

    [Theory]
    [InlineData("error=access_denied&error_description=private", false, "declined")]
    [InlineData("code=private", true, "outside your selection")]
    [InlineData("code=private", false, "Could not save")]
    public async Task RejectionShowsSafeReceiptWithoutSaving(string response, bool overbroad, string expected)
    {
        using var server = new SyntheticSso();
        if (overbroad) server.Scopes = ["publicData", "esi-test.extra.v1"];
        using var login = server.Create();
        using var browser = Browser();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var batch = new EsiSignIn(stop.Token, privateWindow: true);
        var statuses = new List<string>();
        int attemptedSaves = 0;
        var session = login.RunAsync(["publicData"], _ =>
        {
            attemptedSaves++;
            throw new InvalidOperationException("private");
        }, statuses.Add, batch);
        var begin = await server.NextLaunch(stop.Token);
        var authorize = await Redirect(browser, begin, stop.Token);
        var state = HttpUtility.ParseQueryString(authorize.Query)["state"];
        var receipt = await Redirect(browser, new Uri(begin, "/callback?state=" + state + "&" + response), stop.Token);
        var page = await ReadPage(browser, receipt, "Try again", stop.Token);
        Assert.Contains(expected, page);
        Assert.DoesNotContain("private", page);
        Assert.DoesNotContain("private", string.Join(" ", statuses));
        Assert.Equal(overbroad || response.StartsWith("error", StringComparison.Ordinal) ? 0 : 1, attemptedSaves);
        using var done = await browser.PostAsync(receipt + "/done", null, stop.Token);
        await session.WaitAsync(stop.Token);
    }

    [Theory]
    [InlineData(SocketError.AccessDenied, "10013", "reserved")]
    [InlineData(SocketError.AddressAlreadyInUse, "10048", "in use")]
    [InlineData(SocketError.AddressNotAvailable, "10049", "socket error")]
    public void CallbackFailuresDescribeTheWindowsSocketError(SocketError error, string code, string reason)
    {
        var failure = LoopbackLogin.BindFailure(EveSso.CallbackPort, error);
        Assert.Contains("port 37268", failure.Message);
        Assert.Contains(code, failure.Message);
        Assert.Contains(reason, failure.Message);
    }

    [Fact]
    public async Task ReopeningSameCallbackPortRejectsPreviousBrowserAttemptAndAcceptsOnlyCurrentCode()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var browser = Browser();
        using var previous = new SyntheticSso();
        using var first = previous.Create();
        using var oldBatch = new EsiSignIn(stop.Token, privateWindow: true);
        var pending = first.RunAsync(previous.Scopes, _ => Task.CompletedTask, _ => { }, oldBatch);
        var oldStart = await previous.NextLaunch(stop.Token);
        var oldRequest = HttpUtility.ParseQueryString((await Redirect(browser, oldStart, stop.Token)).Query);
        oldBatch.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);

        using var current = new SyntheticSso();
        using var second = current.Create(oldStart.Port);
        using var batch = new EsiSignIn(stop.Token, privateWindow: true);
        var active = second.RunAsync(current.Scopes, _ => Task.CompletedTask, _ => { }, batch);
        var start = await current.NextLaunch(stop.Token);
        var request = HttpUtility.ParseQueryString((await Redirect(browser, start, stop.Token)).Query);
        Assert.NotEqual(oldStart, start);
        Assert.Equal(oldRequest["redirect_uri"], request["redirect_uri"]);
        Assert.NotEqual(oldRequest["state"], request["state"]);
        Assert.NotEqual(oldRequest["code_challenge"], request["code_challenge"]);
        using var stale = await browser.GetAsync(oldRequest["redirect_uri"] + "?state=" + oldRequest["state"] + "&code=old", stop.Token);
        Assert.Equal(HttpStatusCode.BadRequest, stale.StatusCode);
        Assert.True(stale.Headers.CacheControl.NoStore);
        Assert.Empty(previous.Exchanges);
        Assert.Empty(current.Exchanges);
        var valid = new Uri(request["redirect_uri"] + "?state=" + request["state"] + "&code=current");
        var receipt = await Redirect(browser, valid, stop.Token);
        Assert.Equal("current", HttpUtility.ParseQueryString(Assert.Single(current.Exchanges))["code"]);
        using var done = await browser.PostAsync(receipt + "/done", null, stop.Token);
        await active.WaitAsync(stop.Token);
    }

    [Fact]
    public async Task SessionCancellationAndPortConflictDoNotOpenExtraBrowsers()
    {
        using var server = new SyntheticSso();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var batch = new EsiSignIn(stop.Token, privateWindow: true);
        using var listener = new TcpListener(IPAddress.Loopback, 0) { ExclusiveAddressUse = true };
        listener.Start();
        using (var busy = server.Create(((IPEndPoint)listener.LocalEndpoint).Port))
        {
            var error = await Assert.ThrowsAsync<EsiException>(() => Start(busy));
            Assert.Contains("port", error.Message);
            Assert.False(server.Started.Reader.TryPeek(out _));
        }

        using var second = new SyntheticSso();
        using var cancel = second.Create();
        var active = Start(cancel);
        await second.NextLaunch(stop.Token);
        batch.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => active);
        Assert.False(second.Started.Reader.TryPeek(out _));

        Task Start(EveSso login) => login.RunAsync(["publicData"], _ => Task.CompletedTask, _ => { }, batch);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RenewalUsesPublicClientAndHandlesSigningKeyAndRefreshTokenRotation(bool useEc)
    {
        using var server = new SyntheticSso { UseEc = useEc, SingleScope = useEc };
        using var login = server.Create();
        var result = await login.RefreshAsync("old+refresh=", TestContext.Current.CancellationToken);
        var form = HttpUtility.ParseQueryString(Assert.Single(server.Exchanges));
        Assert.Equal("refresh_token", form["grant_type"]);
        Assert.Equal("old+refresh=", form["refresh_token"]);
        Assert.Equal(EveSso.ClientId, form["client_id"]);
        Assert.Null(form["client_secret"]);
        Assert.Equal("replacement-refresh", result.RefreshToken);
        Assert.Equal("publicData", Assert.Single(result.Scopes));
        Assert.Equal("synthetic-owner", result.Owner);
        Assert.Equal("Pilot & One", result.Name);
        Assert.True(result.ExpiresAt > DateTimeOffset.UtcNow);
        server.KeyId = "replacement-key";
        server.Rotate = false;
        var renewed = await login.RefreshAsync(result.RefreshToken, TestContext.Current.CancellationToken);
        Assert.Equal(result.RefreshToken, renewed.RefreshToken);
        Assert.Equal(2, server.KeyReads);
        Assert.Equal(2, server.Exchanges.Count);
        Assert.True(server.Identified);
    }

    [Theory]
    [InlineData("signature")]
    [InlineData("expired")]
    [InlineData("issuer")]
    [InlineData("missing-client")]
    [InlineData("missing-eve")]
    [InlineData("azp")]
    [InlineData("subject")]
    [InlineData("scopes")]
    [InlineData("wrong-host")]
    public async Task RejectsUntrustedOrIncompleteIdentity(string fault)
    {
        using var server = new SyntheticSso { Fault = fault };
        using var login = server.Create();
        var error = await Assert.ThrowsAsync<EsiException>(() => login.RefreshAsync("private", TestContext.Current.CancellationToken));
        Assert.DoesNotContain("private", error.ToString());
        Assert.False(error.NeedsLogin);
        if (fault == "wrong-host") Assert.Empty(server.Exchanges);
    }

    [Fact]
    public async Task RevokedGrantRequiresLoginWhileRateLimitSuppressesOtherExchanges()
    {
        using var server = new SyntheticSso { Fault = "revoked" };
        using var login = server.Create();
        var error = await Attempt();
        Assert.True(error.NeedsLogin);
        Assert.DoesNotContain("private", error.ToString());
        server.Fault = "throttled";
        Assert.Equal(TimeSpan.FromMinutes(2), (await Attempt()).RetryAfter);
        server.Fault = null;
        Assert.True((await Attempt()).RetryAfter > TimeSpan.Zero);
        Assert.Equal(2, server.Exchanges.Count);

        Task<EsiException> Attempt() =>
            Assert.ThrowsAsync<EsiException>(() => login.RefreshAsync("private", TestContext.Current.CancellationToken));
    }

    private static HttpClient Browser() => new(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false });

    private static async Task<Uri> Redirect(HttpClient browser, Uri uri, CancellationToken cancellation, bool post = false)
    {
        Assert.True(uri.IsLoopback);
        using var response = post ? await browser.PostAsync(uri, null, cancellation) : await browser.GetAsync(uri, cancellation);
        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.True(response.Headers.CacheControl.NoStore);
        return new Uri(uri, response.Headers.Location);
    }

    // Offline, synthetic SSO. Only browser requests to the ephemeral loopback listener use sockets.
    private sealed class SyntheticSso : HttpMessageHandler
    {
        private readonly RSA _key = RSA.Create(2048);
        private readonly ECDsa _ecKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        internal readonly Channel<(Uri Page, bool PrivateWindow)> Started = Channel.CreateUnbounded<(Uri, bool)>();
        internal readonly List<string> Exchanges = [];
        internal string Subject = "CHARACTER:EVE:42", Fault, KeyId = "fixture";
        internal string[] Scopes = ["publicData"];
        internal int KeyReads;
        internal bool Rotate = true, Identified = true, UseEc, SingleScope;

        internal volatile bool FailLaunch;

        internal EveSso Create(int port = 0) => new(EsiHttp.CreateClient(this), (page, privateWindow) =>
        {
            if (FailLaunch) throw new EsiException("Could not open the private window.");
            Started.Writer.TryWrite((page, privateWindow));
        }, port);

        internal async Task<Uri> NextLaunch(CancellationToken cancellation, bool privateWindow = true, string path = "/start/")
        {
            var launch = await Started.Reader.ReadAsync(cancellation);
            Assert.Equal(privateWindow, launch.PrivateWindow);
            Assert.True(launch.Page.IsLoopback);
            Assert.Empty(launch.Page.Query);
            Assert.StartsWith(path, launch.Page.AbsolutePath, StringComparison.Ordinal);
            return launch.Page;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Identified &= request.Headers.UserAgent.ToString() == EsiHttp.UserAgent && request.Headers.Authorization == null;
            const string origin = "https://login.eveonline.com";
            switch (request.RequestUri.AbsoluteUri)
            {
                case origin + "/.well-known/oauth-authorization-server":
                    return Json(new
                    {
                        issuer = "login.eveonline.com",
                        authorization_endpoint = origin + "/v2/oauth/authorize",
                        token_endpoint = Fault == "wrong-host" ? "https://example.invalid/token" : origin + "/v2/oauth/token",
                        jwks_uri = origin + "/oauth/jwks"
                    });
                case origin + "/oauth/jwks":
                    KeyReads++;
                    var key = _key.ExportParameters(false);
                    var point = _ecKey.ExportParameters(false).Q;
                    return Json(new { keys = new object[] {
                        new { kty = "RSA", alg = "RS256", use = "sig", kid = KeyId,
                            n = Base64Url.EncodeToString(key.Modulus), e = Base64Url.EncodeToString(key.Exponent) },
                        new { kty = "EC", crv = "P-256", alg = "ES256", use = "sig", kid = KeyId + "-ec",
                            x = Base64Url.EncodeToString(point.X), y = Base64Url.EncodeToString(point.Y) }
                    } });
                case origin + "/v2/oauth/token":
                    Exchanges.Add(await request.Content.ReadAsStringAsync(cancellationToken));
                    if (Fault == "revoked")
                        return Json(new { error = "invalid_grant", error_description = "private" }, HttpStatusCode.BadRequest);
                    if (Fault == "throttled")
                    {
                        var busy = Json(new { }, HttpStatusCode.TooManyRequests);
                        busy.Headers.RetryAfter = new(TimeSpan.FromMinutes(2));
                        return busy;
                    }
                    var body = new Dictionary<string, string> { ["token_type"] = "Bearer", ["access_token"] = Sign() };
                    if (Rotate) body["refresh_token"] = "replacement-refresh";
                    return Json(body);
                default: throw new InvalidOperationException();
            }
        }

        private string Sign()
        {
            using var other = Fault == "signature" ? RSA.Create(2048) : null;
            var signing = UseEc
                ? new SigningCredentials(new ECDsaSecurityKey(_ecKey) { KeyId = KeyId + "-ec" }, SecurityAlgorithms.EcdsaSha256)
                : new SigningCredentials(new RsaSecurityKey(other ?? _key) { KeyId = KeyId }, SecurityAlgorithms.RsaSha256);
            var claims = JsonSerializer.Serialize(new
            {
                iss = Fault == "issuer" ? "example.invalid" : "https://login.eveonline.com/",
                aud = new[] { Fault == "missing-client" ? "other" : EveSso.ClientId, Fault == "missing-eve" ? "other" : "EVE Online" },
                azp = Fault == "azp" ? "unrelated" : EveSso.ClientId,
                sub = Fault == "subject" ? "USER:EVE:42" : Subject,
                name = "Pilot & One",
                owner = "synthetic-owner",
                scp = SingleScope ? (object)Scopes[0] : Fault == "scopes" ? [] : Scopes,
                exp = DateTimeOffset.UtcNow.AddMinutes(Fault == "expired" ? -5 : 20).ToUnixTimeSeconds()
            });
            return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(claims, signing);
        }

        private static HttpResponseMessage Json(object body, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _key.Dispose(); _ecKey.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
