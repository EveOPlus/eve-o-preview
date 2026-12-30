using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using EveOPreview.Configuration;
using EveOPreview.Input;
using EveOPreview.Services;
using EveOPreview.Services.Implementation;
using EveOPreview.Services.Interface;
using EveOPreview.Services.Interop;
using EveOPreview.View;
using MediatR;
using Serilog;

namespace EveOPreview.RenderingSmoke;

internal static partial class Program
{
    // Only the explicitly enabled cycling soak constructs this fixture. Do not
    // start discovery, attach hooks, register real shortcuts or run affinity.
    private sealed partial class SoakCycling : IDisposable
    {
        private const int TransitionTimeoutMs = 2000, RestoreStableMs = 40;
        private sealed class CycleGuardException(string message) : InvalidOperationException(message) { }

        private sealed class Mode
        {
            public long Forward { get; set; }
            public long Reverse { get; set; }
            public long Attempts { get; set; }
            public long Misses { get; set; }
            public long Wrong { get; set; }
            public long Over250Ms { get; set; }
            public long Minimized { get; set; }
            public long Restored { get; set; }
            public int Incomplete { get; set; }
            public int Bursts { get; set; }
            public int AtLeastFourPerSecond { get; set; }
            public double LastPerSecond { get; set; }
            public double BestPerSecond { get; set; }
        }

        private readonly ThumbnailManager _manager;
        private readonly WindowManager _native;
        private readonly CountingWindowManager _windows;
        private readonly IThumbnailConfiguration _config;
        private readonly bool _live, _allowMinimize, _originalMinimize, _delayMockMinimize;
        private bool _mockMinimizeQueued;
        private readonly Client[] _sources;
        private readonly SortedDictionary<int, string> _order;
        private readonly nint[] _sequence;
        private readonly Dictionary<nint, IThumbnailView> _known;
        private readonly Action _reconcile;
        private readonly HashSet<nint> _owned = [], _observed = [], _forward = [], _reverse = [];
        private readonly HashSet<nint> _passForward = [], _passReverse = [];
        private readonly Mode _regular = new(), _minimize = new(), _rapid = new(), _rapidMinimize = new();
        private Mode? _mode;
        private int _rounds, _slot, _step;
        private long _attempts, _misses, _wrong, _minimized, _restored, _started, _burstStart, _burstMisses, _burstMinimized;
        private long _threadConfirmations, _confirmedAt;
        private long _minimizeRequestedAt, _waitStarted, _minimizeWaits, _restoreStableSince;
        private double _maxMinimizeWaitMs;
        private double _nextRound, _nextSwitch, _maxLatency;
        private nint _target, _previous, _deferred, _expected, _pendingMinimize;
        private CycleGuardException? _guardFailure;
        public bool InRound => _mode != null;
        public bool AllowsMinimized(nint hwnd) => _owned.Contains(hwnd);

