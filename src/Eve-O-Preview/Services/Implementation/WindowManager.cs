//Eve-O Preview Plus is a program designed to deliver quality of life tooling. Primarily but not limited to enabling rapid window foreground and focus changes for the online game Eve Online.
//Copyright (C) 2026  Aura Asuna
//
//This program is free software: you can redistribute it and/or modify
//it under the terms of the GNU General Public License as published by
//the Free Software Foundation, either version 3 of the License, or
//(at your option) any later version.
//
//This program is distributed in the hope that it will be useful,
//but WITHOUT ANY WARRANTY; without even the implied warranty of
//MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
//GNU General Public License for more details.
//
//You should have received a copy of the GNU General Public License
//along with this program.  If not, see <https://www.gnu.org/licenses/>.

using EveOPreview.Configuration;
using EveOPreview.Services.Interface;
using EveOPreview.Services.Interop;
using System;
using System.Drawing;
using System.Net;
using System.Runtime.InteropServices;
using EveOPreview.Helper;
using Avalonia.Threading;
using System.Collections.Generic;
using System.Diagnostics;
using Serilog;

namespace EveOPreview.Services.Implementation
{
    public class WindowManager : IWindowManager, IDisposable
    {
        private readonly IHookService _hookService;
        private readonly ILogger _logger;
        private readonly IProcessMonitor _processMonitor;
        private readonly ClientWindowTransitions _transitions;
        private readonly IThumbnailConfiguration _configuration;
        private readonly Dictionary<nint, RestoreWatch> _restores = new();
        private RestoreWatch _pendingFocus;
        private nint _lastRequest;

        #region Private constants
        private const int WINDOW_SIZE_THRESHOLD = 300;
        #endregion
        
        public WindowManager(IHookService hookService, ILogger logger) : this(hookService, logger, null) { }

        public WindowManager(IHookService hookService, ILogger logger, IProcessMonitor processMonitor)
            : this(hookService, logger, processMonitor, null) { }

        public WindowManager(IHookService hookService, ILogger logger, IProcessMonitor processMonitor, IThumbnailConfiguration configuration)
        {
            _hookService = hookService;
            _logger = logger;
            _processMonitor = processMonitor;
            _configuration = configuration;
            _transitions = new ClientWindowTransitions(logger, new ClientWindowApi(), WatchQueuedReversal);

            // Composition is always enabled for Windows 8+
            this.IsCompositionEnabled = 
                ((Environment.OSVersion.Version.Major == 6) && (Environment.OSVersion.Version.Minor >= 2)) // Win 8 and Win 8.1
                || (Environment.OSVersion.Version.Major >= 10) // Win 10
                || DwmNativeMethods.DwmIsCompositionEnabled(); // In case of Win 7 an API call is requiredWin 7
            
            _logger.Information("WindowManager initialized: CompositionEnabled={IsCompositionEnabled}, OS={OSVersion}", 
                this.IsCompositionEnabled, Environment.OSVersion.VersionString);
        }

        public bool IsCompositionEnabled { get; }
        
        /// <summary>
        /// Track the state if the manager is part way through switching a client at the moment.
        /// </summary>
        public bool IsCurrentlySwitching { get; set; } = false;

        public IntPtr GetForegroundWindowHandle()
        {
            var handle = User32NativeMethods.GetForegroundWindow();
            _logger.Verbose("WindowManager.GetForegroundWindowHandle: Result=0x{Handle:X}", handle);
            return handle;
        }

        public void MakeApiCallsToSetForegroundAndFocus(IntPtr handle)
        {
            _logger.Verbose("WindowManager.MakeApiCallsToSetForegroundAndFocus: Setting foreground and focus for 0x{Handle:X}", handle);
            ActivationTrace.Current?.Record("ForegroundCall", handle);
            bool success = User32NativeMethods.SetForegroundWindow(handle);
            ActivationTrace.Current?.Record("ForegroundReturn", handle, success ? 1 : 0);
            ActivationTrace.Current?.Record("FocusCall", handle);
            User32NativeMethods.SetFocus(handle);
            ActivationTrace.Current?.Record("FocusReturn", handle);

            if (!success)
            {
                _logger.Verbose("WindowManager.MakeApiCallsToSetForegroundAndFocus: SetForegroundWindow failed, using SwitchToThisWindow");
                ActivationTrace.Current?.Record("SwitchCall", handle);
                User32NativeMethods.SwitchToThisWindow(handle, false);
                ActivationTrace.Current?.Record("SwitchReturn", handle);
            }
        }

