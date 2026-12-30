using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace EveOPreview.Services.Esi;

/// <summary>Launches the system browser without handling EVE credentials or reading browser data.</summary>
internal static class EsiBrowser
{
    internal const string Unavailable = "Private window unavailable. Clear Private window to use your default browser normally.";

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int AssocQueryStringW(uint flags, uint query, string association, string verb,
        StringBuilder result, ref uint length);

    internal static void Open(Uri address, bool privateWindow)
    {
        if (!privateWindow)
        {
            using var browser = Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true });
            return;
        }

        DirectoryInfo profile = null;
        try
        {
            // Additional incognito windows normally share cookies. Give each
            // account a new profile, even when an older window is still open.
            var browser = DefaultBrowser();
            if (Restricted(browser)) throw new EsiException(Unavailable);
            profile = Directory.CreateTempSubdirectory("EveO-ESI-");
            var start = PrivateStart(browser, profile.FullName, address);
            var process = Process.Start(start) ?? throw new EsiException(Unavailable);
            _ = RemoveAfterExitAsync(process, profile, !start.ArgumentList.Contains("--wait-for-browser"));
        }
        catch (Exception)
        {
            if (profile != null) _ = RemoveAsync(profile);
            // Never silently continue in an existing signed-in profile.
            throw new EsiException(Unavailable);
        }
    }

    private static string DefaultBrowser()
    {
        // Resolve the actual loopback protocol through the shell. Registry
        // UserChoice and the effective browser can disagree on Windows 11.
        const uint isProtocol = 0x1000, executable = 2;
        uint length = 32768;
        var path = new StringBuilder((int)length);
        if (AssocQueryStringW(isProtocol, executable, "http", "open", path, ref length) != 0)
            throw new EsiException(Unavailable);
        var browser = path.ToString();
        if (!Path.IsPathFullyQualified(browser) || !File.Exists(browser)) throw new EsiException(Unavailable);
        return browser;
    }

    private static bool Restricted(string browser)
    {
        string name = Path.GetFileName(browser).ToLowerInvariant();
        string product = name switch
        {
            "chrome.exe" => @"Google\Chrome",
            "msedge.exe" => @"Microsoft\Edge",
            "brave.exe" => @"BraveSoftware\Brave",
            "vivaldi.exe" => "Vivaldi",
            "firefox.exe" => @"Mozilla\Firefox",
            _ => throw new EsiException(Unavailable)
        };
        // Mandatory policies can override command-line profile isolation.
        foreach (var root in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            using var key = root.OpenSubKey(@"SOFTWARE\Policies\" + product);
            string setting = name switch
            {
                "firefox.exe" => "DisablePrivateBrowsing",
                "msedge.exe" => "InPrivateModeAvailability",
                _ => "IncognitoModeAvailability"
            };
            if (key?.GetValue(setting) is 1 || key?.GetValue("UserDataDir") != null) return true;
        }
        return false;
    }

    internal static ProcessStartInfo PrivateStart(string browser, string profile, Uri address)
    {
        var start = new ProcessStartInfo(browser) { UseShellExecute = false };
        var args = start.ArgumentList;
        switch (Path.GetFileName(browser).ToLowerInvariant())
        {
            case "firefox.exe":
                args.Add("--new-instance");
                args.Add("--wait-for-browser");
                args.Add("--profile");
                args.Add(profile);
                args.Add("--private-window");
                break;
            case "msedge.exe":
            case "chrome.exe":
            case "brave.exe":
            case "vivaldi.exe":
                args.Add(browser.EndsWith("msedge.exe", StringComparison.OrdinalIgnoreCase) ? "--inprivate" : "--incognito");
                args.Add("--user-data-dir=" + profile);
                args.Add("--no-first-run");
                args.Add("--no-default-browser-check");
                args.Add("--new-window");
                break;
            default:
                throw new EsiException(Unavailable);
        }
        args.Add(address.AbsoluteUri);
        return start;
    }

    private static async Task RemoveAfterExitAsync(Process process, DirectoryInfo profile, bool chromium)
    {
        using (process)
        {
            // Edge's launcher can exit before its browser starts. Observe the
            // profile's lifetime lock and wait for both the process and the lock.
            string file = Path.Combine(profile.FullName, "lockfile");
            if (chromium)
            {
                for (int i = 0; i < 120 && !File.Exists(file); i++)
                    await Task.Delay(250).ConfigureAwait(false);
                if (!File.Exists(file)) return;
            }
            try
            {
                await process.WaitForExitAsync().ConfigureAwait(false);
            }
            catch (Exception) { return; } // Never remove a possibly live profile.
            while (chromium && File.Exists(file)) await Task.Delay(2000).ConfigureAwait(false);
        }
        await RemoveAsync(profile).ConfigureAwait(false);
    }

    private static async Task RemoveAsync(DirectoryInfo profile)
    {
        // Only the unique directory created for this launch. Browser helpers
        // may retain file handles briefly after the main process exits.
        foreach (int delay in new[] { 250, 1000, 5000 })
        {
            await Task.Delay(delay).ConfigureAwait(false);
            try { profile.Delete(recursive: true); return; }
            catch (DirectoryNotFoundException) { return; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
