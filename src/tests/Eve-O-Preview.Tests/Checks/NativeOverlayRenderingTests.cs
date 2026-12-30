using EveOPreview.Preview;
using EveOPreview.Tests.Infrastructure;
using EveOPreview.View.Rendering;
using EveOPreview.View;
using EveOPreview.Configuration.Implementation;
using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.IO;
using EveOPreview.UI;
using EveOPreview.Configuration;
using EveOPreview.Services;
using EveOPreview.Services.Interface;
using EveOPreview.Input;
using MediatR;
using Serilog;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed class NativeOverlayRenderingTests(ITestOutputHelper output)
{
    [Fact]
    public Task NativeSceneChangesDoNotRequireAFrameLoopOrStealFocus() =>
        PrivateDesktopRunner.RunAsync("native-overlay-retained", output);

    [Fact]
    public Task NativeDevicesSurviveIndependentPreviewLifetimes() =>
        PrivateDesktopRunner.RunAsync("native-overlay-lifetime", output);

    [Fact]
    public Task NativeHostPreservesTitleSettingsWhenFallingBackAfterDeviceLoss() =>
        PrivateDesktopRunner.RunAsync("native-overlay-host", output);

    [Fact]
    public Task NativeWin32UpdateFailureReplaysTheSceneOnTheSamePopup() =>
        PrivateDesktopRunner.RunAsync("native-overlay-host-win32", output);

    [Fact]
    public Task NativeInitializationFailureCreatesAUsableCompatibilityWindow() =>
        PrivateDesktopRunner.RunAsync("native-overlay-initialization", output);

    [Fact]
    public Task TransientLayeredSetupFailureReplaysTheLatestSceneOnMaintenance() =>
        PrivateDesktopRunner.RunAsync("native-overlay-software-retry", output);

    [Fact]
    public Task ClosingTheOwnerReleasesNativeAndSoftwareResourcesExactlyOnce() =>
        PrivateDesktopRunner.RunAsync("native-overlay-owner", output);

    [Fact]
    public Task CompatibilityRetainsOneBoundedSurfaceAndSkipsUnchangedFrames() =>
        PrivateDesktopRunner.RunAsync("native-overlay-software", output);

    [Fact]
    public Task MaintenanceQuarantinesARemovedSharedDeviceAndRecoversIdleOverlays() =>
        PrivateDesktopRunner.RunAsync("native-overlay-health", output);

    [Fact]
    public Task DeviceFailureImmediatelyInsetsTheImageAndTintOnTheSamePopup() =>
        PrivateDesktopRunner.RunAsync("native-overlay-recovery", output);

    [Fact]
    public Task FocusPrecedesImmediateRetainedHighlightWithoutDwmUpdatesDuringRapidSwitching() =>
        PrivateDesktopRunner.RunAsync("native-overlay-highlight", output);

    [Fact]
    public Task AlertBoundsClipTheAnimatedChildWithoutUploadingOrRestartingSurfaces() =>
        PrivateDesktopRunner.RunAsync("native-overlay-clipping", output);

    [Fact]
    public Task ChangingTextReusesSurfacesAndShrinkingReleasesLargeAllocations() =>
        PrivateDesktopRunner.RunAsync("native-overlay-reuse", output);

    [Theory]
    [InlineData("native")]
    [InlineData("compatibility")]
    public Task HiddenOverlaysDeferUpdatesAndRestoreLatestScene(string renderer) =>
        PrivateDesktopRunner.RunAsync("native-overlay-hidden-" + renderer, output);

    [Theory]
    [InlineData(CycleMarkerStyle.CircleSlash)]
    [InlineData(CycleMarkerStyle.Cross)]
    [InlineData(CycleMarkerStyle.Pause)]
    public void HidingTheTitlePreservesTheSelectedMarkerOnAnAlphaSurface(CycleMarkerStyle style)
    {
        var scene = new OverlayScene { Title = "Must stay hidden", ShowTitle = false, CycleSkipped = true,
            MarkerStyle = style, MarkerColor = 0xFF00FF00, Font = new OverlayFont(Size: 20, OffsetX: 13, OffsetY: 17) };
        using var bitmap = OverlaySceneRasterizer.Render(scene, new PreviewSize(160, 80));
        int markerPixels = 0;
        for (int y = 0; y < bitmap.Height; y++)
            for (int x = 0; x < bitmap.Width; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.A == 0) continue;
                Assert.InRange(x, 12, 37);
                Assert.InRange(y, 17, 44);
                if (pixel.G > 180 && pixel.R < 40) markerPixels++;
            }
        Assert.True(markerPixels > 8, "The configured skip marker must remain visible when the title is disabled.");
        using var empty = OverlaySceneRasterizer.Render(scene with { CycleSkipped = false }, new PreviewSize(160, 80));
        Assert.All(Enumerable.Range(0, empty.Width), x =>
            Assert.All(Enumerable.Range(0, empty.Height), y => Assert.Equal(0, empty.GetPixel(x, y).A)));
    }

    [Fact]
    public void NativeTitleRetainsFontOffsetsOutlineAndSmoothAlphaEdges()
    {
        var scene = new OverlayScene { Title = "Abc", Font = new OverlayFont(Family: "Consolas", Size: 24,
            Style: OverlayFontStyle.Bold | OverlayFontStyle.Italic, Foreground: 0xFFFFFFFF,
            Outline: 0xFFFF0000, OutlineWidth: 2, OffsetX: 12, OffsetY: 9) };
        using var first = OverlaySceneRasterizer.Render(scene, new PreviewSize(180, 80));
        using var moved = OverlaySceneRasterizer.Render(scene with { Font = scene.Font with { OffsetX = 25, OffsetY = 20 } }, new PreviewSize(180, 80));
        int foreground = 0, outline = 0, alpha = 0;
        for (int y = 0; y < first.Height - 11; y++)
            for (int x = 0; x < first.Width - 13; x++)
            {
                Color pixel = first.GetPixel(x, y);
                Assert.Equal(pixel.ToArgb(), moved.GetPixel(x + 13, y + 11).ToArgb());
                if (pixel.A > 240 && pixel.R > 240 && pixel.G > 240 && pixel.B > 240) foreground++;
                if (pixel.A > 200 && pixel.R > 200 && pixel.G < 40) outline++;
                if (pixel.A > 0 && pixel.A < 255) alpha++;
            }
        Assert.True(foreground > 20 && outline > 20 && alpha > 20, "Title must retain fill, outline, and antialiased alpha edges.");
    }

    [Fact]
    public void SettingsPreviewUsesNativeFontAndMarkerRenderingWhenSelected()
    {
        var settings = new Dictionary<string, string>
        {
            ["PreviewOverlayRenderer"] = "NativeComposition", ["ThumbnailWidth"] = "220", ["ThumbnailHeight"] = "90",
            ["TitleFontName"] = "Consolas", ["TitleFontSize"] = "21.5", ["TitleFontStyle"] = "Bold, Italic",
            ["TitleFontForeColor"] = "#FFFFFF", ["TitleFontOutlineColor"] = "#FF0000", ["TitleFontOutlineWidth"] = "2.5",
            ["TitleFontOffsetLeft"] = "17", ["TitleFontOffsetTop"] = "12", ["CycleSkipIndicatorStyle"] = "Cross",
            ["CycleSkipIndicatorColor"] = "#00FF00"
        };
        var renderer = new WindowsWorkspacePreviewRenderer();
        var rendered = renderer.RenderPreview(new WorkspacePreviewRequest(settings, "EVE - Native sample", Active: false, CycleSkipped: true));
        using var stream = new MemoryStream(rendered.Png);
        using var actual = new Bitmap(stream);
        using var expected = new Bitmap(220, 90);
        using (var graphics = Graphics.FromImage(expected))
        {
            graphics.Clear(Color.FromArgb(16, 24, 37));
            OverlaySceneRasterizer.Draw(graphics, new OverlayScene
            {
                Title = "Native sample", CycleSkipped = true, MarkerStyle = CycleMarkerStyle.Cross, MarkerColor = 0xFF00FF00,
                Font = new OverlayFont("Consolas", 21.5f, OverlayFontStyle.Bold | OverlayFontStyle.Italic,
                    0xFFFFFFFF, 0xFFFF0000, 2.5f, 17, 12)
            }, new PreviewSize(220, 90));
        }
        Assert.Equal(expected.Size, actual.Size);
        for (int y = 0; y < actual.Height; y++)
            for (int x = 0; x < actual.Width; x++)
                Assert.Equal(expected.GetPixel(x, y).ToArgb(), actual.GetPixel(x, y).ToArgb());
    }

    [Fact]
    public void CroppedAssetsPreserveVisibleInkAtNegativeOffsetsAndWrappedText()
    {
        var method = typeof(OverlaySceneRasterizer).GetMethod("RenderAsset", BindingFlags.Static | BindingFlags.NonPublic)!;
        foreach (var scene in new[]
        {
            new OverlayScene { Title = "A title that wraps", Font = new OverlayFont(Size: 24, OffsetX: -8, OffsetY: -4, OutlineWidth: 3), CycleSkipped = true },
            new OverlayScene { Title = "Small", Font = new OverlayFont(Size: 14.25f, OffsetX: 10, OffsetY: 20, OutlineWidth: 2.5f) },
            new OverlayScene { ShowTitle = false, CycleSkipped = true, MarkerStyle = CycleMarkerStyle.Pause, Font = new OverlayFont(OffsetX: -3, OffsetY: 11) },
            new OverlayScene { ShowTitle = false, Stats = [new OverlayStat("Test counter", "84"), new OverlayStat("Test label", "Sample")] },
            new OverlayScene { ShowTitle = false, CycleSkipped = true, Font = new OverlayFont(OffsetX: 131, OffsetY: 8) },
            new OverlayScene { ShowTitle = false, CycleSkipped = true, Font = new OverlayFont(OffsetX: 8, OffsetY: 100) },
            new OverlayScene { ShowTitle = false, CycleSkipped = true, Font = new OverlayFont(OffsetX: 400, OffsetY: 500) }
        })
        {
            var size = new PreviewSize(130, 100);
            using var complete = OverlaySceneRasterizer.Render(scene, size);
            var renderedAsset = method.Invoke(null, [scene, size, true, true]);
            if (renderedAsset == null)
            {
                for (int y = 0; y < size.Height; y++)
                    for (int x = 0; x < size.Width; x++)
                        Assert.Equal(0, complete.GetPixel(x, y).A);
                continue;
            }
            using var asset = Assert.IsAssignableFrom<IDisposable>(renderedAsset);
            var assetType = asset.GetType();
            var cropped = Assert.IsType<Bitmap>(assetType.GetProperty("Bitmap")!.GetValue(asset));
            int left = (int)assetType.GetProperty("X")!.GetValue(asset)!;
            int top = (int)assetType.GetProperty("Y")!.GetValue(asset)!;
            using var restored = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var graphics = Graphics.FromImage(restored)) graphics.DrawImageUnscaled(cropped, left, top);
            for (int y = 0; y < size.Height; y++)
                for (int x = 0; x < size.Width; x++)
                    Assert.Equal(complete.GetPixel(x, y).ToArgb(), restored.GetPixel(x, y).ToArgb());
        }
    }

    internal static void RunScenario(string scenario)
    {
        using var client = new Form { Text = "EVE - Native overlay simulated client", ClientSize = new Size(320, 180) };
        client.Show(); client.Activate(); TestAvalonia.Pump();
        Native.SetActiveWindow(client.Handle);
        Assert.Equal(client.Handle, Native.GetActiveWindow());
        nint foreground = Native.GetForegroundWindow();
        if (scenario.StartsWith("hidden-", StringComparison.Ordinal))
        {
            CheckHiddenOverlay(client, foreground, scenario == "hidden-native");
            return;
        }
        if (scenario == "highlight")
        {
            CheckActiveHighlight(client, foreground);
            return;
        }
        if (scenario == "health")
        {
            CheckDeviceMaintenance(client, foreground);
            return;
        }
        if (scenario == "recovery")
        {
            string path = Path.Combine(Path.GetTempPath(), "EveOPreviewRecovery-" + Guid.NewGuid().ToString("N") + ".json");
            try { CheckActiveRecovery(client, foreground, path); }
            finally { File.Delete(path); }
            return;
        }
        if (scenario == "initialization")
        {
            using var owner = new OverlayOwner();
            using var overlay = new OccupiedCompositionOverlay(owner) { ClientSize = new Size(320, 180) };
            var original = overlay.Handle;
            overlay.SetOverlayLabel("Fallback title"); overlay.Show();
            Assert.Equal(OverlayRendererKind.Legacy, overlay.RendererKind);
            Assert.Equal(original, overlay.Handle);
            CheckPopup(owner, overlay, true);
            var software = Assert.IsType<CompatibilityOverlayRenderer>(overlay.Renderer);
            Assert.True(software.PresentCount > 0);
            Assert.NotNull(software.Buffer);
            Assert.True(Native.IsWindowVisible(overlay.Handle));
            Assert.Equal(client.Handle, Native.GetActiveWindow());
            Assert.Equal(foreground, Native.GetForegroundWindow());
            return;
        }
        if (scenario == "owner")
        {
            CheckOwnerTeardown(client, foreground);
            return;
        }
        if (scenario == "software")
        {
            CheckSoftwareBuffer(client, foreground);
            return;
        }
        if (scenario == "software-retry")
        {
            CheckSoftwareRetry(client, foreground);
            return;
        }
        if (scenario is "host" or "host-win32")
        {
            CheckProductionHost(client, foreground, win32Failure: scenario == "host-win32");
            return;
        }
        using var host = new CompositionHost { Owner = client, ClientSize = new Size(320, 180) };
        host.Show();
        using var renderer = new NativeCompositionOverlayRenderer(host.Handle);
        var scene = new OverlayScene { Title = "Retained scene", CycleSkipped = true, Font = new OverlayFont(Size: 18),
            Stats = [new OverlayStat("Test counter", "500")] };
        renderer.Resize(new PreviewSize(320, 180)); renderer.SetScene(scene); renderer.WaitForPendingCommit();
        Assert.Equal(client.Handle, Native.GetActiveWindow());
        Assert.Equal(foreground, Native.GetForegroundWindow());

        if (scenario == "retained")
        {
            long uploads = renderer.SurfaceUploadCount, commits = renderer.CommitCount;
            for (int count = 0; count < 500; count++)
            {
                renderer.Resize(new PreviewSize(320, 180));
                renderer.SetScene(scene with { Stats = [new OverlayStat("Test counter", "500")] });
                renderer.SetOpacity(1); renderer.SetVisible(true);
            }
            Assert.Equal(uploads, renderer.SurfaceUploadCount);
            Assert.Equal(commits, renderer.CommitCount);
            renderer.ShowAlert(new PreviewAlert(DurationSeconds: 0.05, ShakePixels: 4));
            renderer.WaitForPendingCommit();
            long alertUploads = renderer.SurfaceUploadCount;
            renderer.ShowAlert(new PreviewAlert(DurationSeconds: 0.05, Intensity: 0.5, ShakePixels: 2));
            Assert.Equal(alertUploads, renderer.SurfaceUploadCount);
            renderer.SetVisible(false);
            commits = renderer.CommitCount;
            renderer.ShowAlert(new PreviewAlert(Color: 0xFF00FF00));
            Assert.Equal(commits, renderer.CommitCount);
            Assert.Equal(alertUploads, renderer.SurfaceUploadCount);
            renderer.ClearAlerts();
            Assert.Equal(commits, renderer.CommitCount);
            renderer.SetVisible(true); renderer.WaitForPendingCommit();
            renderer.Resize(new PreviewSize(9600, 5400));
            renderer.ShowAlert(new PreviewAlert());
            Assert.InRange(renderer.SceneSurfacePixels, 1, 100_000);
            Assert.Equal(2, renderer.AlertSurfacePixels);
            uploads = renderer.SurfaceUploadCount;
            renderer.SetScene(scene with { Stats = [new OverlayStat("Test counter", "501")] });
            Assert.Equal(uploads + 1, renderer.SurfaceUploadCount);
            Console.WriteLine($"9600x5400 viewport retains {renderer.SceneSurfacePixels} title/stat pixels and {renderer.AlertSurfacePixels} alert pixels.");
        }
        else if (scenario == "reuse")
        {
            var text = scene with { Font = new OverlayFont(Family: "Consolas", Size: 18),
                StatsStyle = new OverlayStatsStyle { FontFamily = "Consolas" }, Stats = [new OverlayStat("", "888")] };
            renderer.SetScene(text);
            long allocations = renderer.SurfaceAllocationCount, uploads = renderer.SurfaceUploadCount;
            for (int i = 0; i < 100; i++)
                renderer.SetScene(text with { Stats = [new OverlayStat("", "888", i % 2 == 0 ? 0xFFFF0000 : 0xFF00FF00)] });
            Assert.Equal(allocations, renderer.SurfaceAllocationCount);
            Assert.Equal(uploads + 100, renderer.SurfaceUploadCount);
            // Real counter changes in a fixed-width font also retain the GPU surface.
            renderer.SetScene(text with { Stats = [new OverlayStat("", "808")] });
            long counterAllocations = renderer.SurfaceAllocationCount;
            for (int i = 0; i < 100; i++)
                renderer.SetScene(text with { Stats = [new OverlayStat("", i % 2 == 0 ? "888" : "808")] });
            Assert.Equal(counterAllocations, renderer.SurfaceAllocationCount);
            long smallPixels = renderer.SceneSurfacePixels;
            renderer.SetScene(text with { Stats = [new OverlayStat("", "888888888888888888")] });
            Assert.True(renderer.SceneSurfacePixels > smallPixels);
            renderer.SetScene(text);
            Assert.Equal(smallPixels, renderer.SceneSurfacePixels);
            renderer.SetScene(text with { ShowTitle = false, Stats = [] });
            renderer.SetScene(text with { ShowTitle = false, CycleSkipped = false, Stats = [] });
            Assert.Equal(0, renderer.SceneSurfacePixels);
            renderer.SetScene(text); renderer.WaitForPendingCommit();
            Assert.True(renderer.SceneSurfacePixels > 0);
        }
        else if (scenario == "clipping")
        {
            renderer.ShowAlert(new PreviewAlert(DurationSeconds: 0.1, Intensity: 1, ShakePixels: 24));
            long uploads = renderer.SurfaceUploadCount;
            foreach (var (requested, expected) in new (PreviewRect? Requested, PreviewRect Expected)[]
            {
                (new PreviewRect(2, 1, 316, 178), new PreviewRect(2, 1, 316, 178)),
                (new PreviewRect(11, 6, 298, 168), new PreviewRect(11, 6, 298, 168)),
                (new PreviewRect(-10, -20, 50, 70), new PreviewRect(0, 0, 40, 50)),
                (new PreviewRect(320, 180, 1, 1), new PreviewRect(320, 180, 0, 0)),
                (new PreviewRect(8, 9, -5, -6), new PreviewRect(8, 9, 0, 0)),
                (new PreviewRect(int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue), new PreviewRect(320, 180, 0, 0)),
                (null, new PreviewRect(0, 0, 320, 180))
            })
            {
                renderer.SetScene(scene with { AlertBounds = requested });
                renderer.WaitForPendingCommit();
                Assert.Equal(expected, renderer.AlertClipBounds);
                Assert.Equal(uploads, renderer.SurfaceUploadCount);
            }
            long commits = renderer.CommitCount;
            Thread.Sleep(150); TestAvalonia.Pump();
            Assert.Equal(commits, renderer.CommitCount);
            Assert.Equal(new PreviewRect(0, 0, 320, 180), renderer.AlertClipBounds);
            renderer.ClearAlerts();
            Assert.Equal(new PreviewRect(0, 0, 320, 180), renderer.AlertClipBounds);
        }
        else
        {
            // A survivor exercises a shared hardware device while other preview
            // targets, content surfaces, and in-flight animations are disposed.
            for (int cycle = 0; cycle < 24; cycle++)
            {
                using var secondHost = new CompositionHost { Owner = client, ClientSize = new Size(240, 140) };
                using var second = new NativeCompositionOverlayRenderer(secondHost.Handle);
                second.Resize(new PreviewSize(240, 140)); second.SetScene(scene);
                long survivorCommits = renderer.CommitCount, survivorUploads = renderer.SurfaceUploadCount;
                second.ShowAlert(new PreviewAlert(DurationSeconds: 10, ShakePixels: 8));
                Assert.Equal(survivorCommits, renderer.CommitCount);
                Assert.Equal(survivorUploads, renderer.SurfaceUploadCount);
                second.SetScene(scene with { Title = "Changing title " + cycle });
                second.Resize(new PreviewSize(220, 130));
                renderer.SetScene(scene with { Title = "Surviving title " + cycle });
                renderer.WaitForPendingCommit();
            }
            renderer.ShowAlert(new PreviewAlert(ReducedMotion: true)); renderer.ClearAlerts();
            renderer.SetScene(scene); renderer.WaitForPendingCommit();
        }
        Assert.Equal(client.Handle, Native.GetActiveWindow());
        Assert.Equal(foreground, Native.GetForegroundWindow());
    }

    private static void CheckProductionHost(Form client, nint foreground, bool win32Failure)
    {
        using var owner = new OverlayOwner();
        using var overlay = new UpdateFailureOverlay(owner, win32Failure)
        { ClientSize = new Size(320, 180), Location = new Point(25, 35) };
        overlay.SetOverlayLabel("Configured native title");
        overlay.SetOverlayFont(new FontSettings { Name = "Consolas", Size = 19, Style = FontStyle.Bold,
            ForeColor = Color.White, OutlineColor = Color.Red, OutlineWidth = 2,
            PositionOffsetFromLeft = 17, PositionOffsetFromTop = 13 });
        overlay.SetCycleSkipIndicator(true, "Pause", Color.Lime);
        overlay.Show(); overlay.Opacity = 0.7;
        Assert.Equal(OverlayRendererKind.NativeComposition, overlay.RendererKind);
        Assert.True(overlay.GraphicsCapabilities.HasFlag(OverlayCapabilities.CompositorAnimations));
        CheckPopup(owner, overlay, false);
        Assert.Equal(client.Handle, Native.GetActiveWindow());
        Assert.Equal(foreground, Native.GetForegroundWindow());
        overlay.Hide(); overlay.Show();
        nint originalHandle = overlay.Handle;
        overlay.FailUpdate = true;
        overlay.SetOverlayLabel("Latest title");
        Assert.Equal(OverlayRendererKind.Legacy, overlay.RendererKind);
        Assert.Equal(OverlayCapabilities.Title | OverlayCapabilities.CycleMarker | OverlayCapabilities.Stats, overlay.GraphicsCapabilities);
        CheckPopup(owner, overlay, true);
        Assert.Equal(originalHandle, overlay.Handle);
        Assert.Equal(1, overlay.NativeDisposals);
        var compatibility = Assert.IsType<CompatibilityOverlayRenderer>(overlay.Renderer);
        Assert.True(compatibility.PresentCount > 0);
        Assert.Equal("Latest title", overlay.Scene.Title);
        Assert.Equal(19, overlay.Scene.Font.Size);
        Assert.Equal((17, 13), (overlay.Scene.Font.OffsetX, overlay.Scene.Font.OffsetY));
        CheckSoftwarePixels(overlay, compatibility);
        Assert.Equal(0.7, overlay.Opacity);
        Assert.Equal(client.Handle, Native.GetActiveWindow());
        Assert.Equal(foreground, Native.GetForegroundWindow());
    }

    private static void CheckSoftwareRetry(Form client, nint foreground)
    {
        using var owner = new OverlayOwner();
        using var overlay = new UpdateFailureOverlay(owner)
            { ClientSize = new Size(320, 180), FailFirstSoftwareSetup = true };
        overlay.SetOverlayLabel("Initial text");
        overlay.Show();
        var popup = overlay.Handle;
        overlay.FailUpdate = true;
        overlay.SetOverlayLabel("Failed update");
        Assert.Null(overlay.Renderer);
        Assert.Equal("Failed update", overlay.Scene.Title);
        Assert.Equal(popup, overlay.Handle);
        Assert.Equal(1, overlay.NativeDisposals);
        Assert.Equal(1, overlay.SoftwareAttempts);
        overlay.SetOverlayLabel("Queued after device loss");
        overlay.MaintainGraphics();
        CheckPopup(owner, overlay, true);
        Assert.Equal(popup, overlay.Handle);
        Assert.Equal("Queued after device loss", overlay.Scene.Title);
        var software = Assert.IsType<CompatibilityOverlayRenderer>(overlay.Renderer);
        Assert.Equal(1, software.PresentCount);
        CheckSoftwarePixels(overlay, software);
        overlay.MaintainGraphics();
        Assert.Equal(1, software.PresentCount);
        Assert.Equal(1, overlay.NativeAttempts);
        Assert.Equal(2, overlay.SoftwareAttempts);
        overlay.Dispose();
        Assert.Equal(1, overlay.NativeDisposals);
        Assert.Null(software.Buffer);
        Assert.Equal(client.Handle, Native.GetActiveWindow());
        Assert.Equal(foreground, Native.GetForegroundWindow());
    }

    private static void CheckSoftwarePixels(ThumbnailOverlay overlay, CompatibilityOverlayRenderer software)
    {
        using var expected = OverlaySceneRasterizer.Render(overlay.Scene, new(overlay.Size.Width, overlay.Size.Height));
        Assert.Equal(expected.Size, software.Buffer.Size);
        for (int y = 0; y < expected.Height; y++)
            for (int x = 0; x < expected.Width; x++)
                Assert.Equal(expected.GetPixel(x, y).ToArgb(), software.Buffer.GetPixel(x, y).ToArgb());
    }

    private static void CheckPopup(OverlayOwner owner, ThumbnailOverlay overlay, bool layered)
    {
        Assert.NotEqual(IntPtr.Zero, overlay.Handle);
        Assert.Equal(owner.Handle, Native.GetWindow(overlay.Handle, 4)); // GW_OWNER
        Assert.Equal(GetWindowThreadProcessId(owner.Handle, 0), GetWindowThreadProcessId(overlay.Handle, 0));
        Assert.True((Native.GetWindowLong(overlay.Handle, -16) & int.MinValue) != 0); // WS_POPUP
        int styles = Native.GetWindowLong(overlay.Handle, -20);
        const int required = 0x00200000 | 0x08000000 | 0x80 | 0x20; // No redirection, no activation, tool window, transparent.
        Assert.Equal(required, styles & required);
        Assert.Equal(layered, (styles & 0x00080000) != 0);
        var point = overlay.PointToScreen(new Point(40, 40));
        Assert.Equal(new nint(-1), SendMessage(overlay.Handle, 0x0084, 0, (nint)((point.Y << 16) | (point.X & 0xffff))));
        Assert.Equal(new nint(3), SendMessage(overlay.Handle, 0x0021, owner.Handle, 0)); // MA_NOACTIVATE
    }

    private static void CheckOwnerTeardown(Form client, nint foreground)
    {
        for (int i = 0; i < 6; i++)
        {
            using var owner = new OverlayOwner();
            using var overlay = new UpdateFailureOverlay(owner) { ClientSize = new Size(320, 180) };
            overlay.SetOverlayLabel("Owned popup");
            overlay.Show();
            var popup = overlay.Handle;
            bool fallback = i % 2 == 1;
            if (fallback)
            {
                overlay.FailUpdate = true;
                overlay.SetOverlayLabel("Recovered popup");
            }
            var software = fallback ? Assert.IsType<CompatibilityOverlayRenderer>(overlay.Renderer) : null;
            CheckPopup(owner, overlay, fallback);
            Assert.Equal(fallback ? 1 : 0, overlay.NativeDisposals);
            if (i % 3 == 2) overlay.Hide();

            // Let Windows destroy its owned popup without calling ThumbnailOverlay.Dispose first.
            owner.Close();
            Assert.True(overlay.IsDisposed);
            Assert.Equal(IntPtr.Zero, overlay.Handle);
            Assert.False(IsWindow(popup));
            Assert.True(overlay.DisposedWhileWindowExisted);
            Assert.Null(software?.Buffer);
            Assert.Throws<ObjectDisposedException>(overlay.Show);
            overlay.Dispose();
            overlay.Dispose();
            Assert.Equal(1, overlay.NativeDisposals);
        }
        Assert.Equal(client.Handle, Native.GetActiveWindow());
        Assert.Equal(foreground, Native.GetForegroundWindow());
    }

    private static void CheckSoftwareBuffer(Form client, nint foreground)
    {
        using var owner = new OverlayOwner();
        using var overlay = new ThumbnailOverlay(owner, OverlayRendererKind.Legacy)
            { ClientSize = new Size(384, 216), Location = new Point(25, 35) };
        overlay.SetOverlayLabel("Stable");
        overlay.Show();
        CheckPopup(owner, overlay, true);
        var renderer = Assert.IsType<CompatibilityOverlayRenderer>(overlay.Renderer);
        long presents = renderer.PresentCount;
        long allocations = renderer.BufferAllocationCount;
        var buffer = renderer.Buffer;
        Assert.Equal(new Size(384, 216), buffer.Size);
        for (int i = 0; i < 50; i++)
        {
            overlay.SetOverlayLabel("Stable");
            overlay.ClientSize = new Size(384, 216);
            overlay.Opacity = 1;
            overlay.RestoreGraphicsVisibility();
            overlay.Refresh();
        }
        Assert.Equal(presents, renderer.PresentCount);
        for (int i = 0; i < 50; i++) overlay.SetOverlayLabel("Update " + i);
        Assert.Equal(presents + 50, renderer.PresentCount);
        Assert.Equal(allocations, renderer.BufferAllocationCount);
        Assert.Same(buffer, renderer.Buffer);

        // Exercise maximum 25x zoom on the popup alone. Only a small corner can be visible.
        var desktop = SystemInformation.VirtualScreen;
        overlay.Location = new Point(desktop.Right - 384, desktop.Bottom - 216);
        overlay.ClientSize = new Size(384 * 25, 216 * 25);
        overlay.SetDamageFlash(null, 0x804080FF);
        var zoomBuffer = renderer.Buffer;
        Assert.InRange((long)zoomBuffer.Width * zoomBuffer.Height, 1, CompatibilityOverlayRenderer.MaxBufferPixels);
        Assert.True(zoomBuffer.Width <= 384 && zoomBuffer.Height <= 216);
        Assert.Equal(128, zoomBuffer.GetPixel(0, 0).A);
        overlay.Location = new Point(desktop.Right + 1, desktop.Bottom + 1);
        Assert.Null(renderer.Buffer);
        overlay.Location = new Point(desktop.Left - overlay.Size.Width + 160, desktop.Top - overlay.Size.Height + 90);
        Assert.Equal(new Size(160, 90), renderer.Buffer.Size);
        Assert.Equal(128, renderer.Buffer.GetPixel(159, 89).A);
        overlay.ClientSize = new Size(190, 110);
        overlay.Location = new Point(25, 35);
        Assert.Equal(new Size(190, 110), renderer.Buffer.Size);
        // A leaked HBITMAP or memory DC per replacement will grow this count on every resize.
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        uint handles = GetGuiResources(process.Handle, 0);
        Assert.NotEqual(0u, handles);
        for (int i = 0; i < 32; i++) overlay.ClientSize = new Size(210 + i, 140 + i);
        Assert.True(GetGuiResources(process.Handle, 0) <= handles + 2, "Resizing must release the old DIB and DC.");
        overlay.Dispose();
        Assert.Null(renderer.Buffer);
        Assert.Equal(client.Handle, Native.GetActiveWindow());
        Assert.Equal(foreground, Native.GetForegroundWindow());
    }

    private static void CheckHiddenOverlay(Form client, nint foreground, bool native)
    {
        using var owner = new OverlayOwner();
        using var overlay = new ThumbnailOverlay(owner, native ? OverlayRendererKind.NativeComposition : OverlayRendererKind.Legacy)
        { ClientSize = new Size(320, 180) };
        overlay.SetOverlayLabel("Initial title");
        overlay.SetStats([new OverlayStat("", "100")]);
        overlay.Show(); TestAvalonia.Pump();
        var graphics = native ? Assert.IsType<NativeCompositionOverlayRenderer>(overlay.Renderer) : null;
        var software = native ? null : Assert.IsType<CompatibilityOverlayRenderer>(overlay.Renderer);
        var hwnd = overlay.Handle;
        overlay.Hide();
        Assert.False(Native.IsWindowVisible(hwnd));
        long uploads = graphics?.SurfaceUploadCount ?? 0, commits = graphics?.CommitCount ?? 0;
        long presents = software?.PresentCount ?? 0, allocations = software?.BufferAllocationCount ?? 0;
        for (int i = 0; i < 100; i++)
        {
            overlay.SetOverlayLabel("Hidden title " + i);
            overlay.SetStats([new OverlayStat("", i.ToString())]);
            overlay.Opacity = .6;
            overlay.ClientSize = new Size(320 + i, 180 + i);
            overlay.Refresh();
        }
        TestAvalonia.Pump();
        if (graphics != null)
        {
            Assert.Equal(uploads, graphics.SurfaceUploadCount);
            Assert.Equal(commits, graphics.CommitCount);
        }
        else
        {
            Assert.Equal(presents, software.PresentCount);
            Assert.Equal(allocations, software.BufferAllocationCount);
        }
        overlay.Show(); TestAvalonia.Pump();
        Assert.Equal(hwnd, overlay.Handle);
        Assert.Equal(new Size(419, 279), overlay.ClientSize);
        Assert.Equal(.6, overlay.Opacity);
        Assert.Equal("Hidden title 99", overlay.Scene.Title);
        Assert.Equal("99", Assert.Single(overlay.Scene.Stats).Value);
        if (native)
        {
            Assert.Same(graphics, overlay.Renderer);
            var applied = (OverlayScene)typeof(NativeCompositionOverlayRenderer)
                .GetField("_scene", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(graphics)!;
            Assert.Equal(overlay.Scene, applied);
            Assert.True(graphics.SurfaceUploadCount > uploads);
        }
        else
        {
            Assert.Same(software, overlay.Renderer);
            Assert.Equal(presents + 1, software.PresentCount);
            Assert.Equal(allocations + 1, software.BufferAllocationCount);
            Assert.Equal(overlay.ClientSize, software.Buffer.Size);
        }
        Native.ShowWindow(overlay.Handle, 7); TestAvalonia.Pump(); // SW_SHOWMINNOACTIVE
        Assert.True(Native.IsIconic(overlay.Handle));
        Native.ShowWindow(overlay.Handle, 4); TestAvalonia.Pump(); // SW_SHOWNOACTIVATE
        Assert.False(Native.IsIconic(overlay.Handle));
        CheckPopup(owner, overlay, !native);
        Assert.Equal(client.Handle, Native.GetActiveWindow());
        Assert.Equal(foreground, Native.GetForegroundWindow());
    }

    private static void CheckDeviceMaintenance(Form client, nint foreground)
    {
        using var owner = new OverlayOwner();
        using var first = new ThumbnailOverlay(owner, OverlayRendererKind.NativeComposition) { ClientSize = new Size(320, 180) };
        using var second = new ThumbnailOverlay(owner, OverlayRendererKind.NativeComposition) { ClientSize = new Size(320, 180) };
        first.SetOverlayLabel("First independent title"); second.SetOverlayLabel("Second independent title");
        first.Show(); second.Show();
        var firstRenderer = Renderer(first);
        var secondRenderer = Renderer(second);
        var shared = Device(firstRenderer);
        Assert.Same(shared, Device(secondRenderer));
        int probeCalls = 0, simulatedReason = 0;
        shared.GetType().GetField("_healthProbe", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(shared, (Func<int>)(() => { probeCalls++; return simulatedReason; }));
        ResetInterval();
        first.MaintainGraphics(); second.MaintainGraphics();
        Assert.Equal(1, probeCalls);
        Assert.Equal(OverlayRendererKind.NativeComposition, first.RendererKind);
        Assert.Equal(OverlayRendererKind.NativeComposition, second.RendererKind);

        // Inject a return value, never a driver reset or native device operation.
        simulatedReason = unchecked((int)0x887A0005); // DXGI_ERROR_DEVICE_REMOVED
        ResetInterval();
        first.MaintainGraphics();
        Assert.Equal(2, probeCalls);
        Assert.Equal(OverlayRendererKind.Legacy, first.RendererKind);
        Assert.Equal(OverlayRendererKind.NativeComposition, second.RendererKind);

        using var replacement = new ThumbnailOverlay(owner, OverlayRendererKind.NativeComposition) { ClientSize = new Size(320, 180) };
        replacement.Show();
        var freshDevice = Device(Renderer(replacement));
        Assert.NotSame(shared, freshDevice);
        Renderer(replacement).CheckDeviceHealth(); // Exercise the actual healthy native status ABI.
        second.MaintainGraphics();
        Assert.Equal(2, probeCalls); // Cached removal reaches every old owner immediately.
        Assert.Equal(OverlayRendererKind.Legacy, second.RendererKind);

        using var subsequent = new ThumbnailOverlay(owner, OverlayRendererKind.NativeComposition) { ClientSize = new Size(320, 180) };
        subsequent.Show();
        Assert.Same(freshDevice, Device(Renderer(subsequent))); // Old disposal cannot clear the replacement cache.
        Assert.Equal(client.Handle, Native.GetActiveWindow());
        Assert.Equal(foreground, Native.GetForegroundWindow());

        void ResetInterval() => shared.GetType().GetField("_lastHealthCheck", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(shared, -1L);
        static NativeCompositionOverlayRenderer Renderer(ThumbnailOverlay overlay) =>
            Assert.IsType<NativeCompositionOverlayRenderer>(overlay.Renderer);
    }

    private static object Device(NativeCompositionOverlayRenderer renderer) => typeof(NativeCompositionOverlayRenderer)
        .GetField("_device", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(renderer)!;

    private static void CheckActiveRecovery(Form client, nint foreground, string preferencesPath)
    {
        int registrations = 0, releases = 0;
        Rectangle destination = default;
        var windows = Stub.Create<IWindowManager>((method, _) =>
        {
            if (method.Name != "GetLiveThumbnail") return Stub.Default(method.ReturnType);
            registrations++;
            return Stub.Create<IDwmThumbnail>((operation, args) =>
            {
                if (operation.Name == "Move")
                    destination = Rectangle.FromLTRB((int)args[0], (int)args[1], (int)args[2], (int)args[3]);
                if (operation.Name == "Unregister") releases++;
                return operation.Name == "Update" ? true : Stub.Default(operation.ReturnType);
            });
        });
        using var logger = new LoggerConfiguration().CreateLogger();
        var config = new ThumbnailConfiguration { ActiveClientHighlightColor = Color.Lime };
        var preferences = new ApplicationPreferences(preferencesPath, logger);
        var controller = Stub.Create<IApplicationController>((_, _) => new LiveThumbnailView(windows, config,
            Stub.Create<IThumbnailManager>(), Stub.Create<IMediator>(), Stub.Create<IGlobalPointerInput>(), logger));
        using var factory = new ThumbnailViewFactory(controller, config, preferences);
        using var view = Assert.IsType<LiveThumbnailView>(factory.Create(client.Handle, "EVE - Recovery", new Size(320, 180)));
        view.ThumbnailLocation = new(60, 70);
        view.SetHighlight(true, 5);
        view.SetDamageFlash(null, 0xFFFF0000);
        view.Show();
        var image = view.Handle;
        for (int cycle = 0; cycle < 3; cycle++)
        {
            var overlay = view.OverlayHost;
            var popup = overlay.Handle;
            Assert.Equal(image, Native.GetWindow(popup, 4));
            Assert.Equal(new Rectangle(0, 0, 320, 180), destination);
            var native = Assert.IsType<NativeCompositionOverlayRenderer>(overlay.Renderer);
            Assert.Equal(new PreviewRect(5, 5, 310, 170), native.ActiveBorder.InnerBounds);
            var device = Device(native);
            device.GetType().GetField("_healthProbe", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(device, (Func<int>)(() => unchecked((int)0x887A0005)));
            device.GetType().GetField("_lastHealthCheck", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(device, -1L);
            overlay.MaintainGraphics();
            // No view refresh, dispatcher work or maintenance tick may repair the result.
            Assert.Equal(image, view.Handle);
            Assert.Equal(popup, view.OverlayHost.Handle);
            Assert.Equal(1, registrations);
            Assert.Equal(0, releases);
            Assert.Equal(Color.Lime.ToArgb(), view.BackColor.ToArgb());
            Assert.Equal(new Rectangle(9, 5, 302, 170), destination);
            Assert.Equal(new PreviewRect(9, 5, 302, 170), overlay.Scene.AlertBounds);
            var software = Assert.IsType<CompatibilityOverlayRenderer>(overlay.Renderer);
            Assert.Equal(1, software.PresentCount);
            Assert.Equal(Color.Red.ToArgb(), software.Buffer.GetPixel(9, 5).ToArgb());
            Assert.Equal(0, software.Buffer.GetPixel(8, 5).A);
            Assert.Equal(0, software.Buffer.GetPixel(9, 4).A);
            // An unrelated preference notification must not recreate the failed target.
            preferences.SetTheme(cycle % 2 == 0 ? "Legacy" : "Dark");
            Assert.Equal("NativeComposition", preferences.PreviewOverlayRenderer);
            Assert.Same(software, view.OverlayHost.Renderer);
            Assert.Equal(popup, view.OverlayHost.Handle);
            preferences.SetPreviewOverlayRenderer("Legacy");
            Assert.Equal(OverlayRendererKind.Legacy, view.OverlayRenderer);
            preferences.SetPreviewOverlayRenderer("NativeComposition");
            Assert.IsType<NativeCompositionOverlayRenderer>(view.OverlayHost.Renderer);
            Assert.False(IsWindow(popup));
            Assert.Null(software.Buffer);
            Assert.Equal(client.Handle, Native.GetActiveWindow());
            Assert.Equal(foreground, Native.GetForegroundWindow());
        }
        view.Dispose();
        Assert.Equal(1, registrations);
        Assert.Equal(1, releases);
    }

    private static void CheckActiveHighlight(Form client, nint foreground)
    {
        var assembly = typeof(ThumbnailView).Assembly;
        var config = (IThumbnailConfiguration)Activator.CreateInstance(
            assembly.GetType("EveOPreview.Configuration.Implementation.ThumbnailConfiguration")!);
        config.EnableActiveClientHighlight = true;
        config.ActiveClientHighlightThickness = 5;
        config.ActiveClientHighlightColor = Color.DeepSkyBlue;
        config.PerClientActiveClientHighlightColor["EVE - Second highlight"] = Color.OrangeRed;
        config.ShowThumbnailsAlwaysOnTop = true;
        config.EnableThumbnailSnap = false;
        config.MinimizeInactiveClients = false;
        using var logger = new LoggerConfiguration().CreateLogger();
        var keyboard = Stub.Create<IGlobalPointerInput>();
        var mediator = Stub.Create<IMediator>();
        int registrations = 0, unregistrations = 0, activationRequests = 0, imageUpdates = 0;
        var imageBounds = new Dictionary<nint, Rectangle>();
        Action<nint> inspectBeforeSourceFocus = null;
        nint observedForeground = 0;
        var windows = Stub.Create<IWindowManager>((method, args) =>
        {
            if (method.Name == "GetForegroundWindowHandle") return observedForeground;
            if (method.Name == "GetLiveThumbnail")
            {
                nint source = (nint)args[1];
                registrations++;
                return Stub.Create<IDwmThumbnail>((operation, values) =>
                {
                    if (operation.Name == "Move")
                        imageBounds[source] = Rectangle.FromLTRB((int)values[0], (int)values[1], (int)values[2], (int)values[3]);
                    if (operation.Name == "Unregister") unregistrations++;
                    if (operation.Name == "Update") imageUpdates++;
                    return operation.Name == "Update" ? true : Stub.Default(operation.ReturnType);
                });
            }
            if (method.Name == "ActivateWindow")
            {
                activationRequests++;
                inspectBeforeSourceFocus?.Invoke((nint)args[0]);
            }
            return Stub.Default(method.ReturnType);
        });
        var manager = (IThumbnailManager)Activator.CreateInstance(assembly.GetType("EveOPreview.Services.ThumbnailManager")!,
            mediator, config, Stub.Create<IProcessMonitor>(), windows, Stub.Create<IThumbnailViewFactory>(), Stub.Create<IHotkeyService>(),
            Stub.Create<IHookService>(), Stub.Create<IGlobalEvents>(), logger);
        using var first = CreateView(101, "EVE - First highlight");
        using var second = CreateView(102, "EVE - Second highlight");
        var known = (Dictionary<nint, IThumbnailView>)manager.GetType()
            .GetField("_thumbnailViews", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(manager)!;
        known.Add(first.Id, first); known.Add(second.Id, second);
        try
        {
            first.Show(); second.Show();
            first.SetTopMost(true); second.SetTopMost(true);
            Native.SetActiveWindow(client.Handle);
            Assert.Equal(2, registrations);
            Select(first);
            var firstOverlay = first.OverlayHost;
            var firstGraphics = Graphics(firstOverlay);
            var secondGraphics = Graphics(second.OverlayHost);
            first.ShowAlert(new PreviewAlert(DurationSeconds: 0.15, Intensity: 1, ShakePixels: 24));
            firstGraphics.WaitForPendingCommit();
            long effectCommits = firstGraphics.CommitCount;
            long effectUploads = firstGraphics.SurfaceUploadCount;
            Assert.Equal(2, firstGraphics.AlertSurfacePixels);
            Assert.Equal(0, secondGraphics.AlertSurfacePixels);

            Select(second); // Border must change while the first preview's alert is still active.
            Assert.Equal(effectCommits + 1, firstGraphics.CommitCount); // Only the fixed clip changes; the animation continues.
            Assert.Equal(effectUploads, firstGraphics.SurfaceUploadCount);
            Thread.Sleep(200); TestAvalonia.Pump(); // Let the finite native effect expire without an application frame loop.
            CheckSelection(second);
            Assert.Equal(effectCommits + 1, firstGraphics.CommitCount);
            long stableUploads = firstGraphics.SurfaceUploadCount + secondGraphics.SurfaceUploadCount;
            for (int i = 0; i < 200; i++) Select(i % 2 == 0 ? first : second);
            Assert.Equal(stableUploads, firstGraphics.SurfaceUploadCount + secondGraphics.SurfaceUploadCount);
            Assert.Equal("First highlight", firstOverlay.Scene.Title);

            config.ActiveClientHighlightThickness = 2;
            config.ActiveClientHighlightColor = Color.Gold;
            Select(first);
            config.ActiveClientHighlightThickness = 1;
            Select(second);
            second.ShowAlert(new PreviewAlert(DurationSeconds: 0.05, Intensity: 1, ShakePixels: 24));
            var fixedClip = secondGraphics.AlertClipBounds;
            secondGraphics.WaitForPendingCommit();
            Thread.Sleep(75); TestAvalonia.Pump();
            Assert.Equal(fixedClip, secondGraphics.AlertClipBounds);
            CheckSelection(second);
            Assert.Equal(204, activationRequests);
            // A click on the already-selected preview must not clear its own border
            // after the manager has finished activation.
            second.ThumbnailActivated = _ => Select(second);
            typeof(ThumbnailView).GetMethod("MouseDownEventHandler", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(second, [new GlobalPointerEventArgs(PointerButtons.Left, PointerButtons.None, new Point(40, 40), ShortcutKeys.None), ShortcutKeys.None]);
            CheckSelection(second);
            Assert.Equal(2, registrations);
            Assert.Equal(0, unregistrations);
            int requestsBeforeNotification = activationRequests, updatesBeforeNotification = imageUpdates;
            var foregroundChanged = manager.GetType().GetMethod("ForegroundWindowChanged", BindingFlags.Instance | BindingFlags.NonPublic)!;
            // The fake HWNDs have reported no foreground throughout the rapid
            // requests. Confirm the last handoff before simulating Alt+Tab.
            observedForeground = second.Id;
            foregroundChanged.Invoke(manager, [second.Id]);
            TestAvalonia.Pump();
            CheckSelection(second);
            observedForeground = first.Id;
            foregroundChanged.Invoke(manager, [first.Id]);
            TestAvalonia.Pump();
            CheckSelection(first); // External focus is reflected without discovery/refresh or reactivation.
            foregroundChanged.Invoke(manager, [second.Id]); // Queued stale notification cannot roll selection back.
            foregroundChanged.Invoke(manager, [(nint)999]); // Unrelated application retains last selected client.
            TestAvalonia.Pump();
            CheckSelection(first);
            Assert.Equal(requestsBeforeNotification, activationRequests);
            Assert.Equal(updatesBeforeNotification, imageUpdates);
            manager.Stop();
            observedForeground = second.Id;
            foregroundChanged.Invoke(manager, [second.Id]);
            CheckSelection(first);
            Assert.Equal(client.Handle, Native.GetActiveWindow());
            Assert.Equal(foreground, Native.GetForegroundWindow());
        }
        finally { manager.Stop(); ((IDisposable)manager).Dispose(); }

        ThumbnailView CreateView(long id, string title)
        {
            var view = (ThumbnailView)Activator.CreateInstance(assembly.GetType("EveOPreview.View.LiveThumbnailView")!,
                windows, config, manager, mediator, keyboard, logger);
            view.Id = (nint)id; view.Title = title; view.ThumbnailSize = new Size(320, 180);
            view.IsOverlayEnabled = true;
            view.SetOverlayRenderer(OverlayRendererKind.NativeComposition);
            return view;
        }
        void Select(ThumbnailView view)
        {
            var a = Graphics(first.OverlayHost); var b = Graphics(second.OverlayHost);
            long commits = a.CommitCount + b.CommitCount;
            int updates = imageUpdates, requests = activationRequests;
            inspectBeforeSourceFocus = selected =>
            {
                Assert.Equal(view.Id, selected);
                Assert.Equal(view.Id, manager.GetActiveClient().Id);
                Assert.Equal(commits, a.CommitCount + b.CommitCount); // No graphics work before focus.
                Assert.Equal(updates, imageUpdates);
            };
            manager.GetType().GetMethod("SetActive")!
                .Invoke(manager, [new KeyValuePair<nint, IThumbnailView>(view.Id, view)]);
            Assert.Equal(requests + 1, activationRequests);
            Assert.Equal(updates, imageUpdates); // No resize/capture on the complete switching path.
            CheckSelection(view); // No message pump, timer tick, or WM_PAINT needed to submit the frame.
        }
        void CheckSelection(ThumbnailView selected)
        {
            Assert.Equal(selected.Id, manager.GetActiveClient().Id);
            foreach (var view in new[] { first, second })
            {
                var bounds = imageBounds[view.Id];
                Assert.Equal(new Rectangle(Point.Empty, view.ClientSize), bounds);
                var graphics = Graphics(view.OverlayHost);
                if (view == selected)
                {
                    Assert.NotNull(graphics.ActiveBorder);
                    var inner = graphics.ActiveBorder.InnerBounds;
                    Assert.Equal(config.ActiveClientHighlightThickness, inner.Y);
                    Assert.Equal(view.ClientSize.Height - 2 * config.ActiveClientHighlightThickness, inner.Height);
                    Assert.Equal(config.ActiveClientHighlightThickness, inner.X);
                    Assert.Equal(view.ClientSize.Width - 2 * config.ActiveClientHighlightThickness, inner.Width);
                    Assert.Equal(unchecked((uint)(view == second ? Color.OrangeRed : config.ActiveClientHighlightColor).ToArgb()), graphics.ActiveBorder.Color);
                }
                else Assert.Null(graphics.ActiveBorder);
                var overlay = view.OverlayHost;
                var expectedClip = graphics.ActiveBorder?.InnerBounds ?? new PreviewRect(0, 0, view.ClientSize.Width, view.ClientSize.Height);
                Assert.Equal(expectedClip, graphics.AlertClipBounds);
                Assert.Equal(OverlayRendererKind.NativeComposition, overlay.RendererKind);
                Assert.True(overlay.GraphicsCapabilities.HasFlag(OverlayCapabilities.CompositorAnimations));
                Assert.True(IsAbove(overlay.Handle, view.Handle), "Title and alert overlay must remain above its DWM destination.");
            }
            Assert.Equal(2, registrations);
            Assert.Equal(0, unregistrations);
            Assert.Equal(client.Handle, Native.GetActiveWindow());
            Assert.Equal(foreground, Native.GetForegroundWindow());
        }
        static NativeCompositionOverlayRenderer Graphics(ThumbnailOverlay overlay) =>
            Assert.IsType<NativeCompositionOverlayRenderer>(overlay.Renderer);
        static bool IsAbove(nint upper, nint lower)
        {
            for (nint hwnd = Native.GetWindow(lower, 3); hwnd != 0; hwnd = Native.GetWindow(hwnd, 3))
                if (hwnd == upper) return true;
            return false;
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessage(nint hwnd, uint message, nint wparam, nint lparam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, nint processId);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern uint GetGuiResources(nint process, uint flags);

    private sealed class CompositionHost : Form
    {
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get { var value = base.CreateParams; value.ExStyle |= 0x08200080; return value; }
        }
        protected override void OnPaintBackground(PaintEventArgs e) { }
    }

    private sealed class OccupiedCompositionOverlay(OverlayOwner owner)
        : ThumbnailOverlay(owner, OverlayRendererKind.NativeComposition)
    {
        protected override IOverlayRenderer CreateNativeRenderer(IntPtr handle)
        {
            using var occupied = new NativeCompositionOverlayRenderer(handle);
            return base.CreateNativeRenderer(handle);
        }
    }

    private sealed class UpdateFailureOverlay(OverlayOwner owner, bool win32Failure = false)
        : ThumbnailOverlay(owner, OverlayRendererKind.NativeComposition)
    {
        public bool FailUpdate { get; set; }
        public bool FailFirstSoftwareSetup { get; init; }
        public int NativeAttempts { get; private set; }
        public int SoftwareAttempts { get; private set; }
        public int NativeDisposals { get; private set; }
        public bool DisposedWhileWindowExisted { get; private set; }

        internal override IOverlayRenderer CreateCompatibilityRenderer()
        {
            SoftwareAttempts++;
            if (FailFirstSoftwareSetup && SoftwareAttempts == 1)
                throw new System.ComponentModel.Win32Exception(8, "Simulated transient layered setup failure");
            return base.CreateCompatibilityRenderer();
        }

        protected override IOverlayRenderer CreateNativeRenderer(IntPtr handle)
        {
            NativeAttempts++;
            var renderer = base.CreateNativeRenderer(handle);
            return Stub.Create<IOverlayRenderer>((method, args) =>
            {
                if (FailUpdate && method.Name == nameof(IOverlayRenderer.SetScene))
                {
                    if (win32Failure)
                        throw new System.ComponentModel.Win32Exception(8, "Simulated Win32 update failure");
                    throw new COMException("Simulated update failure", unchecked((int)0x887A0005));
                }
                if (method.Name == nameof(IDisposable.Dispose))
                {
                    NativeDisposals++;
                    DisposedWhileWindowExisted = IsWindow(handle);
                }
                return method.Invoke(renderer, args);
            });
        }
    }
}
