using System;
using System.IO;
using EveOPreview.Tests.Checks;
using Xunit.Runner.InProc.SystemConsole;

namespace EveOPreview.Tests;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Normal launches, including Test Explorer, use the xUnit runner.
        if (args.Length != 3 || args[0] != "--private-desktop")
            return ConsoleRunner.Run(args).GetAwaiter().GetResult();

        // The xUnit window tests launch this isolated STA worker automatically.
        using var output = new StreamWriter(args[2]) { AutoFlush = true };
        Console.SetOut(output);
        Console.SetError(output);
        try
        {
            // These two probes enumerate their own process and measure its handles.
            // Only the synthetic Form should contribute a candidate main window.
            // Starting an unrelated compositor also adds asynchronous handle churn.
            if (args[1] is not ("settings-window-session-discovery" or "settings-resources"))
                Infrastructure.TestAvalonia.Initialize();
            if (args[1].StartsWith("thumbnail-mouse-")) ThumbnailMouseTests.Check(args[1][16..]);
            else if (args[1] == "pointer-thread-exit") PointerDispatchTests.CheckNativeThreadExit();
            else if (args[1] == "pointer-menu-release") PointerDispatchTests.CheckMenuRelease();
            else if (args[1] == "hotkey-lifecycle") HotkeyTests.CheckLifecycle();
            else if (args[1] == "feature-controls") FeatureAvailabilityTests.CheckControls();
            else if (args[1] == "workspace-host") WorkspaceHostTests.CheckHost();
            else if (args[1] == "workspace-tray") WorkspaceHostTests.CheckTrayStartup();
            else if (args[1] == "workspace-dpi") WorkspaceHostTests.CheckHost(checkDpi: true);
            else if (args[1] == "workspace-composition") WorkspaceCompositionTests.CheckComposition();
            else if (args[1] == "workspace-hunter-map") HunterMapHostTests.CheckHost();
            else if (args[1] == "legacy-original-capture") LegacyBaselineTests.CaptureOriginal();
            else if (args[1] == "workspace-preview-pixels") WorkspacePreviewRenderingTests.CheckPixels();
            else if (args[1] == "workspace-client-capture") WorkspacePreviewRenderingTests.CheckClientCapture();
            else if (args[1] == "static-preview-capture") StaticPreviewCaptureTests.CheckStalledSource();
            else if (args[1] is "client-reversal-windowed" or "client-reversal-maximized")
                ClientWindowTransitionTests.CheckReversal(args[1] == "client-reversal-maximized");
            else if (args[1] == "workspace-native-visuals") WorkspaceVisualReviewTests.CaptureNative();
            else if (args[1] == "custom-audio-ui") CustomAudioTests.CheckUi();
            else if (args[1].StartsWith("settings-", StringComparison.Ordinal)) SettingsIntegrationTests.RunScenario(args[1][9..]);
            else if (args[1].StartsWith("session-", StringComparison.Ordinal)) WindowsShutdownTests.Check(args[1][8..]);
            else if (args[1].StartsWith("live-", StringComparison.Ordinal)) LiveThumbnailTests.RunScenario(args[1][5..]);
            else if (args[1] == "combat-overlay") CombatOverlayNativeTests.RunScenario();
            else if (args[1].StartsWith("native-overlay-", StringComparison.Ordinal)) NativeOverlayRenderingTests.RunScenario(args[1][15..]);
            else ThumbnailZOrderTests.RunScenario(args[1]);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
