using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Avalonia.Threading;
using EveOPreview.Services;
using EveOPreview.Services.Implementation;
using EveOPreview.Services.Interop;
using EveOPreview.View;
using Serilog;
using static EveOPreview.Services.Interop.User32NativeMethods;

namespace EveOPreview.RenderingSmoke;

internal static partial class Program
{
    // Exercise the EVE branches of WindowManager, without discovery, injection,
    // CPU-set changes, or a real pipe. Wake records mark the host request only.
    private sealed record FrozenClient(nint MainWindowHandle, int ProcessId, string Title) : IProcessInfo
    {
        public nint ProcessHandle => 0;
        public string ProcessName => "ExeFile";
    }

    private sealed class FrozenClients(List<Client> sources) : IProcessMonitor
    {
        public IProcessInfo LookupCachedProcessByWindowHandle(nint hwnd) =>
            sources.FirstOrDefault(s => s.Handle == hwnd) is { } c ? new FrozenClient(hwnd, c.ProcessId, c.Title) : null!;
        public IProcessInfo GetMainProcess() => throw new NotSupportedException();
        public ICollection<IProcessInfo> GetAllProcesses() => throw new NotSupportedException();
        public void GetUpdatedProcesses(out ICollection<IProcessInfo> added, out ICollection<IProcessInfo> updated,
            out ICollection<IProcessInfo> removed) => throw new NotSupportedException();
    }

    private sealed partial class SoakCycling
    {
        private readonly record struct Mark(long Ticks, int Sequence, string Stage, int Slot, long Value);

        [StructLayout(LayoutKind.Sequential)]
        internal struct GuiThread
        {
            public int Size, Flags;
            public nint Active, Focus, Capture, Menu, Move, Caret;
            public RECT CaretRect;
        }

        [DllImport("user32.dll")]
        internal static extern bool GetGUIThreadInfo(uint thread, ref GuiThread info);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(nint hwnd);

        private int Slot(nint hwnd) => hwnd == 0 ? -1 : Array.IndexOf(_sequence, hwnd) + 1;

        private (RECT Normal, (int, int, int, int) Outer, bool Zoom, uint Dpi) Placement(nint hwnd)
        {
            var placement = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
            if (!User32NativeMethods.GetWindowPlacement(hwnd, ref placement)) throw Guard(hwnd, "Placement unavailable.");
            return (placement.rcNormalPosition, _native.GetWindowPosition(hwnd), _native.IsWindowMaximized(hwnd), GetDpiForWindow(hwnd));
        }

        private void CheckIdentity(nint hwnd)
        {
            var source = _sources.Single(c => c.Handle == hwnd);
            var title = new StringBuilder(512);
            Native.GetWindowText(hwnd, title, title.Capacity);
            if (Native.GetWindowThreadProcessId(hwnd, out uint pid) == 0 || pid != source.ProcessId ||
                !Native.IsWindowVisible(hwnd) || title.ToString() != source.Title)
                throw Guard(hwnd, "Source identity changed.");
        }