        public SoakCycling(List<ThumbnailView> views, IThumbnailConfiguration config, WindowManager windowManager,
            bool live, bool minimizeCycle, CountingWindowManager windows, ILogger logger, bool delayMockMinimize = false)
        {
            if (delayMockMinimize && (live || !minimizeCycle))
                throw new ArgumentException("Delayed minimization is restricted to the mock minimize rehearsal.");
            _delayMockMinimize = delayMockMinimize;
            _live = live;
            _allowMinimize = minimizeCycle;
            _config = config;
            _originalMinimize = config.MinimizeInactiveClients;
            _native = windowManager;
            _windows = windows;
            _sources = live ? Native.FindClients().ToArray() :
                views.Select(v => new Client(v.Id.ToInt64(), Environment.ProcessId, v.Title, false)).ToArray();
            if ((live && _sources.Length != 12) || _sources.Length < 2 || views.Count != _sources.Length ||
                _sources.Select(c => c.Handle).Distinct().Count() != views.Count ||
                _sources.Select(c => c.Title).Distinct(StringComparer.OrdinalIgnoreCase).Count() != views.Count ||
                (live && _sources.Select(c => c.ProcessId).Distinct().Count() != views.Count) ||
                _sources.Any(c => c.Minimized || !c.Title.StartsWith("EVE - ", StringComparison.Ordinal) ||
                    string.IsNullOrWhiteSpace(c.Title[6..]) || !views.Any(v => v.Id == (nint)c.Handle && v.Title == c.Title)))
                throw new InvalidOperationException("Cycle sources do not match the initial named, visible previews.");

            _order = live
                ? config.CycleGroups.Select(g => g.ClientsOrder).OrderByDescending(g => g.Count)
                    .FirstOrDefault(g => _sources.All(c => g.ContainsValue(c.Title)))
                    ?? throw new InvalidOperationException("No configured cycle group covers all live sources.")
                : new SortedDictionary<int, string>(views.Select((v, i) => (v.Title, i)).ToDictionary(x => x.i, x => x.Title));
            // Independent assertion only. The production manager chooses and requests the actual target.
            var byTitle = views.ToDictionary(v => v.Title, v => v.Id, StringComparer.Ordinal);
            _sequence = _order.Values.Where(byTitle.ContainsKey).Select(title => byTitle[title]).ToArray();
            if (_sequence.Length != views.Count || _sequence.Distinct().Count() != views.Count ||
                _sources.Any(c => config.IsClientCycleSkipped(c.Title)))
                throw new InvalidOperationException("Cycle order must include every source once without skips.");
            if (live) StartHostSidecar();
            _manager = new ThumbnailManager(NoOp.Create<IMediator>(), config, NoOp.Create<IProcessMonitor>(), windows,
                NoOp.Create<IThumbnailViewFactory>(), NoOp.Create<IHotkeyService>(), NoOp.Create<IHookService>(),
                NoOp.Create<IGlobalEvents>(), logger);
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            _known = (Dictionary<nint, IThumbnailView>)typeof(ThumbnailManager).GetField("_thumbnailViews", hidden)!.GetValue(_manager)!;
            foreach (var view in views) _known.Add(view.Id, view);
            _reconcile = typeof(ThumbnailManager).GetMethod("ReconcileForegroundWindow", hidden)!.CreateDelegate<Action>(_manager);
            _nextRound = live ? 15 : 0;
        }

        // Use exactly the desktop app's automatic debugger path. It targets
        // the calling process and ends when the test host exits.
        private static void StartHostSidecar()
        {
            if (HostDebugged()) throw new InvalidOperationException("Start the live cycle proof without an external debugger.");
            DebuggerSidecar.LaunchTheSideCar();
            var timeout = Stopwatch.StartNew();
            while (!HostDebugged() && timeout.ElapsedMilliseconds < 8000) Pump(TimeSpan.FromMilliseconds(25));
            if (!HostDebugged()) throw new InvalidOperationException("Production debugger sidecar did not attach to the test host.");
        }

        private static bool HostDebugged()
        {
            using var host = Process.GetCurrentProcess();
            bool present = false;
            if (!KernelNativeMethods.CheckRemoteDebuggerPresent(host.Handle, ref present))
                throw new InvalidOperationException("Unable to verify the test host debugger.");
            return present;
        }

        public bool SidecarAttached => _live && HostDebugged();

        [StructLayout(LayoutKind.Sequential)]
        private struct LastInput { public uint Size, Tick; }
        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref LastInput input);
        [DllImport("user32.dll")]
        private static extern nint GetActiveWindow();

        // A private rehearsal desktop may have no desktop foreground. A real
        // live confirmation must always come from GetForegroundWindow.
        private nint CurrentWindow()
        {
            var foreground = Native.GetForegroundWindow();
            return !_live && foreground == 0 ? GetActiveWindow() : foreground;
        }

        private bool Busy()
        {
            if (!_live) return false;
            var input = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
            if (!GetLastInputInfo(ref input) || unchecked((uint)Environment.TickCount - input.Tick) < 1500 ||
                Native.GetForegroundWindow() == 0) return true;
            for (int key = 1; key < 255; key++)
                if ((Native.GetAsyncKeyState(key) & 0x8000) != 0) return true;
            return false;
        }

        private CycleGuardException Guard(nint hwnd, string reason) =>
            new($"Cycle guard failed at attempt {_attempts}, step {_step + 1}, source {Array.IndexOf(_sequence, hwnd) + 1}. {reason}");

