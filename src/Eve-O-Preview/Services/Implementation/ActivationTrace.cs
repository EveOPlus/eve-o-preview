using System;
using System.Diagnostics;
using System.Threading;

namespace EveOPreview.Services.Implementation;

/// <summary>
/// Opt-in, process-local timing for the desktop harness. Producers reserve one slot
/// without waiting, formatting, invoking a subscriber or retaining titles/keystrokes.
/// The harness owns sampling the target and exporting the completed trace.
/// </summary>
internal sealed class ActivationTrace : IDisposable
{
    internal readonly record struct Entry(long Ticks, int Sequence, string Stage, nint Window, long Value);

    private static ActivationTrace _current;
    [ThreadStatic] private static int _request;
    private readonly Entry[] _entries = new Entry[65536];
    private readonly bool[] _published = new bool[65536];
    private int _count, _sequence, _foregroundSequence;

    // The queued-minimize path can return from ActivateWindow before the
    // actual native request. An old focus sample cannot acknowledge that call.
    internal int ForegroundSequence => Volatile.Read(ref _foregroundSequence);

    private ActivationTrace() { }
    internal static ActivationTrace Current => Volatile.Read(ref _current);
    internal int CurrentSequence => _request;
    internal int Dropped => Math.Max(0, Volatile.Read(ref _count) - _entries.Length);

    internal static ActivationTrace Start()
    {
        var trace = new ActivationTrace();
        if (Interlocked.CompareExchange(ref _current, trace, null) != null)
            throw new InvalidOperationException("An activation trace is already running.");
        return trace;
    }

    public void Dispose() => Interlocked.CompareExchange(ref _current, null, this);

    internal int Input()
    {
        int sequence = Interlocked.Increment(ref _sequence);
        Write(sequence, "Input", 0, 0);
        return sequence;
    }

    // The input thread transfers its sequence in the existing bounded queue.
    // UI work is synchronous. Unrelated later observers must not inherit the ID.
    internal static RequestScope Enter(string stage, nint window = 0, int sequence = 0)
    {
        if (Current is not { } trace) return default;
        var scope = new RequestScope(_request);
        if (sequence != 0) _request = sequence;
        else if (_request == 0) _request = Interlocked.Increment(ref trace._sequence);
        trace.Record(stage, window);
        return scope;
    }

    internal readonly struct RequestScope(int previous) : IDisposable
    {
        private readonly bool _enabled = true;
        public void Dispose() { if (_enabled) _request = previous; }
    }

    internal void Record(string stage, nint window = 0, long value = 0) => Write(_request, stage, window, value);

    private void Write(int sequence, string stage, nint window, long value)
    {
        long ticks = Stopwatch.GetTimestamp();
        int index = Interlocked.Increment(ref _count) - 1;
        if ((uint)index >= (uint)_entries.Length) return;
        _entries[index] = new Entry(ticks, sequence, stage, window, value);
        Volatile.Write(ref _published[index], true);
        if (stage == "ForegroundCall") Volatile.Write(ref _foregroundSequence, sequence);
    }

    // Only copy complete records, even when input is arriving concurrently.
    internal Entry[] Snapshot()
    {
        int count = Math.Min(Volatile.Read(ref _count), _entries.Length);
        int ready = 0;
        while (ready < count && Volatile.Read(ref _published[ready])) ready++;
        return _entries[..ready];
    }
}
