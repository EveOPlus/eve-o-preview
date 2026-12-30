using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using EveOPreview.Configuration.Implementation;
using EveOPreview.Services.Implementation;
using EveOPreview.Services.Interface;
using EveOPreview.Services.Interop;
using Serilog;
using static EveOPreview.Services.Interop.User32NativeMethods;

namespace EveOPreview.RenderingSmoke;

internal static partial class Program
{
    private sealed partial class SoakCycling
    {
        // Three simulated clients and an untracked application, each with a
        // separate input queue. Only the test owns these windows.
        private sealed class DelayedSource : Form
        {
            private const int DrainedMessage = 0x8000 + 27;
            private readonly ManualResetEvent _resume = new(false);
            private readonly ManualResetEvent _stop = new(false);
            private Thread _owner = null!;
            protected override bool ShowWithoutActivation => true;
            public nint Hwnd { get; private set; }
            public uint OwnerThread { get; private set; }
            public volatile bool Blocked, Drained;
            private bool _minimized;
            private int _restorations;
            public int Restorations => Volatile.Read(ref _restorations);

            public static DelayedSource Start(char name)
            {
                var ready = new TaskCompletionSource<DelayedSource>(TaskCreationOptions.RunContinuationsAsynchronously);
                var owner = new Thread(() =>
                {
                    try
                    {
                        using var source = new DelayedSource { Text = name == 'X' ? "External fixture" : $"EVE - Fixture {name}",
                            Bounds = new(120, 120, 480, 320), StartPosition = FormStartPosition.Manual, ShowInTaskbar = false };
                        source.Show();
                        source.Hwnd = source.Handle;
                        source.OwnerThread = Native.GetWindowThreadProcessId(source.Handle, out _);
                        source._owner = Thread.CurrentThread;
                        ready.SetResult(source);
                        Application.Run(source);
                    }
                    catch (Exception ex) { ready.TrySetException(ex); }
                }) { IsBackground = true };
                owner.SetApartmentState(ApartmentState.STA);
                owner.Start();
                return ready.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            }

            protected override void WndProc(ref Message m)
            {
                // Posted markers can arrive ahead of ShowWindowAsync. Also
                // require the complete WM_SIZE pair on the actual owner queue.
                if (m.Msg == 5 && m.WParam == 1) _minimized = true;
                if (m.Msg == 5 && _minimized && (m.WParam == 0 || m.WParam == 2))
                {
                    _minimized = false;
                    Interlocked.Increment(ref _restorations);
                }
                if (m.Msg == DrainedMessage) Drained = true;
                base.WndProc(ref m);
            }

            public void Block(uint delay)
            {
                Drained = Blocked = false;
                _resume.Reset();
                BeginInvoke(() =>
                {
                    // A managed STA wait could pump sent messages during the hold.
                    Blocked = true;
                    KernelNativeMethods.WaitForSingleObject(_resume.SafeWaitHandle.DangerousGetHandle(), 3000);
                    KernelNativeMethods.WaitForSingleObject(_stop.SafeWaitHandle.DangerousGetHandle(), delay);
                    Blocked = false;
                });
            }

            public void Release()
            {
                if (!User32NativeMethods.PostMessage(Hwnd, DrainedMessage, 0, 0))
                    throw new InvalidOperationException("Could not post the synthetic queue marker.");
                _resume.Set();
            }

            public void Stop()
            {
                _stop.Set();
                _resume.Set();
                if (!IsDisposed) BeginInvoke(Close);
                if (!_owner.Join(5000)) throw new TimeoutException("Source thread did not exit.");
                _resume.Dispose();
                _stop.Dispose();
            }
        }