        public void RunFocusSweep(Options options, List<ThumbnailView> views, ILogger logger)
        {
            var rates = options.FocusRates!.Split(',').Select(token =>
                (Hz: int.Parse(token.TrimStart('s')), Serial: token.StartsWith('s'))).ToArray();
            if (!_live || rates.Length > 64 || rates.Any(r => r.Hz is 0 or < -100 or > 100 || r.Hz < 0 && !_allowMinimize)
                || !_config.EnableActiveClientHighlight || !_config.ShowThumbnailOverlays)
                throw new ArgumentException("Use 1-64 nonzero rates up to 100/s, --soak-minimize for negative rates and active highlights.");
            var original = _sequence.Select(Placement).ToArray();
            var initial = Native.GetForegroundWindow();
            uint initialThread = Native.GetWindowThreadProcessId(initial, out uint initialPid);
            var clock = Stopwatch.StartNew();
            string stop = Path.Combine(options.Output, "stop");
            int round = 0;
            var stamp = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
            if (!GetLastInputInfo(ref stamp)) throw new InvalidOperationException("Input guard unavailable.");
            bool Activity()
            {
                var input = new LastInput { Size = stamp.Size };
                return !GetLastInputInfo(ref input) || input.Tick != stamp.Tick;
            }
            bool interrupted = false;
            try
            {
                foreach (var (hz, serialized) in rates)
                {
                    long before = Stopwatch.GetTimestamp();
                    while (Busy() && clock.Elapsed.TotalSeconds < options.Seconds && !File.Exists(stop))
                        Pump(TimeSpan.FromMilliseconds(20));
                    long guardTicks = Stopwatch.GetTimestamp() - before;
                    if (Activity() || clock.Elapsed.TotalSeconds >= options.Seconds || File.Exists(stop) || !SidecarAttached)
                        throw new OperationCanceledException("Stopped, deadline reached or sidecar detached.");
                    Validate(_sequence[0]);
                    _config.MinimizeInactiveClients = false;
                    _reconcile();
                    RunBurst(options, ++round, Math.Abs(hz), hz < 0, serialized, logger, views, guardTicks, Activity,
                        () => clock.Elapsed.TotalSeconds >= options.Seconds || File.Exists(stop));
                    Validate(_sequence[0]);
                    if (!SidecarAttached || !original.SequenceEqual(_sequence.Select(Placement)) ||
                        _windows.Registrations != 12 || _windows.Unregistrations != 0 || _windows.FailedUpdates != 0)
                        throw new InvalidOperationException("Sidecar, source placement or DWM lifetime changed.");
                }
            }
            catch (OperationCanceledException) { interrupted = true; throw; }
            finally
            {
                _config.MinimizeInactiveClients = _originalMinimize;
                if (!interrupted && !Activity() && !Busy() && initialThread != 0 && Slot(Native.GetForegroundWindow()) > 0 &&
                    Native.GetWindowThreadProcessId(initial, out uint pid) == initialThread && initialPid == pid &&
                    !Native.IsIconic(initial))
                    Native.SetForegroundWindow(initial);
            }
        }