        public void ActivateWindow(IntPtr handle)
        {
            var prior = _lastRequest;
            _lastRequest = handle;
            _pendingFocus = null;
            if (handle == IntPtr.Zero || !User32NativeMethods.IsWindow(handle))
            {
                _logger.Debug("Skipping unavailable client HWND {Handle}", handle);
                return;
            }
            _logger.Verbose("WindowManager.ActivateWindow: Activating window 0x{Handle:X}", handle);

            var client = _processMonitor?.LookupCachedProcessByWindowHandle(handle);
            if (client?.IsEveClient == true)
            {
                ActivationTrace.Current?.Record("Wake", handle);
                _ = _hookService.TellEveClientFocusIsComingAsync(handle);
            }

            try
            {
                IsCurrentlySwitching = true;
                _transitions.Restore(handle, client, _configuration?.MinimizeInactiveClients == true);
                if (_restores.TryGetValue(handle, out var watch))
                {
                    // Retain the operation until it drains, but only the most
                    // recent selection may use it (including B -> C -> B).
                    watch.Origin = User32NativeMethods.GetForegroundWindow();
                    if (watch.Origin == 0) watch.Origin = prior;
                    watch.Trace = ActivationTrace.Current;
                    watch.Sequence = watch.Trace?.CurrentSequence ?? 0;
                    _pendingFocus = watch;
                }
                else MakeApiCallsToSetForegroundAndFocus(handle);
                
                _logger.Verbose("WindowManager.ActivateWindow: Activation requested for 0x{Handle:X}; current foreground=0x{Foreground:X}", handle, User32NativeMethods.GetForegroundWindow());
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "WindowManager.ActivateWindow: Error activating window 0x{Handle:X}", handle);
            }
            finally
            {
                IsCurrentlySwitching = false;
            }
        }

        // If the old minimize has not run, Windows can accept foreground now
        // and then clear keyboard focus as that minimize drains. Only this
        // reversal needs a one-shot handoff on the actual restore event.
        private sealed class RestoreWatch
        {
            public readonly long Started = Stopwatch.GetTimestamp();
            public readonly DispatcherTimer Deadline = new() { Interval = TimeSpan.FromMilliseconds(ClientWindowTransitions.TimeoutMs) };
            public ForegroundWindowObserver Observer;
            public nint Origin;
            public ActivationTrace Trace;
            public int Sequence;
        }

