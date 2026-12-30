using System;
using System.IO;
using System.Linq;
using EveOPreview.Services.Esi;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed class EsiBrowserTests
{
    private static readonly Uri Landing = new("http://127.0.0.1:37268/start/synthetic");

    [Theory]
    [InlineData("chrome.exe", "--incognito")]
    [InlineData("msedge.exe", "--inprivate")]
    [InlineData("brave.exe", "--incognito")]
    [InlineData("VIVALDI.EXE", "--incognito")]
    [InlineData("firefox.exe", "--private-window")]
    public void PrivateLaunchUsesExplicitProfileAndOnlyTheLocalLandingPage(string executable, string mode)
    {
        string browser = Path.Combine(@"C:\Program Files\Browser", executable);
        const string profile = @"C:\Temp\user data & 01";
        var start = EsiBrowser.PrivateStart(browser, profile, Landing);
        Assert.Equal(browser, start.FileName);
        Assert.False(start.UseShellExecute);
        Assert.Empty(start.Arguments);
        var args = start.ArgumentList;
        Assert.Equal(Landing.AbsoluteUri, args.Last());
        Assert.Single(args, arg => arg.Contains("://", StringComparison.Ordinal));
        Assert.Contains(mode, args);
        if (mode == "--private-window")
        {
            Assert.Contains("--new-instance", args);
            Assert.Contains("--wait-for-browser", args);
            Assert.Contains("--profile", args);
            Assert.Equal(profile, args[args.IndexOf("--profile") + 1]);
            Assert.Equal(mode, args[^2]);
        }
        else
        {
            Assert.Contains("--new-window", args);
            Assert.Contains("--user-data-dir=" + profile, args);
        }
    }

    [Fact]
    public void UnknownBrowserCannotSilentlyUseAnExistingProfile()
    {
        var failure = Assert.Throws<EsiException>(() =>
            EsiBrowser.PrivateStart(@"C:\Program Files\Unknown\browser.exe", @"C:\Temp\user", Landing));
        Assert.Equal(EsiBrowser.Unavailable, failure.Message);
    }
}
