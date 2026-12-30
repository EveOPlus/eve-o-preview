using System;
using System.Buffers.Text;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web;

namespace EveOPreview.Services.Esi;

/// <summary>One local browser session, with one outstanding consent request at a time.</summary>
internal sealed class LoopbackLogin(int port, Action<Uri, bool> launch)
{
    // Routing heuristic, not an EVE limit. Leave room for PKCE, the callback and
    // nested return-URL escaping. Never shorten the user's actual permission list.
    private const int DirectScopeBudget = 1400;
    private readonly SemaphoreSlim _route = new(1, 1);
    private string _origin, _encodedScopes, _start, _state, _verifier, _receipt, _message;
    // Only the current duplicate receipt owns the verified grant and its guarded save.
    private Func<CancellationToken, Task<string>> _replace;
    private bool _privateWindow, _success, _done;

    internal async Task RunAsync(Uri authorize, string[] scopes,
        Func<string, string, string, CancellationToken, Task<string>> exchange,
        Action<string> status, EsiSignIn signIn)
    {
        // An exclusive socket avoids HTTP.sys wildcard bindings and URL ACL installation.
        using var listener = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
        try { listener.Start(8); }
        catch (SocketException ex) { throw BindFailure(port, ex.SocketErrorCode); }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(signIn.Token);
        _origin = $"http://{listener.LocalEndpoint}";
        _encodedScopes = WebUtility.UrlEncode(string.Join(' ', scopes));
        stop.Token.ThrowIfCancellationRequested();
        _privateWindow = signIn.PrivateWindow;
        OpenBrowser();

        // Some browsers preconnect idle sockets. Accept a bounded number in parallel,
        // then serialize only complete requests so a callback cannot be consumed twice.
        try
        {
            await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => ServeAsync()).Append(RestartAsync())).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception) { throw new EsiException("The local EVE sign-in session ended unexpectedly. Please try again."); }
        finally { _replace = null; }
        signIn.Token.ThrowIfCancellationRequested();

        async Task RestartAsync()
        {
            try
            {
                while (await signIn.WaitForRestartAsync(stop.Token).ConfigureAwait(false))
                {
                    // Serialize with callbacks so we never cancel an exchange or a save in progress.
                    await _route.WaitAsync(stop.Token).ConfigureAwait(false);
                    try
                    {
                        stop.Token.ThrowIfCancellationRequested();
                        OpenBrowser(restart: true);
                        status("Continue in your browser.");
                    }
                    catch (EsiException ex) { status(ex.Message); }
                    finally { _route.Release(); }
                }
            }
            finally { stop.Cancel(); }
        }

        async Task ServeAsync()
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    using var client = await listener.AcceptTcpClientAsync(stop.Token).ConfigureAwait(false);
                    using var stream = client.GetStream();
                    try
                    {
                        string request = await ReadAsync(stream, stop.Token).ConfigureAwait(false);
                        await _route.WaitAsync(stop.Token).ConfigureAwait(false);
                        try
                        {
                            var reply = await HandleAsync(request, authorize, exchange, status,
                                stop.Token).ConfigureAwait(false);
                            await stream.WriteAsync(reply, stop.Token).ConfigureAwait(false);
                        }
                        finally
                        {
                            if (_done) stop.Cancel();
                            _route.Release();
                        }
                    }
                    catch (IOException) { /* Browser disconnected. Keep the pending sign-in alive. */ }
                    catch (OperationCanceledException) when (!stop.IsCancellationRequested) { /* Idle socket. */ }
                }
            }
            finally { stop.Cancel(); }
        }
    }

    private void OpenBrowser(bool restart = false)
    {
        // A long return URL can strand OTP on EVE's login page. Authenticate
        // the account separately on each new browser launch for those requests.
        // Adding another character in the same session never comes through here.
        bool accountFirst = restart || _encodedScopes.Length > DirectScopeBudget;
        var path = (restart ? "/retry/" : accountFirst ? "/account/" : "/start/") + Nonce();
        try { launch(new Uri(_origin + path), _privateWindow); }
        catch (EsiException) { throw; }
        catch (Exception) { throw new EsiException("Could not open your default browser for EVE sign-in."); }

        // All in-flight requests are serialized with this change. If launching
        // failed, the current receipt and any outstanding callback still work.
        _state = _verifier = _message = null;
        _replace = null;
        _success = false;
        _start = accountFirst ? null : path;
        _receipt = accountFirst ? path : null;
    }

    internal static EsiException BindFailure(int port, SocketError error) => new(error switch
    {
        SocketError.AccessDenied => $"Windows denied access to sign-in port {port} (10013). The port may be reserved or held exclusively by another app.",
        SocketError.AddressAlreadyInUse => $"Sign-in port {port} is in use (10048). Finish any other EVE-O sign-in on this PC and try again.",
        _ => $"Could not open local sign-in port {port} (socket error {(int)error})."
    });

    private byte[] Authorize(Uri endpoint)
    {
        _state = Nonce();
        _verifier = Nonce();
        var challenge = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(_verifier)));
        var request = $"{endpoint.AbsoluteUri}?response_type=code&client_id={EveSso.ClientId}" +
            $"&redirect_uri={Uri.EscapeDataString(_origin + "/callback")}" +
            $"&state={_state}&code_challenge_method=S256&code_challenge={challenge}" +
            "&scope=" + _encodedScopes;
        // Never wrap the scoped URL in EVE's sign-out or account login.
        return Redirect(request);
    }

    private async Task<byte[]> HandleAsync(string request, Uri authorize,
        Func<string, string, string, CancellationToken, Task<string>> exchange, Action<string> status,
        CancellationToken cancellation)
    {
        if ((_start != null && request == "GET " + _start)
            || (_receipt != null && request == "POST " + _receipt + "/another"))
        {
            _start = _receipt = null;
            _replace = null;
            status("Waiting for EVE sign-in in your browser.");
            return Authorize(authorize);
        }
        if (_receipt != null)
        {
            if (request == "GET " + _receipt)
            {
                if (_message == null)
                    return Page("Choose character", "When EVE shows “Logged in as”, check the name and close the EVE tab (Ctrl+W). Then choose your character here.",
                        _receipt, "Choose character", accountFirst: true);
                if (_replace != null)
                    return Page("Already connected", _message, _receipt, "Choose another character",
                        canSwitch: _privateWindow, canReplace: true);
                return Page(_success ? "Character connected" : "Sign-in incomplete", _message, _receipt,
                    _success ? "Add another character" : "Try again", canSwitch: _privateWindow);
            }
            if (_replace != null && request == "POST " + _receipt + "/replace")
                return await SaveAsync(_replace, status, cancellation, replacing: true).ConfigureAwait(false);
            if (_privateWindow && _message != null && request == "POST " + _receipt + "/switch")
            {
                try { OpenBrowser(); }
                catch (EsiException ex)
                {
                    status(ex.Message);
                    var details = _replace == null ? ex.Message : $"{ex.Message} {_message}";
                    return Page("Could not switch accounts", details, _receipt, "Use current account",
                        canSwitch: true, canReplace: _replace != null);
                }
                status("Continue in your browser.");
                return Page("Continue in the new window", "You can close this private window.", null);
            }
            if (request == "POST " + _receipt + "/done")
            {
                _replace = null;
                _done = true;
                return Page("All done", "Return to Eve-O Preview Plus. You can close this tab.", null);
            }
        }

        const string prefix = "GET /callback?";
        if (_state == null || !request.StartsWith(prefix, StringComparison.Ordinal)) return Rejected();
        var query = HttpUtility.ParseQueryString(request[prefix.Length..]);
        var code = query.GetValues("code");
        var error = query.GetValues("error");
        if (query.GetValues("state") is not [var state] || state != _state
            || (code == null) == (error == null) || (code ?? error) is not [{ Length: > 0 }])
            return Rejected();

        var verifier = _verifier;
        _state = _verifier = null;
        if (error != null)
        {
            _success = false;
            _message = "EVE sign-in was declined or cancelled. No character was added.";
            return Result(status);
        }
        status("Verifying EVE sign-in...");
        return await SaveAsync(token => exchange(code[0], verifier, _origin + "/callback", token), status, cancellation)
            .ConfigureAwait(false);
    }

    private async Task<byte[]> SaveAsync(Func<CancellationToken, Task<string>> save, Action<string> status,
        CancellationToken cancellation, bool replacing = false)
    {
        // Retire the action before awaiting storage. A failed or stale replacement also consumes it.
        _receipt = null;
        _replace = null;
        _success = false;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            var name = await save(cancellation).ConfigureAwait(false);
            _success = true;
            _message = $"{name} is connected to Eve-O Preview Plus.";
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (EsiDuplicateException ex) when (!replacing)
        {
            _replace = ex.ReplaceAsync;
            _message = ex.Message;
        }
        catch (EsiException ex) { _message = ex.Message; }
        catch (Exception) { _message = "Could not save this sign-in. Please try again."; }
        return Result(status);
    }

    private byte[] Result(Action<string> status)
    {
        status(_message);
        _receipt = "/result/" + Nonce();
        // Remove code and state from the address bar before rendering the receipt.
        return Redirect(_receipt);
    }

    private async Task<string> ReadAsync(NetworkStream stream, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        byte[] bytes = new byte[16 * 1024];
        int length = 0;
        while (length < bytes.Length)
        {
            int count = await stream.ReadAsync(bytes.AsMemory(length), timeout.Token).ConfigureAwait(false);
            if (count == 0) break;
            length += count;
            int end = bytes.AsSpan(0, length).IndexOf("\r\n\r\n"u8);
            if (end < 0) continue;
            if (end + 4 != length) break;
            var lines = Encoding.ASCII.GetString(bytes, 0, end).Split("\r\n");
            var parts = lines[0].Split(' ');
            if (parts is not ["GET" or "POST", _, "HTTP/1.1"]) break;
            var hosts = lines.Where(l => l.StartsWith("Host:", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (hosts.Length != 1 || "http://" + hosts[0][5..].Trim() != _origin) break;
            return parts[0] + " " + parts[1];
        }
        return "";
    }

    private static string Nonce() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
    private static byte[] Redirect(string url) => Reply("303 See Other", "", $"Location: {url}\r\n");
    private static byte[] Rejected() => Reply("400 Bad Request",
        "This sign-in link is no longer active. Select Restart sign-in in Eve-O Preview Plus.");

    private static byte[] Reply(string status, string body, string location = "") => Encoding.UTF8.GetBytes(
        $"HTTP/1.1 {status}\r\n{location}Connection: close\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\n" +
        "X-Content-Type-Options: nosniff\r\nContent-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; " +
        "base-uri 'none'; frame-ancestors 'none'\r\nContent-Type: text/html; charset=utf-8\r\n" +
        $"Content-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}");

    private static byte[] Page(string heading, string message, string receipt, string action = null,
        bool accountFirst = false, bool canSwitch = false, bool canReplace = false)
    {
        // The browser owns EVE's account tab. No opener, login parameters, or
        // automatic return to OAuth. The user checks the account on EVE first.
        const string account = """<a href="https://login.eveonline.com/" target="_blank" rel="noopener noreferrer">""";
        var alternative = canSwitch
            ? $"<button formaction=\"{receipt}/switch\">Switch account</button>"
            : account + "EVE account &#8599;</a>";
        var replace = canReplace ? $"<button formaction=\"{receipt}/replace\">Replace</button>" : "";
        var actions = receipt == null ? "" : $"""
            <form method="post" action="{receipt}/another">
                {(accountFirst ? account + "1. Sign in to EVE &#8599;</a>" : "")}
                <button>{(accountFirst ? "2. " : "")}{action}</button>
                {replace}
                {(accountFirst ? "" : alternative)}
                <button formaction="{receipt}/done">Done</button>
            </form>
            """;
        return Reply("200 OK", $$"""
            <!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{{heading}} | Eve-O Preview Plus</title>
            <style>
              body{margin:0;background:#101622;color:#edf3fc;font:16px/1.55 "Segoe UI",sans-serif;display:grid;min-height:100vh;place-items:center}
              main{margin:1.5rem;max-width:36rem;padding:clamp(1.5rem,6vw,3rem);background:#1b2534;border:1px solid #354559;border-radius:16px}
              header{font-size:.8rem;letter-spacing:.12em;color:#83d8ff;text-transform:uppercase;font-weight:600}
              h1{font-size:1.75rem;margin:.7rem 0}p{margin:0;overflow-wrap:anywhere}
              form{display:flex;gap:.7rem;flex-wrap:wrap;margin:1.5rem 0 0}
              button,a{background:#354559;color:white;font:inherit;font-weight:600;border:0;padding:.6rem 1rem;border-radius:6px;cursor:pointer;text-decoration:none}
              form>:first-child{background:#83d8ff;color:#0d1a2b}
              :is(button,a):is(:hover,:focus-visible){outline:2px solid white;outline-offset:2px}
            </style>
            <main><header>Eve-O Preview Plus</header><h1>{{heading}}</h1><p>{{WebUtility.HtmlEncode(message)}}</p>{{actions}}</main></html>
            """);
    }
}
