using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using EveOPreview.Services.Interop;
using Serilog;

namespace EveOPreview.Services.Implementation;

// Source windows only. The preview HWNDs and their DWM registrations never change.
internal sealed class ClientWindowTransitions(ILogger logger, IClientWindowApi api,
    Func<nint, uint, uint, Action> onQueuedReversal = null)
{
    private const int InvalidArgument = unchecked((int)0x80070057);
    internal const int TimeoutMs = 2000; // Same upper bound as the cycling soak.
    private readonly object _gate = new();
    private readonly Dictionary<nint, Change> _changes = new();

    private sealed class Change((uint Thread, uint Process) owner, bool minimize)
    {
        internal readonly (uint Thread, uint Process) Owner = owner;
        internal readonly bool Minimize = minimize;
        internal bool Suppressed, Pending = true, Restored;
    }

    public void Minimize(nint hwnd, IProcessInfo client) => Request(hwnd, client, minimize: true, automatic: true);

    public void Restore(nint hwnd, IProcessInfo client, bool minimizeInactive) =>
        Request(hwnd, client, minimize: false, automatic: minimizeInactive && client?.IsEveClient == true);

    private void Request(nint hwnd, IProcessInfo client, bool minimize, bool automatic)
    {
        Change change;
        bool reversing;
        lock (_gate)
        {
            bool iconic = api.Iconic(hwnd);
            _changes.TryGetValue(hwnd, out var previous);
            if (previous == null && iconic == minimize) return;
            var owner = api.Owner(hwnd);
            if (owner.Thread == 0 || (client != null && client.ProcessId != owner.Process)) return;
            if (previous != null && previous.Owner != owner)
            {
                _changes.Remove(hwnd);
                previous = null;
            }

            // A fast reversal needs the opposite command on the same queue, even
            // before WS_MINIMIZE changes. Do not queue activation on that HWND:
            // the owner's queue may not run until after the next selection.
            if (previous?.Pending == true && previous.Minimize == minimize) return;
            reversing = iconic == minimize;
            if (reversing && previous?.Pending != true)
            {
                if (!minimize) Forget(hwnd);
                return;
            }
            if (!automatic && previous == null)
            {
                Post(hwnd, minimize: false);
                return;
            }
            change = new Change(owner, minimize);
            change.Suppressed = previous?.Suppressed == true || Suppress(hwnd, client);
            _changes[hwnd] = change;
        }

        bool posted = false;
        Action cancelWatch = null;
        try
        {
            if (!minimize && reversing)
                cancelWatch = onQueuedReversal?.Invoke(hwnd, change.Owner.Process, change.Owner.Thread);
            posted = api.Owner(hwnd) == change.Owner && Post(hwnd, minimize);
        }
        finally
        {
            if (posted) _ = ObserveAsync(hwnd, change, reversing);
            else
            {
                cancelWatch?.Invoke();
                Finish(hwnd, change, remove: true);
            }
        }
    }

    public void Restored(nint hwnd)
    {
        lock (_gate)
            if (_changes.TryGetValue(hwnd, out var change) && !change.Minimize)
                change.Restored = true;
    }

    private bool Post(nint hwnd, bool minimize)
    {
        // SW_RESTORE and SW_SHOWMAXIMIZED both activate, even when a later
        // SetForegroundWindow has already succeeded on another input queue.
        // Let only the immediate foreground request choose the input queue.
        int command = minimize ? WINDOWPLACEMENT.SW_SHOWMINNOACTIVE : WINDOWPLACEMENT.SW_SHOWNOACTIVATE;
        ActivationTrace.Current?.Record(minimize ? "Minimize" : "Restore", hwnd, command);
        bool posted = api.Show(hwnd, command);
        ActivationTrace.Current?.Record(minimize ? "MinimizeReturn" : "RestoreReturn", hwnd, posted ? 1 : 0);
        return posted;
    }

    private bool Suppress(nint hwnd, IProcessInfo client)
    {
        // The documented BOOL is set-only. Preserve readable overrides. On a
        // set-only system, return EVE to the normal Windows policy (FALSE).
        // Production requires a cached client. Monitor-free fixtures own their sources.
        if (client?.IsEveClient == false) return false;
        int hr = api.GetDisabled(hwnd, out int original);
        if (hr == 0 ? original != 0 : hr != InvalidArgument) return false;
        return api.SetDisabled(hwnd, 1) == 0;
    }

    private async Task ObserveAsync(nint hwnd, Change change, bool reversing)
    {
        // The deadline also covers an unavailable/stalled compositor. Never
        // wait for a client message, a presentation or this task on the UI thread.
        try
        {
            await Task.Run(() =>
            {
                // DwmFlush paces observation. It cannot flush a different process's
                // queue. During a reversal the initial state is a false positive.
                // If both changes happen between samples, keep the override
                // until replacement or the bounded deadline instead of probing.
                bool seen = false;
                while (api.NextFrame() >= 0)
                {
                    lock (_gate)
                    {
                        if (_changes.GetValueOrDefault(hwnd) != change || !change.Pending ||
                            api.Owner(hwnd) != change.Owner) return;
                        bool matched = api.Iconic(hwnd) == change.Minimize;
                        if (!matched || change.Restored) reversing = false;
                        if (reversing) continue;
                        if (seen && matched) return;
                        seen = matched;
                    }
                }
            }).WaitAsync(TimeSpan.FromMilliseconds(TimeoutMs)).ConfigureAwait(false);
        }
        catch (TimeoutException) { logger.Debug("Client transition timed out for HWND {Handle}", hwnd); }
        catch (Exception ex) { logger.Warning(ex, "Client transition observation failed for HWND {Handle}", hwnd); }
        finally { Finish(hwnd, change, remove: !change.Minimize); }
    }

    private void Finish(nint hwnd, Change change, bool remove)
    {
        lock (_gate)
        {
            // Later requests inherit suppression. Stale completions have no effect.
            if (_changes.GetValueOrDefault(hwnd) != change) return;
            change.Pending = false;
            if (api.Owner(hwnd) != change.Owner)
            {
                _changes.Remove(hwnd);
                return;
            }
            if (change.Suppressed)
            {
                int hr = api.SetDisabled(hwnd, 0);
                if (hr != 0 && api.Owner(hwnd) == change.Owner)
                {
                    // Retry a transient failure. Keep ownership for a later
                    // cleanup attempt if Windows still refuses the reset.
                    hr = api.SetDisabled(hwnd, 0);
                    if (hr != 0)
                    {
                        logger.Warning("Could not restore transitions for HWND {Handle}, HRESULT {HResult:X}", hwnd, hr);
                        return;
                    }
                }
                change.Suppressed = false;
            }
            if (remove) _changes.Remove(hwnd);
        }
    }

    public void Forget(nint hwnd)
    {
        lock (_gate)
            if (_changes.TryGetValue(hwnd, out var change)) Finish(hwnd, change, remove: true);
    }

    public void Reset()
    {
        lock (_gate)
            foreach (var hwnd in new List<nint>(_changes.Keys)) Forget(hwnd);
    }
}