        private void CheckSource(Client expected, Client current)
        {
            var hwnd = (nint)expected.Handle;
            if (expected.Handle != current.Handle) throw Guard(hwnd, "Window handle changed.");
            if (expected.ProcessId != current.ProcessId) throw Guard(hwnd, "Source process changed.");
            if (expected.Title != current.Title) throw Guard(hwnd, "Source title changed.");
            if (current.Minimized && !AllowsMinimized(hwnd)) throw Guard(hwnd, "Unexpected minimized source.");
        }

        private void Validate(nint hwnd, bool cleanup = false)
        {
            var source = _sources.FirstOrDefault(c => c.Handle == hwnd.ToInt64())
                ?? throw Guard(hwnd, "Target is outside the frozen source set.");
            if (_live)
            {
                var found = Native.FindClients();
                // If another client exits, still restore surviving, verified windows we minimized.
                if (cleanup)
                    CheckSource(source, found.FirstOrDefault(c => c.Handle == source.Handle)
                        ?? throw Guard(hwnd, "Source missing during cleanup."));
                else
                {
                    if (found.Count != _sources.Length)
                        throw Guard(hwnd, $"Expected {_sources.Length} visible sources, found {found.Count}.");
                    for (int i = 0; i < found.Count; i++) CheckSource(_sources[i], found[i]);
                }
            }
            Native.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid != source.ProcessId) throw Guard(hwnd, "Target window owner changed.");
            if (!Native.IsWindowVisible(hwnd)) throw Guard(hwnd, "Target window is no longer visible.");
            if (Native.IsIconic(hwnd) && !AllowsMinimized(hwnd)) throw Guard(hwnd, "Target minimized outside the cycle.");
        }

        private void BeforeActivation(nint hwnd)
        {
            if (hwnd != _expected || hwnd == _previous)
            {
                _wrong++;
                _mode!.Wrong++;
                throw new InvalidOperationException("Production cycle chose an unexpected target.");
            }
            // ActivateClient logs and catches errors. Preserve guard failures for the outer loop.
            try
            {
                if (!InRound || _target != 0 || _manager.GetActiveClient()?.Id != hwnd)
                    throw Guard(hwnd, "Unexpected cycle activation.");
                Validate(hwnd);
                _target = hwnd;
            }
            catch (Exception ex) { _guardFailure = ex as CycleGuardException ?? Guard(hwnd, $"Activation check threw {ex.GetType().Name}."); throw; }
        }

        private void MinimizePrevious(nint hwnd, bool animate)
        {
            try
            {
                if (!_allowMinimize || !InRound || !_config.MinimizeInactiveClients || hwnd == _target || _target == 0)
                    throw Guard(hwnd, "Unexpected cycle minimization.");
                if (hwnd != _previous || _owned.Contains(hwnd)) return;
                if (CurrentWindow() != _target) { _deferred = hwnd; return; }
                Validate(hwnd);
                if (CurrentWindow() != _target || Busy()) return;
                if (_pendingMinimize != 0) throw Guard(hwnd, "Prior minimize still pending.");
                _owned.Add(hwnd);
                _pendingMinimize = hwnd;
                _minimizeRequestedAt = Stopwatch.GetTimestamp();
                // Reproduce a late asynchronous minimize at the reversal on the
                // mock UI thread. The next switch would normally be due in 140 ms.
                if (_delayMockMinimize && _step == _sources.Length - 1)
                {
                    _mockMinimizeQueued = true;
                    return;
                }
                _native.MinimizeWindow(hwnd, animate);
            }
            catch (Exception ex) { _guardFailure = ex as CycleGuardException ?? Guard(hwnd, $"Minimize check threw {ex.GetType().Name}."); throw; }
        }

        // ShowWindowAsync queues the minimize. In particular, the first reverse
        // switch can target the window just minimized on the last forward step.
        // Yield to the outer UI pump until the request is actually observed.
        private bool MinimizePending(bool switchDue)
        {
            if (_pendingMinimize == 0) return false;
            if (_mockMinimizeQueued && Stopwatch.GetElapsedTime(_minimizeRequestedAt).TotalMilliseconds >= 300)
            {
                Validate(_pendingMinimize);
                if (CurrentWindow() == _pendingMinimize || Native.IsIconic(_pendingMinimize))
                    throw Guard(_pendingMinimize, "Mock reversal source changed before the delayed minimize.");
                _mockMinimizeQueued = false;
                _native.MinimizeWindow(_pendingMinimize, false);
            }
            if (_waitStarted != 0)
                _maxMinimizeWaitMs = Math.Max(_maxMinimizeWaitMs, Stopwatch.GetElapsedTime(_waitStarted).TotalMilliseconds);
            if (Native.IsIconic(_pendingMinimize))
            {
                RecordMinimized(_pendingMinimize);
                return false;
            }
            if (Stopwatch.GetElapsedTime(_minimizeRequestedAt).TotalMilliseconds >= TransitionTimeoutMs)
                throw Guard(_pendingMinimize, $"Minimize was not observed within {TransitionTimeoutMs} ms.");
            if (switchDue && _waitStarted == 0)
            {
                _waitStarted = Stopwatch.GetTimestamp();
                _minimizeWaits++;
            }
            return true;
        }

        public void Tick(string phase, double elapsedSeconds, Action<nint> select)
        {
            if (!InRound && elapsedSeconds < _nextRound) return;
            if (phase is "recovery" or "final-idle")
            {
                if (InRound) EndRound(false);
                return;
            }
            bool pending = MinimizePending(_target == 0 && elapsedSeconds >= _nextSwitch);
            if (_target != 0) { Observe(select); return; }
            if (pending || elapsedSeconds < _nextSwitch) return;
            // This serialized control owns one outgoing source at a time. A slow
            // confirmation must not push the next step into repeat coalescing.
            // The separate fixed-rate diagnostic deliberately allows overlap.
            if (_confirmedAt != 0 && Stopwatch.GetElapsedTime(_confirmedAt).TotalMilliseconds <
                ThumbnailManager.RepeatWindowMs) return;
            bool demonstration = _live && (_slot == 0 || (_slot == 1 && _allowMinimize));
            if (!InRound && !demonstration && phase is not ("normal" or "heavy" or "intermittent")) return;
            if (Busy()) { _nextSwitch = elapsedSeconds + .25; return; }
            if (_mode == null)
            {
                if (_live && !SidecarAttached) throw new InvalidOperationException("Lost the test host debugger before cycling.");
                _mode = (_slot++ % (_allowMinimize ? 4 : 2)) switch
                {
                    0 => _rapid,
                    1 when _allowMinimize => _rapidMinimize,
                    3 => _minimize,
                    _ => _regular
                };
                _nextRound = _slot == 1 && _allowMinimize ? elapsedSeconds : elapsedSeconds + 600;
                _step = 0;
                _passForward.Clear();
                _passReverse.Clear();
                _burstMisses = _misses;
                _burstMinimized = _minimized;
                _burstStart = Stopwatch.GetTimestamp();
            }
            _previous = CurrentWindow();
            // Reconcile user-driven foreground changes without minimizing the old selection.
            _config.MinimizeInactiveClients = false;
            _reconcile();
            int index = Array.IndexOf(_sequence, _manager.GetActiveClient()?.Id ?? 0);
            bool forward = _step < _sources.Length;
            _expected = _sequence[forward ? (index + 1) % _sequence.Length :
                (Math.Max(index, 0) + _sequence.Length - 1) % _sequence.Length];
            _config.MinimizeInactiveClients = _mode == _minimize || _mode == _rapidMinimize;
            _nextSwitch = elapsedSeconds + (!_live ? .14 : _mode == _rapid || _mode == _rapidMinimize ? .2 : 2);
            _attempts++;
            _mode.Attempts++;
            _restoreStableSince = 0;
            _started = Stopwatch.GetTimestamp();
            _windows.AllowSourceActivation = true;
            _windows.BeforeActivation = BeforeActivation;
            _windows.SoakMinimize = MinimizePrevious;
            try { _manager.CycleNextClient(forward, _order); }
            finally
            {
                _windows.AllowSourceActivation = false;
                _windows.BeforeActivation = null;
                _windows.SoakMinimize = null;
            }
            if (_guardFailure != null) throw _guardFailure;
            if (_target == 0) { Miss(); return; }
            Observe(select);
        }

        private void Miss()
        {
            _misses++;
            _mode!.Misses++;
            bool restoring = _owned.Contains(_target);
            _target = _deferred = 0;
            if (restoring || _misses - _burstMisses >= 3) EndRound(false);
        }

        private void Observe(Action<nint> select)
        {
            var foreground = Native.GetForegroundWindow();
            bool threadOnly = !_live && foreground == 0;
            var actual = threadOnly ? GetActiveWindow() : foreground;
            double latency = Stopwatch.GetElapsedTime(_started).TotalMilliseconds;
            bool restoring = _owned.Contains(_target);
            if (restoring && latency >= TransitionTimeoutMs)
                throw Guard(_target, $"Restore did not stabilize within {TransitionTimeoutMs} ms.");
            if (actual != _target || Native.IsIconic(_target))
            {
                _restoreStableSince = 0;
                if (restoring && Native.IsIconic(_target)) return;
                if (latency < 800) return;
                if (actual != 0 && actual != _previous) { _wrong++; _mode!.Wrong++; }
                Miss();
                return;
            }
            if (restoring)
            {
                if (_restoreStableSince == 0) _restoreStableSince = Stopwatch.GetTimestamp();
                if (Stopwatch.GetElapsedTime(_restoreStableSince).TotalMilliseconds < RestoreStableMs) return;
                Validate(actual);
                if (CurrentWindow() != actual || Native.IsIconic(actual)) { _restoreStableSince = 0; return; }
                latency = Stopwatch.GetElapsedTime(_started, _restoreStableSince).TotalMilliseconds;
            }
            if (threadOnly) _threadConfirmations++;
            if (latency > 250) _mode!.Over250Ms++;
            // This fixture does not start discovery or the foreground observer.
            // Deliver its verified foreground sample through the same policy.
            _windows.SoakMinimize = MinimizePrevious;
            try { _manager.ConfirmClientForeground(actual); }
            finally { _windows.SoakMinimize = null; }
            _confirmedAt = Stopwatch.GetTimestamp();
            if (_deferred != 0) MinimizePrevious(_deferred, false);
            Restored(actual);
            _maxLatency = Math.Max(_maxLatency, latency);
            select(actual);
            if (_step < _sources.Length) { _mode!.Forward++; _forward.Add(actual); _passForward.Add(actual); }
            else { _mode!.Reverse++; _reverse.Add(actual); _passReverse.Add(actual); }
            _target = _deferred = 0;
            if (++_step == 2 * _sources.Length) EndRound(true);
        }

        private void EndRound(bool complete)
        {
            double duration = Stopwatch.GetElapsedTime(_burstStart).TotalSeconds;
            RestoreAll();
            bool needsMinimize = _mode == _minimize || _mode == _rapidMinimize;
            if (complete && _passForward.Count == _sources.Length && _passReverse.Count == _sources.Length &&
                _misses == _burstMisses && (!needsMinimize || (_minimized > _burstMinimized && _restored == _minimized)))
            {
                _rounds++;
                _mode!.Bursts++;
                _mode.LastPerSecond = (_step - 1) / duration;
                _mode.BestPerSecond = Math.Max(_mode.LastPerSecond, _mode.BestPerSecond);
                if (_mode.LastPerSecond >= 4) _mode.AtLeastFourPerSecond++;
            }
            else _mode!.Incomplete++;
            _config.MinimizeInactiveClients = _originalMinimize;
            _mode = null;
            _target = _deferred = 0;
        }

        private void RecordMinimized(nint hwnd)
        {
            if (!_observed.Add(hwnd)) return;
            if (_pendingMinimize == hwnd) { _pendingMinimize = 0; _waitStarted = 0; }
            _minimized++;
            _mode!.Minimized++;
        }

        private void Restored(nint hwnd)
        {
            if (!_owned.Contains(hwnd)) return;
            if (!_observed.Remove(hwnd)) throw Guard(hwnd, "Restore preceded observed minimization.");
            _owned.Remove(hwnd);
            _restored++;
            _mode!.Restored++;
        }

        public void RestoreAll()
        {
            _config.MinimizeInactiveClients = _originalMinimize;
            if (_mockMinimizeQueued) // Interrupted before the mock command was issued.
            {
                _owned.Remove(_pendingMinimize);
                _pendingMinimize = 0;
                _mockMinimizeQueued = false;
                _waitStarted = 0;
            }
            if (_owned.Count == 0) return;
            CycleGuardException? failure = null;
            foreach (var hwnd in _owned.ToArray())
            {
                try
                {
                    Validate(hwnd, cleanup: true);
                    if (!_observed.Contains(hwnd))
                    {
                        var wait = Stopwatch.StartNew();
                        while (!Native.IsIconic(hwnd) && wait.ElapsedMilliseconds < TransitionTimeoutMs)
                            Pump(TimeSpan.FromMilliseconds(10));
                        Validate(hwnd, cleanup: true);
                        if (!Native.IsIconic(hwnd)) throw Guard(hwnd, "Pending minimize timed out during cleanup.");
                        RecordMinimized(hwnd);
                    }
                    if (Native.IsIconic(hwnd)) _native.ActivateWindow(hwnd);
                    var timeout = Stopwatch.StartNew();
                    long stable = 0;
                    while (timeout.ElapsedMilliseconds < TransitionTimeoutMs)
                    {
                        if (Native.IsIconic(hwnd)) stable = 0;
                        else if (stable == 0) stable = Stopwatch.GetTimestamp();
                        else if (Stopwatch.GetElapsedTime(stable).TotalMilliseconds >= RestoreStableMs) break;
                        Pump(TimeSpan.FromMilliseconds(10));
                    }
                    Validate(hwnd, cleanup: true);
                    if (stable == 0 || Stopwatch.GetElapsedTime(stable).TotalMilliseconds < RestoreStableMs || Native.IsIconic(hwnd))
                        throw Guard(hwnd, "Restore did not stabilize during cleanup.");
                    Restored(hwnd);
                }
                catch (CycleGuardException ex) { failure ??= ex; } // Still restore every verified survivor.
            }
            if (failure != null) throw failure;
            Validate(_sequence[0]); // Recheck the whole live source set after releasing ownership.
        }

        public object Snapshot() => new
        {
            Forward = _regular.Forward + _minimize.Forward + _rapid.Forward + _rapidMinimize.Forward,
            Reverse = _regular.Reverse + _minimize.Reverse + _rapid.Reverse + _rapidMinimize.Reverse,
            Attempts = _attempts, Misses = _misses, Wrong = _wrong, Covered = _forward.Intersect(_reverse).Count(),
            Rounds = _rounds, MaxLatencyMs = _maxLatency, Pending = _target != 0, InRound,
            Live = _live, SidecarAttached, ThreadActiveConfirmations = _threadConfirmations,
            Minimized = _minimized, Restored = _restored, Outstanding = _owned.Count,
            MinimizeWaits = _minimizeWaits, MaxMinimizeWaitMs = _maxMinimizeWaitMs, MinimizePending = _pendingMinimize != 0,
            Regular = _regular, Minimize = _minimize, RapidRegular = _rapid, RapidMinimize = _rapidMinimize
        };

        public void VerifyComplete()
        {
            if (_delayMockMinimize && (_minimizeWaits == 0 || _maxMinimizeWaitMs <= 0))
                throw new InvalidOperationException("The mock reversal did not exercise the delayed minimize wait.");
            if (InRound || _target != 0 || _pendingMinimize != 0 || _owned.Count != 0 || _observed.Count != 0 ||
                _forward.Count != _sources.Length || _reverse.Count != _sources.Length ||
                _rapid.AtLeastFourPerSecond == 0 || (_allowMinimize && (_rapidMinimize.AtLeastFourPerSecond == 0 ||
                    _minimized == 0 || _minimized != _restored)))
                throw new InvalidOperationException("Incomplete bidirectional cycle, rapid burst or restoration evidence.");
        }

        // The outer finally restores and records its result before disposing the fixture.
        public void Dispose()
        {
            _known.Clear();
            _manager.Dispose();
        }
    }
}
