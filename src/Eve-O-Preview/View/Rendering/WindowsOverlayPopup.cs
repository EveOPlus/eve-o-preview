using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using static EveOPreview.Services.InteropConstants;
using static EveOPreview.Services.Interop.User32NativeMethods;

namespace EveOPreview.View.Rendering;

/// <summary>One owned popup on the image window's UI thread. No second dispatcher or framework surface.</summary>
internal sealed class WindowsOverlayPopup : IDisposable
{
    private const string ClassName = "EveOPreview.Overlay";
    private const uint WS_EX_NOREDIRECTIONBITMAP = 0x00200000, SWP_FRAMECHANGED = 0x0020;
    private const uint NoActivate = SWP_NOACTIVATE | SWP_NOOWNERZORDER;
    private static readonly WindowProcedure Procedure = WindowProc;
    private static readonly nint Module = GetModuleHandle(null);
    [ThreadStatic] private static Dictionary<nint, WindowsOverlayPopup> _windows;
    private readonly Action _destroying;

    static WindowsOverlayPopup()
    {
        // Register once for the lifetime of this process. The static field roots
        // the callback, including during creation and owner-driven destruction.
        var definition = new WindowClass { Procedure = Procedure, Instance = Module, Name = ClassName };
        Check(RegisterClass(ref definition) != 0);
    }

    internal WindowsOverlayPopup(nint owner, Action destroying)
    {
        if (owner == 0 || GetWindowThreadProcessId(owner, out _) != GetCurrentThreadId())
            throw new InvalidOperationException("A preview window on the current UI thread is required.");
        _destroying = destroying;
        const uint styles = WS_EX_NOREDIRECTIONBITMAP | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT;
        Handle = CreateWindowEx(styles, ClassName, "EVE-O Preview overlay", WS_POPUP,
            0, 0, 1, 1, owner, 0, Module, 0);
        Check(Handle != 0);
        (_windows ??= new()).Add(Handle, this);
    }

    internal nint Handle { get; private set; }

    private static nint WindowProc(nint hwnd, uint message, nint wParam, nint lParam)
    {
        switch (message)
        {
            case 0x0084: return -1; // WM_NCHITTEST -> HTTRANSPARENT (same-thread image)
            case 0x0021: return 3;  // WM_MOUSEACTIVATE -> MA_NOACTIVATE
            case 0x0014: return 1;  // WM_ERASEBKGND
            case 0x0010: return 0;  // Only the paired owner closes this surface.
            case 0x0002: // WM_DESTROY, while the HWND is still valid
                if (_windows != null && _windows.Remove(hwnd, out var popup))
                {
                    try { popup._destroying(); }
                    catch (Exception ex) { Serilog.Log.Error(ex, "Failed to release overlay graphics"); }
                    finally { popup.Handle = 0; }
                }
                break;
        }
        return DefWindowProc(hwnd, message, wParam, lParam);
    }

    internal void EnableLayeredPresentation()
    {
        // Clearing NOREDIRECTIONBITMAP during recovery can make UpdateLayeredWindow
        // fail with ERROR_INVALID_PARAMETER. Never use SetLayeredWindowAttributes here.
        uint styles = (uint)GetWindowLong(Handle, GWL_EXSTYLE);
        Check(SetWindowLong(Handle, GWL_EXSTYLE, styles | WS_EX_LAYERED) != 0);
        Check(SetWindowPos(Handle, 0, 0, 0, 0, 0, NoActivate | SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_FRAMECHANGED));
    }

    internal bool Topmost
    {
        get => (GetWindowLong(Handle, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;
        set
        {
            if (value != Topmost)
                Check(SetWindowPos(Handle, value ? HWND_TOPMOST : -2, 0, 0, 0, 0, NoActivate | SWP_NOMOVE | SWP_NOSIZE));
        }
    }

    internal void SetBounds(Rectangle bounds)
    {
        if (GetWindowRect(Handle, out var rect) != 0 && rect.Left == bounds.Left && rect.Top == bounds.Top
            && rect.Right == bounds.Right && rect.Bottom == bounds.Bottom) return;
        Check(SetWindowPos(Handle, 0, bounds.X, bounds.Y, bounds.Width, bounds.Height, NoActivate | SWP_NOZORDER));
    }

    internal void Show() => ShowWindow(Handle, 8); // SW_SHOWNA
    internal void Hide() => ShowWindow(Handle, 0);
    public void Dispose()
    {
        if (Handle != 0) Check(DestroyWindow(Handle));
    }

    internal static void Check(bool success)
    {
        if (!success) throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    private delegate nint WindowProcedure(nint hwnd, uint message, nint wParam, nint lParam);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public uint Style;
        public WindowProcedure Procedure;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public string Menu, Name;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandle(string module);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClass(ref WindowClass definition);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint CreateWindowEx(uint extendedStyle, string name, string title, uint style, int x, int y, int width, int height, nint owner, nint menu, nint instance, nint parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint DefWindowProc(nint hwnd, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern int SetWindowLong(nint hwnd, int index, uint value);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool DestroyWindow(nint hwnd);
}