        private Action WatchQueuedReversal(nint hwnd, uint process, uint thread)
        {
            var watch = new RestoreWatch();
            try
            {
                watch.Observer = ForegroundWindowObserver.OnRestore(window =>
                {
                    if (window == hwnd)
                        Dispatcher.UIThread.Post(Complete, DispatcherPriority.Send);
                }, _logger, process, thread);
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                _logger.Warning(ex, "Restore notification unavailable, requesting foreground immediately");
                return null;
            }
            _restores.Add(hwnd, watch);
            watch.Deadline.Tick += (_, _) => Cancel();
            watch.Deadline.Start();
            return Cancel;

            void Cancel()
            {
                if (_restores.GetValueOrDefault(hwnd) == watch) ForgetRestore(hwnd);
            }

            void Complete()
            {
                if (_restores.GetValueOrDefault(hwnd) != watch) return;
                bool selected = _pendingFocus == watch;
                ForgetRestore(hwnd);
                if (User32NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid) != thread || pid != process) return;
                _transitions.Restored(hwnd);
                nint foreground = User32NativeMethods.GetForegroundWindow();
                if (!selected || watch.Origin == 0 || Stopwatch.GetElapsedTime(watch.Started).TotalMilliseconds >= ClientWindowTransitions.TimeoutMs ||
                    User32NativeMethods.IsIconic(hwnd) || (foreground != watch.Origin && foreground != hwnd)) return;
                using var scope = watch.Trace != null && watch.Trace == ActivationTrace.Current
                    ? ActivationTrace.Enter("ReversalReady", hwnd, watch.Sequence) : default;
                MakeApiCallsToSetForegroundAndFocus(hwnd);
            }
        }

        public void CancelPendingFocus()
        {
            _pendingFocus = null;
            _lastRequest = 0;
        }

        private void ForgetRestore(nint hwnd)
        {
            if (!_restores.Remove(hwnd, out var watch)) return;
            if (_pendingFocus == watch) CancelPendingFocus();
            watch.Deadline.Stop();
            watch.Observer.Dispose();
        }

        public void MinimizeWindow(IntPtr handle, bool enableAnimation)
        {
            ForgetRestore(handle);
            _logger.Verbose("WindowManager.MinimizeWindow: Minimizing 0x{Handle:X}, Animation={EnableAnimation}", handle, enableAnimation);
            
            if (enableAnimation)
            {
                _transitions.Forget(handle);
                _logger.Verbose("WindowManager.MinimizeWindow: Using animated minimize");
                User32NativeMethods.PostMessage(handle, InteropConstants.WM_SYSCOMMAND, new IntPtr(InteropConstants.SC_MINIMIZE), IntPtr.Zero);
            }
            else
            {
                var client = _processMonitor?.LookupCachedProcessByWindowHandle(handle);
                if (_processMonitor == null || client != null)
                    _transitions.Minimize(handle, client);
            }
        }

        internal void ForgetClient(IntPtr handle)
        {
            ForgetRestore(handle);
            _transitions.Forget(handle);
        }
        internal void ResetTransitions()
        {
            CancelPendingFocus();
            foreach (var hwnd in new List<nint>(_restores.Keys)) ForgetRestore(hwnd);
            _transitions.Reset();
        }
        public void Dispose() => ResetTransitions();

        public void MoveWindow(IntPtr handle, int left, int top, int width, int height)
        {
            _logger.Verbose("WindowManager.MoveWindow: Moving 0x{Handle:X} to ({Left},{Top}) size {Width}x{Height}", handle, left, top, width, height);
            User32NativeMethods.MoveWindow(handle, left, top, width, height, true);
        }

        public void MaximizeWindow(IntPtr handle)
        {
            _logger.Verbose("WindowManager.MaximizeWindow: Maximizing 0x{Handle:X}", handle);
            User32NativeMethods.ShowWindowAsync(handle, InteropConstants.SW_SHOWMAXIMIZED);
        }

        public void ApplyClientLayout(IntPtr handle, ClientLayout layout)
        {
            if (layout.Width > 0 && layout.Height > 0)
                PositionClientForLayout(handle, layout);
            // Older profiles with only a maximized flag use the current monitor.
            if (layout.IsMaximized) MaximizeWindow(handle);
        }

        private static void PositionClientForLayout(IntPtr handle, ClientLayout layout)
        {
            int x = layout.X, y = layout.Y, width = layout.Width, height = layout.Height;
            var placement = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
            if (!User32NativeMethods.GetWindowPlacement(handle, ref placement)) return;
            if (layout.IsMaximized)
            {
                // Profiles store the full maximized GetWindowRect. Use it to
                // identify the display, keeping the client's normal restore size.
                var saved = new RECT(x, y, x + width, y + height);
                var target = User32NativeMethods.MonitorFromRect(ref saved, User32NativeMethods.MONITOR_DEFAULTTONEAREST);
                if (target == User32NativeMethods.MonitorFromWindow(handle, User32NativeMethods.MONITOR_DEFAULTTONEAREST)) return;
                var monitor = new User32NativeMethods.MonitorInfo { Size = Marshal.SizeOf<User32NativeMethods.MonitorInfo>() };
                if (!User32NativeMethods.GetMonitorInfo(target, ref monitor)) return;
                width = placement.rcNormalPosition.Right - placement.rcNormalPosition.Left;
                height = placement.rcNormalPosition.Bottom - placement.rcNormalPosition.Top;
                if (width <= 0 || height <= 0) return;
                // Only dimensions come from WINDOWPLACEMENT. The target work
                // area's origin is already in SetWindowPos screen coordinates.
                x = monitor.WorkArea.Left + Math.Max(0, (monitor.WorkArea.Right - monitor.WorkArea.Left - width) / 2);
                y = monitor.WorkArea.Top + Math.Max(0, (monitor.WorkArea.Bottom - monitor.WorkArea.Top - height) / 2);
            }
            if (placement.showCmd is WINDOWPLACEMENT.SW_SHOWMAXIMIZED or WINDOWPLACEMENT.SW_SHOWMINIMIZED)
            {
                placement.flags = WINDOWPLACEMENT.WPF_ASYNCWINDOWPLACEMENT;
                placement.showCmd = WINDOWPLACEMENT.SW_SHOWNOACTIVATE;
                if (!User32NativeMethods.SetWindowPlacement(handle, ref placement)) return;
            }
            const uint flags = InteropConstants.SWP_NOACTIVATE | InteropConstants.SWP_NOZORDER
                | InteropConstants.SWP_ASYNCWINDOWPOS;
            User32NativeMethods.SetWindowPos(handle, IntPtr.Zero, x, y, width, height, flags);
        }

        public (int Left, int Top, int Right, int Bottom) GetWindowPosition(IntPtr handle)
        {
            User32NativeMethods.GetWindowRect(handle, out RECT windowRectangle);
            _logger.Verbose("WindowManager.GetWindowPosition: Handle=0x{Handle:X} Position=({Left},{Top},{Right},{Bottom})", 
                handle, windowRectangle.Left, windowRectangle.Top, windowRectangle.Right, windowRectangle.Bottom);

            return (windowRectangle.Left, windowRectangle.Top, windowRectangle.Right, windowRectangle.Bottom);
        }

        public bool IsWindowMaximized(IntPtr handle)
        {
            bool result = User32NativeMethods.IsZoomed(handle);
            _logger.Verbose("WindowManager.IsWindowMaximized: Handle=0x{Handle:X} Result={IsMaximized}", handle, result);
            return result;
        }

        public bool IsWindowMinimized(IntPtr handle)
        {
            bool result = User32NativeMethods.IsIconic(handle);
            _logger.Verbose("WindowManager.IsWindowMinimized: Handle=0x{Handle:X} Result={IsMinimized}", handle, result);
            return result;
        }

        public IDwmThumbnail GetLiveThumbnail(IntPtr destination, IntPtr source)
        {
            _logger.Verbose("WindowManager.GetLiveThumbnail: Creating live thumbnail. Destination=0x{Destination:X}, Source=0x{Source:X}", destination, source);
            IDwmThumbnail thumbnail = new DwmThumbnail(this, _logger);
            thumbnail.Register(destination, source);

            return thumbnail;
        }

        public Image GetStaticThumbnail(IntPtr source)
        {
            _logger.Verbose("WindowManager.GetStaticThumbnail: Capturing static thumbnail for 0x{Handle:X}", source);
            
            if (source == IntPtr.Zero || !User32NativeMethods.IsWindow(source)
                || User32NativeMethods.IsIconic(source)
                || !User32NativeMethods.GetClientRect(source, out RECT windowRect)) return null;

            var width = windowRect.Right - windowRect.Left;
            var height = windowRect.Bottom - windowRect.Top;

            _logger.Verbose("WindowManager.GetStaticThumbnail: Window size {Width}x{Height}", width, height);

            // Check if there is anything to make thumbnail of
            if ((width < WINDOW_SIZE_THRESHOLD) || (height < WINDOW_SIZE_THRESHOLD))
            {
                _logger.Verbose("WindowManager.GetStaticThumbnail: Window too small for thumbnail (threshold={Threshold})", WINDOW_SIZE_THRESHOLD);
                return null;
            }

            // GetDC/BitBlt reads a display surface. With some GPU presentation modes it
            // can contain the monitor or occluding windows, even with the correct HWND.
            // Ask the window to render into a fresh memory bitmap instead. Never fall
            // back to screen pixels when a client cannot supply an image.
            var rendered = CaptureWindowBitmap(source, width, height,
                User32NativeMethods.PW_CLIENTONLY | User32NativeMethods.PW_RENDERFULLCONTENT);
            if (rendered != null)
            {
                // DWM cannot supply a surface on some desktops. A traditional WM_PRINTCLIENT
                // request is still window-only and supports ordinary GDI clients there.
                if (HasCapturedPixels(rendered)) return rendered;
                rendered.Dispose();
            }
            rendered = CaptureWindowBitmap(source, width, height, User32NativeMethods.PW_CLIENTONLY);
            if (rendered == null || HasCapturedPixels(rendered)) return rendered;
            rendered.Dispose();
            return null;
        }

        private static bool HasCapturedPixels(Bitmap bitmap)
        {
            for (int y = 0; y < bitmap.Height; y += Math.Max(1, bitmap.Height / 24))
                for (int x = 0; x < bitmap.Width; x += Math.Max(1, bitmap.Width / 32))
                    if ((bitmap.GetPixel(x, y).ToArgb() & 0xffffff) != 0) return true;
            return false;
        }

        private static Bitmap CaptureWindowBitmap(IntPtr source, int width, int height, uint flags)
        {
            var bitmap = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            bool keep = false;
            try
            {
                using (var graphics = Graphics.FromImage(bitmap))
                {
                    graphics.Clear(Color.Black);
                    var destinationDc = graphics.GetHdc();
                    try
                    {
                        if (!User32NativeMethods.PrintWindow(source, destinationDc, flags)) return null;
                    }
                    finally { graphics.ReleaseHdc(destinationDc); }
                }
                keep = true;
                return bitmap;
            }
            finally { if (!keep) bitmap.Dispose(); }
        }

        public void PredictUpcomingClient(IntPtr upcomingHandle)
        {
            if (upcomingHandle == IntPtr.Zero)
            {
                _logger.Verbose("WindowManager.PredictUpcomingClient: Handle is null, skipping prediction");
                return;
            }

            _logger.Verbose("WindowManager.PredictUpcomingClient: Predicting upcoming client 0x{Handle:X}", upcomingHandle);
            if (_processMonitor?.LookupCachedProcessByWindowHandle(upcomingHandle)?.IsEveClient == true)
            {
                ActivationTrace.Current?.Record("Predict", upcomingHandle);
                _ = _hookService.TellEveClientFocusIsMaybeComingSoonAsync(upcomingHandle);
            }
        }
    }
}