internal interface IClientWindowApi
{
    (uint Thread, uint Process) Owner(nint hwnd);
    bool Iconic(nint hwnd);
    bool Show(nint hwnd, int command);
    int GetDisabled(nint hwnd, out int disabled);
    int SetDisabled(nint hwnd, int disabled);
    int NextFrame();
}

internal sealed class ClientWindowApi : IClientWindowApi
{
    private const int Attribute = DwmNativeMethods.DWMWA_TRANSITIONS_FORCEDISABLED;
    public (uint Thread, uint Process) Owner(nint hwnd) =>
        (User32NativeMethods.GetWindowThreadProcessId(hwnd, out uint process), process);
    public bool Iconic(nint hwnd) => User32NativeMethods.IsIconic(hwnd);
    public bool Show(nint hwnd, int command) => User32NativeMethods.ShowWindowAsync(hwnd, command);
    public int GetDisabled(nint hwnd, out int disabled) =>
        DwmNativeMethods.DwmGetWindowAttribute(hwnd, Attribute, out disabled, sizeof(int));
    public int SetDisabled(nint hwnd, int disabled) =>
        DwmNativeMethods.DwmSetWindowAttribute(hwnd, Attribute, ref disabled, sizeof(int));
    public int NextFrame() => DwmNativeMethods.DwmFlush();
}