        internal static int ValidateDelayedFocus(string output, string[] args)
        {
            bool[] placements = [false, true];
            int[] delays = [10, 25, 50, 100, 250, 500];
            (string State, string[] Sequences)[] groups =
            [
                ("background", ["ABC", "ABA", "AB"]),
                ("minimized", ["ABC", "ABA", "AB"]),
                ("queued", ["ABC", "ABA", "AB", "ABCB", "ABX"])
            ];
            int total = placements.Length * delays.Length * groups.Sum(group => group.Sequences.Length);
            int Bound(string name, int fallback)
            {
                int index = Array.IndexOf(args, name);
                if (index < 0) return fallback;
                if (index != Array.LastIndexOf(args, name) || index + 1 >= args.Length ||
                    !int.TryParse(args[index + 1], out int value) || value < 1 || value > total)
                    throw new ArgumentException($"Supply one {name} trial number in the range 1-{total}.");
                return value;
            }
            int first = Bound("--delay-from", 1);
            int through = Bound("--delay-through", total);
            if (through < first) throw new ArgumentException("--delay-through must be at least --delay-from.");
            int requested = through - first + 1;
            Console.WriteLine($"Delayed focus {(requested == total ? "full" : "partial")} run, trials {first}-{through} of {total}.");
            using var logger = new LoggerConfiguration().CreateLogger();
            using var sampler = new SamplingWaiter();
            StartHostSidecar();
            static uint LastActivity()
            {
                var input = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
                if (!GetLastInputInfo(ref input)) throw new InvalidOperationException("Cannot monitor desktop activity.");
                return input.Tick;
            }
            uint start = LastActivity();
            nint original = Native.GetForegroundWindow();
            uint originalThread = Native.GetWindowThreadProcessId(original, out uint originalPid);
            if (originalThread == 0 || unchecked((uint)Environment.TickCount - start) < 1500)
                throw new OperationCanceledException("Requires an idle interactive desktop.");
            Directory.CreateDirectory(output);
            using var report = new StreamWriter(new FileStream(Path.Combine(output, "delayed-focus.jsonl"),
                FileMode.CreateNew, FileAccess.Write, FileShare.Read)) { AutoFlush = true };
            var sources = new List<DelayedSource>();
            bool started = false;
            void Guard()
            {
                nint foreground = Native.GetForegroundWindow();
                if (LastActivity() != start) throw new OperationCanceledException("Desktop input interrupted the proof.");
                if (foreground != 0 && (started || foreground != original) && !sources.Any(x => x.Hwnd == foreground))
                    throw new OperationCanceledException("External foreground change interrupted the proof.");
                foreach (var source in sources)
                    if (Native.GetWindowThreadProcessId(source.Hwnd, out uint pid) != source.OwnerThread ||
                        pid != Environment.ProcessId) throw new InvalidOperationException("Fixture identity changed.");
            }
            void Until(Func<bool> done, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(done))] string? condition = null)
            {
                var deadline = Stopwatch.StartNew();
                while (!done())
                {
                    if (deadline.Elapsed.TotalSeconds > 3) throw new TimeoutException($"Fixture timed out on {condition}.");
                    Guard();
                    PumpEvents();
                    sampler.Wait();
                }
            }
            static (bool Active, bool Keyboard) Gui(DelayedSource source)
            {
                var info = new GuiThread { Size = Marshal.SizeOf<GuiThread>() };
                return GetGUIThreadInfo(source.OwnerThread, ref info)
                    ? (info.Active == source.Hwnd, info.Focus == source.Hwnd) : default;
            }
            static bool Focused(DelayedSource source) => Native.GetForegroundWindow() == source.Hwnd &&
                !Native.IsIconic(source.Hwnd) && Gui(source) == (true, true);
            int failures = 0, cases = 0, trial = 0;
            try
            {
                foreach (char name in "ABCX") sources.Add(DelayedSource.Start(name));
                var (a, b, c, external) = (sources[0], sources[1], sources[2], sources[3]);
                var monitor = new FrozenClients(sources.Take(3).Select((s, i) =>
                    new Client(s.Hwnd, Environment.ProcessId, $"EVE - Fixture {(char)('A' + i)}", false)).ToList());
                var config = new ThumbnailConfiguration();
                using var windows = new WindowManager(NoOp.Create<IHookService>(), logger, monitor, config);
                foreach (bool maximized in placements)
                foreach (var (state, sequences) in groups)
                {
                    config.MinimizeInactiveClients = state != "background";
                    foreach (int delay in delays)
                    foreach (string sequence in sequences)
                    {
                        trial++;
                        if (trial < first || trial > through) continue;
                        if (maximized && !windows.IsWindowMaximized(b.Hwnd))
                        {
                            Guard();
                            windows.MaximizeWindow(b.Hwnd);
                            Until(() => windows.IsWindowMaximized(b.Hwnd));
                        }
                        var target = sequence[^1] switch { 'A' => a, 'B' => b, 'C' => c, _ => external };
                        Guard();
                        windows.ActivateWindow(a.Hwnd);
                        Until(() => Focused(a));
                        started = true;
                        if (state == "queued")
                        {
                            // Inactive minimization follows a real handoff from B to A.
                            windows.ActivateWindow(b.Hwnd);
                            Until(() => Focused(b));
                            windows.ActivateWindow(a.Hwnd);
                            Until(() => Focused(a));
                        }
                        if (Native.IsIconic(b.Hwnd) || windows.IsWindowMaximized(b.Hwnd) != maximized || !HostDebugged())
                            throw new InvalidOperationException("Fixture lost placement or sidecar.");
                        int before = b.Restorations;
                        if (state == "minimized")
                        {
                            windows.MinimizeWindow(b.Hwnd, false);
                            Until(() => Native.IsIconic(b.Hwnd));
                        }
                        b.Block((uint)delay);
                        Until(() => b.Blocked);
                        Guard();
                        long request = Stopwatch.GetTimestamp();
                        if (state == "queued") windows.MinimizeWindow(b.Hwnd, false);
                        windows.ActivateWindow(b.Hwnd);
                        if (sequence == "ABCB")
                        {
                            windows.ActivateWindow(c.Hwnd);
                            Until(() => Focused(c));
                            Guard();
                        }
                        long latest = sequence == "AB" ? request : Stopwatch.GetTimestamp();
                        if (target == external)
                        {
                            // B is still blocked. Do not implicitly cancel its
                            // pending handoff by calling the manager for X.
                            if (!Native.SetForegroundWindow(external.Hwnd))
                                throw new InvalidOperationException("Could not activate the external fixture.");
                        }
                        else if (sequence != "AB") windows.ActivateWindow(target.Hwnd);
                        long returned = Stopwatch.GetTimestamp();
                        if (!b.Blocked) throw new InvalidOperationException("Native activation waited for the owner queue.");
                        b.Release();

                        long? foreground = null, active = null, keyboard = null, lostBeforeFocus = null;
                        long? focused = null, accepted = null, lost = null;
                        bool reversed = false;
                        Task<long?>? reply = null;
                        Until(() =>
                        {
                            nint current = Native.GetForegroundWindow();
                            var gui = Gui(target);
                            long now = Stopwatch.GetTimestamp();
                            if (current == target.Hwnd) foreground ??= now;
                            else if (foreground != null && focused == null) lostBeforeFocus ??= now;
                            if (gui.Active) active ??= now;
                            if (gui.Keyboard) keyboard ??= now;
                            if (current == target.Hwnd && gui == (true, true) && !Native.IsIconic(target.Hwnd))
                            {
                                focused ??= now;
                                reply ??= Task.Run(() => SendMessageTimeout(target.Hwnd, 0, 0, 0, 1 | 2 | 32, 250, out _) != 0
                                    ? Stopwatch.GetTimestamp() : (long?)null);
                                if (reply.IsCompletedSuccessfully && reply.Result != null) accepted ??= Stopwatch.GetTimestamp();
                            }
                            else if (focused != null) lost ??= now;
                            reversed |= foreground != null && target != b && current == b.Hwnd;
                            double elapsed = Stopwatch.GetElapsedTime(returned).TotalSeconds;
                            return elapsed >= 2 || elapsed >= 1 && b.Drained && !Native.IsIconic(b.Hwnd) &&
                                (state == "background" || b.Restorations > before) && reply?.IsCompleted == true;
                        });
                        int restorations = b.Restorations - before;
                        bool passed = accepted != null && lostBeforeFocus == null && lost == null && !reversed && b.Drained &&
                            Focused(target) && !Native.IsIconic(b.Hwnd) && windows.IsWindowMaximized(b.Hwnd) == maximized &&
                            restorations == (state == "background" ? 0 : 1);
                        cases++;
                        if (!passed) failures++;
                        report.WriteLine(JsonSerializer.Serialize(new { trial, first, through, total, maximized, state, delay, sequence,
                            request, latest, returned, foreground, active, keyboard, lostBeforeFocus, focused,
                            response = reply?.IsCompletedSuccessfully == true ? reply.Result : null,
                            accepted, lost, reversed, restorations, b.Drained, passed, end = Stopwatch.GetTimestamp(),
                            frequency = Stopwatch.Frequency }));
                        if (!b.Drained || state != "background" && restorations == 0)
                            throw new TimeoutException("Undrained fixture changes would contaminate the next case.");
                    }
                }
            }
            finally
            {
                Console.WriteLine($"Completed {cases} of {requested} requested trials ({total} in full matrix), {failures} failed.");
                if (cases < requested) Console.WriteLine($"Resume at trial {first + cases} in a new output directory.");
                if (LastActivity() == start && Native.IsWindowVisible(original) && !Native.IsIconic(original) &&
                    Native.GetWindowThreadProcessId(original, out uint pid) == originalThread && pid == originalPid &&
                    sources.Any(x => x.Hwnd == Native.GetForegroundWindow()))
                    Native.SetForegroundWindow(original);
                foreach (var source in sources) source.Stop();
            }
            return cases == requested && failures == 0 ? 0 : 1;
        }
    }
}