        private void RunBurst(Options options, int round, int rate, bool minimize, bool serial,
            ILogger logger, List<ThumbnailView> views, long guardTicks, Func<bool> activity, Func<bool> stopped)
        {
            using var trace = ActivationTrace.Start();
            var marks = new ConcurrentQueue<Mark>();
            void Add(string stage, int sequence = 0, int slot = -1, long value = 0) =>
                marks.Enqueue(new(Stopwatch.GetTimestamp(), sequence, stage, slot, value));
            Add("GuardWait", value: guardTicks);
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            var changed = typeof(ThumbnailManager).GetMethod("ForegroundWindowChanged", hidden)!.CreateDelegate<Action<nint>>(_manager);
            var refresh = typeof(ThumbnailManager).GetMethod("RefreshThumbnails", hidden)!.CreateDelegate<Action>(_manager);
            var threads = _sequence.Select(h => Native.GetWindowThreadProcessId(h, out _)).ToArray();
            int State(int slot)
            {
                if (slot <= 0) return 0;
                nint hwnd = _sequence[slot - 1];
                var gui = new GuiThread { Size = Marshal.SizeOf<GuiThread>() };
                bool read = GetGUIThreadInfo(threads[slot - 1], ref gui);
                return (read && gui.Active == hwnd ? 1 : 0) | (read && gui.Focus == hwnd ? 2 : 0) |
                    (Native.IsIconic(hwnd) ? 0 : 4);
            }
            int cursor = Array.IndexOf(_sequence, _manager.GetActiveClient()?.Id ?? 0);
            int count = rate == 4 && !serial ? 48 : 24;
            int issued = 0, dispatched = 0, accepted = 0, current = 0;
            var targets = new int[count + 1];
            long lastDispatch = 0, samples = 0, maxGap = 0;
            var checks = new List<Task>();
            // None, posted or observed iconic. Release ownership on restoration,
            // not when an asynchronous restore request merely returns.
            const int posted = 1, observed = 2;
            var owned = new int[_sequence.Length];
            Exception? failure = null;
            void Fail(Exception ex) => Interlocked.CompareExchange(ref failure, ex, null);
            var queue = new HotkeyDispatchQueue(action => Dispatcher.UIThread.Post(action, DispatcherPriority.Send), Fail);
            using var done = new CancellationTokenSource();
            var initial = Native.GetForegroundWindow();
            bool cleanup = false;

            void Observe()
            {
                var iconic = new bool[_sequence.Length];
                (int Slot, int State) prior = (-2, 0);
                int lastProbed = 0, lastSequence = 0, lastState = -1;
                long previous = Stopwatch.GetTimestamp();
                bool entered = false;
                while (!done.IsCancellationRequested)
                {
                    var foreground = Native.GetForegroundWindow();
                    int slot = Slot(foreground), state = State(slot);
                    long now = Stopwatch.GetTimestamp();
                    samples++;
                    maxGap = Math.Max(maxGap, now - previous);
                    previous = now;
                    if (prior != (slot, state))
                    {
                        Add("State", slot: slot, value: state);
                        prior = (slot, state);
                    }
                    entered |= slot > 0;
                    if (failure == null && (activity() || slot == 0 && (entered || foreground != initial)))
                    {
                        Add(activity() ? "UserInput" : "External", slot: slot);
                        Fail(new OperationCanceledException("User input or external focus change."));
                    }
                    for (int i = 0; i < iconic.Length; i++)
                    {
                        bool value = Native.IsIconic(_sequence[i]);
                        if (value == iconic[i]) continue;
                        iconic[i] = value;
                        Add(value ? "Iconic" : "Restored", slot: i + 1);
                        if (value && Interlocked.CompareExchange(ref owned[i], observed, posted) == 0)
                            Fail(Guard(_sequence[i], "Unexpected minimization."));
                        if (!value) Interlocked.CompareExchange(ref owned[i], 0, observed);
                    }
                    int seq = Volatile.Read(ref dispatched);
                    if (seq > 0 && !Volatile.Read(ref cleanup))
                    {
                        int target = targets[seq], targetState = target == slot ? state : State(target);
                        if (seq != lastSequence || targetState != lastState)
                        {
                            Add("Gui", seq, target, targetState);
                            lastSequence = seq;
                            lastState = targetState;
                        }
                        if (target == slot && state == 7 && seq != lastProbed && trace.ForegroundSequence == seq)
                        {
                            lastProbed = seq;
                            checks.Add(Task.Run(() =>
                            {
                                var hwnd = _sequence[target - 1];
                                try { CheckIdentity(hwnd); }
                                catch (Exception ex) { Fail(ex); return; }
                                Add("Probe", seq, target);
                                bool reply = User32NativeMethods.SendMessageTimeout(hwnd, 0, 0, 0, 1 | 2 | 32, 250, out _) != 0;
                                Add("Response", seq, target, reply ? 1 : 0);
                                if (reply && State(target) == 7 && Native.GetForegroundWindow() == hwnd)
                                {
                                    Add("Accepted", seq, target);
                                    if (seq == Volatile.Read(ref dispatched)) Volatile.Write(ref accepted, seq);
                                }
                            }));
                        }
                    }
                    Thread.SpinWait(1000);
                }
            }

            void Generate()
            {
                using var timer = new SamplingWaiter();
                long start = Stopwatch.GetTimestamp();
                for (int i = 0; i < count && failure == null && !done.IsCancellationRequested; i++)
                {
                    int seq = i + 1;
                    bool forward = i % 24 < 12;
                    long due = start + i * Stopwatch.Frequency / rate;
                    while (failure == null && !done.IsCancellationRequested)
                    {
                        if (serial && i > 0 && Volatile.Read(ref accepted) != i)
                        {
                            if (Stopwatch.GetTimestamp() > due + 2 * Stopwatch.Frequency)
                                throw new TimeoutException("Serialized target did not accept focus.");
                        }
                        else if (Stopwatch.GetTimestamp() >= due) break;
                        timer.Wait();
                    }
                    if (failure != null || done.IsCancellationRequested) return;
                    cursor = (cursor + (forward ? 1 : -1) + _sequence.Length) % _sequence.Length;
                    Add("Request", seq, cursor + 1, due);
                    Volatile.Write(ref issued, seq);
                    queue.Enqueue(() =>
                    {
                        if (failure != null || cleanup) return;
                        current = seq;
                        _manager.CycleNextClient(forward, _order);
                        lastDispatch = Stopwatch.GetTimestamp();
                    });
                    if (serial) start = Stopwatch.GetTimestamp() - i * Stopwatch.Frequency / rate;
                }
            }

            void GuardAction(Action action)
            {
                try
                {
                    if (activity() || cleanup || failure != null)
                        throw new OperationCanceledException("Activity guard cancelled dispatch.");
                    action();
                }
                catch (Exception error) { Fail(error); throw; }
            }

            _windows.AllowSourceActivation = true;
            _windows.BeforeActivation = hwnd => GuardAction(() =>
            {
                CheckIdentity(hwnd);
                if (current == 0 || (Native.IsIconic(hwnd) && Volatile.Read(ref owned[Slot(hwnd) - 1]) == 0))
                    throw Guard(hwnd, "Unexpected activation or minimization.");
                targets[current] = Slot(hwnd);
                Add("BeforeGui", current, targets[current], State(targets[current]));
            });
            _windows.AfterActivation = _ => Volatile.Write(ref dispatched, current);
            _windows.SoakMinimize = (hwnd, animate) => GuardAction(() =>
            {
                CheckIdentity(hwnd);
                if (!minimize || animate || hwnd == Native.GetForegroundWindow() ||
                    _config.IsPriorityClient(_known[hwnd].Title)) throw Guard(hwnd, "Unsafe minimize request.");
                Interlocked.CompareExchange(ref owned[Slot(hwnd) - 1], posted, 0);
                Add("BeforeMin", current, Slot(hwnd), State(Slot(hwnd)));
                _native.MinimizeWindow(hwnd, false);
            });

            var observer = new ForegroundWindowObserver(changed, logger);
            _config.MinimizeInactiveClients = minimize;
            Task Worker(Action action) => Task.Factory.StartNew(() =>
            {
                try { action(); } catch (Exception ex) { Fail(ex); }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            var sampler = Worker(Observe);
            var generator = Worker(Generate);
            try
            {
                int lastBorder = -2;
                using var wait = new SamplingWaiter();
                var poll = Stopwatch.StartNew();
                var guard = Stopwatch.StartNew();
                var deadline = Stopwatch.StartNew();
                var scenes = views.Select(v => (Slot: Slot(v.Id), Popup: Overlay(v))).ToArray();
                while (failure == null)
                {
                    PumpEvents();
                    if (poll.ElapsedMilliseconds >= _config.ThumbnailRefreshPeriod)
                    {
                        refresh();
                        poll.Restart();
                    }
                    if (guard.ElapsedMilliseconds >= 100)
                    {
                        guard.Restart();
                        if (!SidecarAttached || stopped()) throw new OperationCanceledException("Sidecar or run guard stopped.");
                    }
                    int border = -1;
                    foreach (var (slot, popup) in scenes)
                        if (popup.Scene.ActiveBorder != null) border = border == -1 ? slot : 0;
                    if (border != lastBorder) { Add("Border", slot: border); lastBorder = border; }
                    if (generator.IsCompleted && lastDispatch != 0 && Stopwatch.GetElapsedTime(lastDispatch).TotalSeconds >= 1 &&
                        (dispatched == count || deadline.Elapsed.TotalSeconds >= count / (double)rate + 3)) break;
                    if (deadline.Elapsed.TotalSeconds > count / (double)rate + 10) throw new TimeoutException("Dispatch stalled.");
                    wait.Wait();
                }
            }
            catch (Exception ex) { Fail(ex); }
            finally
            {
                Volatile.Write(ref cleanup, true);
                Add("Cleanup");
                queue.Invalidate();
                observer.Dispose();
                _native.CancelPendingFocus();
                _windows.AllowSourceActivation = false;
                _windows.BeforeActivation = _windows.AfterActivation = null;
                _windows.SoakMinimize = null;
                _config.MinimizeInactiveClients = false;
                var settle = Stopwatch.StartNew();
                long stable = 0;
                var sent = new bool[owned.Length];
                while (settle.ElapsedMilliseconds < TransitionTimeoutMs)
                {
                    bool waiting = false;
                    for (int i = 0; i < owned.Length; i++)
                    {
                        int state = Volatile.Read(ref owned[i]);
                        if (state == 0) continue;
                        nint hwnd = _sequence[i];
                        waiting |= state == posted;
                        if (sent[i] || !Native.IsIconic(hwnd)) continue;
                        try
                        {
                            CheckIdentity(hwnd);
                            sent[i] = true;
                            Add("CleanupRestore", slot: i + 1);
                            if (!User32NativeMethods.ShowWindowAsync(hwnd, WINDOWPLACEMENT.SW_SHOWNOACTIVATE))
                                throw Guard(hwnd, "Cleanup restore failed.");
                        }
                        catch (Exception ex) { sent[i] = true; Fail(ex); }
                    }
                    Pump(TimeSpan.FromMilliseconds(10));
                    if (waiting || _sequence.Any(Native.IsIconic)) stable = 0;
                    else if (stable == 0) stable = Stopwatch.GetTimestamp();
                    else if (Stopwatch.GetElapsedTime(stable).TotalMilliseconds >= RestoreStableMs) break;
                }
                if (stable == 0 || Stopwatch.GetElapsedTime(stable).TotalMilliseconds < RestoreStableMs)
                    Fail(new InvalidOperationException("Source restoration did not stabilize."));
                done.Cancel();
                Task.WaitAll(generator, sampler);
                var probes = Task.WhenAll(checks);
                while (!probes.IsCompleted) Pump(TimeSpan.FromMilliseconds(10));
                if (probes.Exception != null) Fail(probes.Exception);
                Add("End");
                var events = marks.Concat(trace.Snapshot().Select(e => new Mark(e.Ticks, e.Sequence, e.Stage, Slot(e.Window),
                    e.Stage is "Selected" or "Affinity" or "Reconcile" or "Poll" ? Slot((nint)e.Value) : e.Value)))
                    .OrderBy(e => e.Ticks).ToArray();
                if (trace.Dropped != 0 || issued != count) Fail(new InvalidOperationException("Incomplete timing trace."));
                File.WriteAllText(Path.Combine(options.Output, $"burst-{round:D3}.json"), JsonSerializer.Serialize(new
                {
                    Rate = rate, Minimize = minimize, Serial = serial, Failure = failure?.Message,
                    Stopwatch.Frequency, Samples = samples, MaxGap = maxGap, Analysis = Analyze(events, rate), Events = events
                }));
                Console.WriteLine($"Burst {round} at {rate}/s, minimize={minimize}, serial={serial}, requests={issued}, " +
                    $"rawReplies={events.Count(e => e.Stage == "Accepted")}, error={failure?.Message}");
            }
            if (failure != null) throw failure;
        }
    }
}
