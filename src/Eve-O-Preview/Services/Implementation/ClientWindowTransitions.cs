using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using EveOPreview.Services.Interop;
using Serilog;

namespace EveOPreview.Services.Implementation;

// Source windows only. The preview HWNDs and their DWM registrations never change.
internal sealed class ClientWindowTransitions(ILogger logger, IClientWindowApi api)
{
    private const int InvalidArgument = unchecked((int)0x80070057);
    private const int TimeoutMs = 2000; // Same upper bound as the cycling soak.
    private readonly object _gate = new();
    private readonly Dictionary<nint, Change> _changes = new();

    private sealed class Change((uint Thread, uint Process) owner, bool minimize)
    {
        internal readonly (uint Thread, uint Process) Owner = owner;
        internal readonly bool Minimize = minimize;
        internal bool Suppressed, Pending = true;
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
            // before WS_MINIMIZE changes. A second SW_RESTORE could restore down.
            if (previous?.Pending == true && previous.Minimize == minimize) return;
            reversing = iconic == minimize;
            if (reversing && previous?.Pending != true)
            {
                if (!minimize) Forget(hwnd);
                return;
            }
            if (!automatic && previous == null)
            {
                api.Show(hwnd, WINDOWPLACEMENT.SW_RESTORE);
                return;
            }
            change = new Change(owner, minimize);
            change.Suppressed = previous?.Suppressed == true || Suppress(hwnd, client);
            _changes[hwnd] = change;
        }

        bool posted = false;
        try
        {
            int command = minimize ? WINDOWPLACEMENT.SW_SHOWMINNOACTIVE :
                api.Zoomed(hwnd) ? WINDOWPLACEMENT.SW_SHOWMAXIMIZED : WINDOWPLACEMENT.SW_RESTORE;
            posted = api.Owner(hwnd) == change.Owner && api.Show(hwnd, command);
        }
        finally
        {
            if (posted) _ = ObserveAsync(hwnd, change, reversing);
            else Finish(hwnd, change, remove: true);
        }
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
                if (reversing && api.Owner(hwnd) == change.Owner)
                {
                    // Both states can look correct while the target queue is
                    // still blocked. Only probe after posting the reversal.
                    api.WaitForResponse(hwnd, TimeoutMs);
                }

                // DwmFlush paces observation. It cannot flush a different process's
                // queue. Require the requested state across a presentation.
                bool seen = false;
                while (api.NextFrame() >= 0)
                {
                    lock (_gate)
                    {
                        if (_changes.GetValueOrDefault(hwnd) != change || !change.Pending ||
                            api.Owner(hwnd) != change.Owner) return;
                        bool matched = api.Iconic(hwnd) == change.Minimize;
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
    bool Zoomed(nint hwnd);
    bool Show(nint hwnd, int command);
    int GetDisabled(nint hwnd, out int disabled);
    int SetDisabled(nint hwnd, int disabled);
    int NextFrame();
    void WaitForResponse(nint hwnd, uint timeoutMs);
}

internal sealed class ClientWindowApi : IClientWindowApi
{
    private const int Attribute = DwmNativeMethods.DWMWA_TRANSITIONS_FORCEDISABLED;
    public (uint Thread, uint Process) Owner(nint hwnd) =>
        (User32NativeMethods.GetWindowThreadProcessId(hwnd, out uint process), process);
    public bool Iconic(nint hwnd) => User32NativeMethods.IsIconic(hwnd);
    public bool Zoomed(nint hwnd) => User32NativeMethods.IsZoomed(hwnd);
    public bool Show(nint hwnd, int command) => User32NativeMethods.ShowWindowAsync(hwnd, command);
    public int GetDisabled(nint hwnd, out int disabled) =>
        DwmNativeMethods.DwmGetWindowAttribute(hwnd, Attribute, out disabled, sizeof(int));
    public int SetDisabled(nint hwnd, int disabled) =>
        DwmNativeMethods.DwmSetWindowAttribute(hwnd, Attribute, ref disabled, sizeof(int));
    public int NextFrame() => DwmNativeMethods.DwmFlush();
    public void WaitForResponse(nint hwnd, uint timeoutMs)
    {
        const uint block = 1, abortIfHung = 2, errorOnExit = 32;
        User32NativeMethods.SendMessageTimeout(hwnd, 0 /* WM_NULL */, 0, 0, block | abortIfHung | errorOnExit, timeoutMs, out _);
    }
}
