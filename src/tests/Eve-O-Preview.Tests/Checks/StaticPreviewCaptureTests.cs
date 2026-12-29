using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using EveOPreview.Preview;
using EveOPreview.Services;
using EveOPreview.Tests.Infrastructure;
using EveOPreview.View.Rendering;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed class StaticPreviewCaptureTests(ITestOutputHelper output)
{
    [Fact]
    public Task StalledCaptureLeavesUiAndOtherPreviewsResponsive() =>
        PrivateDesktopRunner.RunAsync("static-preview-capture", output);

    internal static void CheckStalledSource()
    {
        var slow = new IntPtr(101);
        int slowCalls = 0, captureThread = 0;
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var windows = Stub.Create<IWindowManager>((method, args) =>
        {
            if (method.Name != "GetStaticThumbnail") throw new InvalidOperationException(method.Name);
            if ((IntPtr)args[0] == slow && Interlocked.Increment(ref slowCalls) == 1)
            {
                captureThread = Environment.CurrentManagedThreadId;
                started.Set();
                if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("The UI did not release the capture.");
                return new System.Drawing.Bitmap(32, 32);
            }
            return new System.Drawing.Bitmap(16, 16);
        });
        IPreviewSession Create(Canvas canvas, IntPtr handle) =>
            new WindowsStaticPreviewBackend(windows, canvas, _ => handle).CreateSession(default);

        var firstCanvas = new Canvas();
        using var first = Create(firstCanvas, slow);
        var firstImage = Assert.IsType<Image>(Assert.Single(firstCanvas.Children));
        try
        {
            first.Refresh(true);
            Assert.True(started.Wait(TimeSpan.FromSeconds(3)));
            Assert.NotEqual(Environment.CurrentManagedThreadId, captureThread);
            for (int i = 0; i < 20; i++) first.Refresh(true);
            first.Dispose();

            var newCanvas = new Canvas();
            using var replacement = Create(newCanvas, slow);
            var replacementImage = Assert.IsType<Image>(Assert.Single(newCanvas.Children));
            replacement.Refresh(true);
            var healthyCanvas = new Canvas();
            using var healthy = Create(healthyCanvas, new IntPtr(102));
            var healthyImage = Assert.IsType<Image>(Assert.Single(healthyCanvas.Children));
            healthy.Refresh(true);
            TestAvalonia.PumpUntil(() => healthyImage.Source != null);
            Assert.Equal(1, Volatile.Read(ref slowCalls));
            Assert.Null(replacementImage.Source);

            release.Set();
            TestAvalonia.PumpUntil(() =>
            {
                if (replacementImage.Source != null) return true;
                replacement.Refresh(true);
                return false;
            });
            Assert.Equal(2, Volatile.Read(ref slowCalls));
            Assert.Null(firstImage.Source);
            Assert.Equal(16, ((Avalonia.Media.Imaging.Bitmap)replacementImage.Source).PixelSize.Width);
        }
        finally { release.Set(); }
    }
}
