using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using EveOPreview.Mediator.Handlers.Thumbnails;
using EveOPreview.Mediator.Messages;
using EveOPreview.Services;
using EveOPreview.Services.Implementation;
using EveOPreview.Services.Interface;
using EveOPreview.Services.Interop;
using EveOPreview.Tests.Infrastructure;
using Serilog;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed class ClientWindowTransitionTests(ITestOutputHelper output)
{
    private const int InvalidArgument = unchecked((int)0x80070057);
    private const int AccessDenied = unchecked((int)0x80070005);
    private static readonly TestProcessInfo Eve = new(42, "EVE - Pilot");

    [Theory]
    [InlineData(0, 0, 0, "ExeFile", new[] { 1, 0 })]
    [InlineData(InvalidArgument, 0, 0, "ExeFile", new[] { 1, 0 })]
    [InlineData(InvalidArgument, 0, 0, "notepad", new int[0])]
    [InlineData(0, 1, 0, "ExeFile", new int[0])]
    [InlineData(AccessDenied, 0, 0, "ExeFile", new int[0])]
    [InlineData(0, 0, AccessDenied, "ExeFile", new[] { 1 })]
    public void FailedPostReleasesOnlyAnOverrideWeApplied(int read, int original, int write, string process, int[] expected)
    {
        using var logger = new LoggerConfiguration().CreateLogger();
        var api = new ClientApi { Read = read, Original = original, Write = write };
        var controller = new ClientWindowTransitions(logger, api);
        controller.Minimize(42, Eve with { ProcessName = process });
        Assert.Equal(WINDOWPLACEMENT.SW_SHOWMINNOACTIVE, Assert.Single(api.Commands));
        Assert.Equal(expected, api.Writes.ToArray());
        controller.Reset();
        Assert.Equal(expected, api.Writes.ToArray());
    }

    [Theory]
    [InlineData(true, 10, 42)]
    [InlineData(false, 10, 42)]
    [InlineData(true, 10, 43)]
    [InlineData(false, 11, 42)]
    public void InterruptDuringPostReleasesOnceOnlyForOriginalOwner(bool reset, int thread, int process)
    {
        using var logger = new LoggerConfiguration().CreateLogger();
        var api = new ClientApi();
        var controller = new ClientWindowTransitions(logger, api);
        api.Post = _ =>
        {
            api.Identity = ((uint)thread, (uint)process);
            if (reset) controller.Reset();
            else controller.Forget(42);
            return false; // The late failure must not issue another reset.
        };
        controller.Minimize(42, Eve);
        controller.Reset();
        Assert.Equal(thread == 10 && process == 42 ? new[] { 1, 0 } : new[] { 1 }, api.Writes.ToArray());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ReleaseRetriesImmediatelyAndKeepsFailedCleanupForReset(int failures)
    {
        using var logger = new LoggerConfiguration().CreateLogger();
        var api = new ClientApi { ReleaseFailures = failures };
        var controller = new ClientWindowTransitions(logger, api);
        controller.Minimize(42, Eve);
        Assert.Equal(new[] { 1, 0, 0 }, api.Writes.ToArray());
        controller.Reset();
        controller.Reset();
        Assert.Equal(failures == 1 ? new[] { 1, 0, 0 } : new[] { 1, 0, 0, 0 }, api.Writes.ToArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RestoringUntrackedClientRespectsMinimizeSetting(bool enabled)
    {
        using var logger = new LoggerConfiguration().CreateLogger();
        var api = new ClientApi { Minimized = true };
        var controller = new ClientWindowTransitions(logger, api);
        controller.Restore(42, Eve, enabled);
        Assert.Equal(WINDOWPLACEMENT.SW_RESTORE, Assert.Single(api.Commands));
        Assert.Equal(enabled ? new[] { 1, 0 } : Array.Empty<int>(), api.Writes.ToArray());
    }

    [Fact]
    public async Task InterruptedMinimizeCannotReleaseNewerRestoreBeforePresentation()
    {
        using var logger = new LoggerConfiguration().CreateLogger();
        var api = new ClientApi { Maximized = true };
        var controller = new ClientWindowTransitions(logger, api);
        api.Post = command =>
        {
            if (command != WINDOWPLACEMENT.SW_SHOWMINNOACTIVE) return true;
            // Reverse before the first post returns, while the HWND is still zoomed.
            controller.Restore(42, Eve, minimizeInactive: false);
            return false;
        };
        try
        {
            controller.Minimize(42, Eve);
            Assert.Equal(new[] { WINDOWPLACEMENT.SW_SHOWMINNOACTIVE, WINDOWPLACEMENT.SW_SHOWMAXIMIZED }, api.Commands.ToArray());
            await api.Observing.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.True(api.Probed);
            Assert.Equal(new[] { 1 }, api.Writes.ToArray());
        }
        finally { api.Present.TrySetResult(); }
        await api.Released.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        controller.Reset();
        Assert.True(api.Frames >= 2);
        Assert.Equal(new[] { 1, 0 }, api.Writes.ToArray());
    }

    private sealed class ClientApi : IClientWindowApi
    {
        public (uint, uint) Identity = (10, 42);
        public int Read, Original, Write, ReleaseFailures, Frames;
        public bool Minimized, Maximized, Probed;
        public Func<int, bool> Post = _ => false;
        public readonly ConcurrentQueue<int> Commands = new(), Writes = new();
        public readonly TaskCompletionSource Observing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Present = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public (uint Thread, uint Process) Owner(nint hwnd) => Identity;
        public bool Iconic(nint hwnd) => Minimized;
        public bool Zoomed(nint hwnd) => Maximized;
        public bool Show(nint hwnd, int command) { Commands.Enqueue(command); return Post(command); }
        public int GetDisabled(nint hwnd, out int disabled) { disabled = Original; return Read; }
        public int SetDisabled(nint hwnd, int disabled)
        {
            Writes.Enqueue(disabled);
            if (disabled == 1) return Write;
            if (ReleaseFailures-- > 0) return AccessDenied;
            Released.TrySetResult();
            return 0;
        }
        public void WaitForResponse(nint hwnd, uint timeoutMs) => Probed = true;
        public int NextFrame()
        {
            Interlocked.Increment(ref Frames);
            Observing.TrySetResult();
            return Present.Task.Wait(TimeSpan.FromSeconds(5)) ? 0 : AccessDenied;
        }
    }

    [Fact]
    public async Task ExplicitMinimizeCommandsRequestAnimation()
    {
        using var logger = new LoggerConfiguration().CreateLogger();
        IProcessInfo[] sources = [new TestProcessInfo(11, "EVE - A"), new TestProcessInfo(12, "EVE - B")];
        var monitor = Stub.Create<IProcessMonitor>((method, _) =>
            method.Name == "GetAllProcesses" ? sources : Stub.Default(method.ReturnType));
        var requests = new List<(nint Handle, bool Animate)>();
        var windows = Stub.Create<IWindowManager>((method, args) =>
        {
            if (method.Name == "MinimizeWindow") requests.Add(((nint)args[0], (bool)args[1]));
            return Stub.Default(method.ReturnType);
        });
        var cancellation = TestContext.Current.CancellationToken;
        await new MinimizeClientHandler(windows, logger).Handle(new MinimizeClient(12), cancellation);
        Assert.Equal(((nint)12, true), Assert.Single(requests));
        requests.Clear();
        await new MinimizeAllClientsHandler(windows, monitor, logger).Handle(new MinimizeAllClients(), cancellation);
        Assert.Equal(new[] { ((nint)11, true), ((nint)12, true) }, requests);
    }

    [Theory]
    [InlineData("windowed")]
    [InlineData("maximized")]
    public Task ReselectBeforeClientProcessesMinimize(string mode) =>
        PrivateDesktopRunner.RunAsync("client-reversal-" + mode, output);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    internal static void CheckReversal(bool maximized)
    {
        using var logger = new LoggerConfiguration().CreateLogger();
        using var windows = new WindowManager(Stub.Create<IHookService>(), logger);
        using var ready = new ManualResetEventSlim();
        using var resume = new ManualResetEvent(false);
        using var minimized = new ManualResetEventSlim();
        using var drained = new ManualResetEventSlim();
        nint hwnd = 0;
        Form client = null;
        Exception failure = null;
        var owner = new Thread(() =>
        {
            try
            {
                using var form = new Form { StartPosition = FormStartPosition.Manual, Bounds = new(60, 70, 480, 320) };
                form.Show();
                if (maximized) form.WindowState = FormWindowState.Maximized;
                Application.DoEvents();
                client = form;
                hwnd = form.Handle;
                form.Resize += (_, _) => { if (Native.IsIconic(hwnd)) minimized.Set(); };
                ready.Set();
                // Hold the real owner queue, not the call to MinimizeWindow. Both
                // production requests must return before it can process either.
                // A managed STA wait may pump sent window messages.
                if (Native.WaitForSingleObject(resume.SafeWaitHandle.DangerousGetHandle(), 5000) != 0)
                    throw new TimeoutException("Client requests blocked.");
                Application.Run(form);
            }
            catch (Exception ex) { failure = ex; ready.Set(); }
        }) { IsBackground = true };
        owner.SetApartmentState(ApartmentState.STA);
        owner.Start();
        try
        {
            TestAvalonia.PumpUntil(() => ready.IsSet);
            Assert.Null(failure);
            Assert.NotEqual(0, hwnd);
            Assert.Equal(maximized, windows.IsWindowMaximized(hwnd));
            var bounds = windows.GetWindowPosition(hwnd);
            var normal = NormalBounds(hwnd);
            uint dpi = GetDpiForWindow(hwnd);
            Assert.NotEqual(0u, dpi);
            foreach (bool reverseImmediately in new[] { true, false })
            {
                Console.WriteLine($"Source 0x{hwnd:X}, maximized={maximized}, immediate reversal={reverseImmediately}");
                minimized.Reset();
                drained.Reset();
                windows.MinimizeWindow(hwnd, false);
                if (reverseImmediately) Assert.False(Native.IsIconic(hwnd));
                else
                {
                    TestAvalonia.PumpUntil(() => minimized.IsSet && Native.IsIconic(hwnd));
                    Assert.True(Native.IsWindowVisible(hwnd)); // Discovery must retain the minimized source.
                }
                windows.ActivateWindow(hwnd);
                resume.Set();

                // The target can minimize and restore between two host samples.
                // Require owner-side evidence of minimization, then recheck after
                // the owner has dispatched another message on the same HWND.
                TestAvalonia.PumpUntil(() => minimized.IsSet);
                Console.WriteLine("Owner observed real minimization. Waiting for restoration.");
                TestAvalonia.PumpUntil(() => !Native.IsIconic(hwnd));
                client.BeginInvoke(new Action(drained.Set));
                TestAvalonia.PumpUntil(() => drained.IsSet);
                Assert.True(Native.IsWindowVisible(hwnd));
                Assert.False(Native.IsIconic(hwnd));
                Assert.Equal(maximized, windows.IsWindowMaximized(hwnd));
                Assert.Equal(bounds, windows.GetWindowPosition(hwnd));
                Assert.Equal(normal, NormalBounds(hwnd));
                Assert.Equal(dpi, GetDpiForWindow(hwnd));
            }
        }
        finally
        {
            resume.Set();
            if (hwnd != 0) User32NativeMethods.PostMessage(hwnd, 0x0010 /* WM_CLOSE */, 0, 0);
            Assert.True(owner.Join(TimeSpan.FromSeconds(5)), "Client thread did not exit.");
        }
        Assert.Null(failure);
    }

    private static RECT NormalBounds(nint hwnd)
    {
        var placement = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        Assert.True(User32NativeMethods.GetWindowPlacement(hwnd, ref placement));
        return placement.rcNormalPosition;
    }
}
