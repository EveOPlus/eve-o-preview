using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using EveOPreview.Preview;
using static EveOPreview.View.Rendering.WindowsOverlayPopup;

namespace EveOPreview.View.Rendering;

/// <summary>
/// Software presentation on the original popup. The premultiplied DIB is both
/// GDI+'s backing store and the source for UpdateLayeredWindow. No pixel copy,
/// recording of the image window or animation timer is involved.
/// </summary>
internal sealed class CompatibilityOverlayRenderer : IOverlayRenderer
{
    private readonly WindowsOverlayPopup _popup;
    private PreviewSize _size;
    private Point _location;
    private OverlayScene _scene = new();
    private double _opacity = 1;
    private bool _visible, _disposed, _dirty = true, _presentPending;
    private Rectangle _viewport;
    private nint _dc, _dib, _previous;

    internal Bitmap Buffer { get; private set; }
    internal long BufferAllocationCount { get; private set; }
    internal long PresentCount { get; private set; }

    internal CompatibilityOverlayRenderer(WindowsOverlayPopup popup)
    {
        _popup = popup;
        popup.EnableLayeredPresentation();
    }

    public OverlayCapabilities Capabilities => OverlayCapabilities.Title | OverlayCapabilities.CycleMarker | OverlayCapabilities.Stats;

    // A 25x zoom can be vastly larger than the desktop. Retain ordinary windows
    // in full so dragging is a move, then clip oversized ones in screen pixels.
    // Layout and the tint inset still use the complete image-client rectangle.
    private const int FullBufferPixels = 16 * 1024 * 1024;
    private static Rectangle VirtualScreen => new(GetSystemMetrics(76), GetSystemMetrics(77),
        GetSystemMetrics(78), GetSystemMetrics(79));
    internal static long MaxBufferPixels => Math.Max(FullBufferPixels, (long)VirtualScreen.Width * VirtualScreen.Height);

    public void Resize(PreviewSize size) => SetBounds(_location, size);
    internal void SetBounds(Point location, PreviewSize size)
    {
        _dirty |= size != _size;
        _size = size;
        _location = location;
        Present();
    }

    public void SetScene(OverlayScene scene)
    {
        if (_scene == scene) return;
        _scene = scene;
        _dirty = true;
        Present();
    }

    public void SetOpacity(double opacity)
    {
        if (_opacity == opacity) return;
        _opacity = opacity;
        _presentPending = true;
        Present();
    }

    public void SetVisible(bool visible)
    {
        _visible = visible;
        if (visible) Present();
    }
    public void ShowAlert(PreviewAlert alert) { } // Synthetic animations require native composition.
    public void ClearAlerts() { }

    private void Present()
    {
        if (_disposed || !_visible || _size.Width <= 0 || _size.Height <= 0) return;
        var bounds = new Rectangle(_location, new Size(_size.Width, _size.Height));
        if ((long)_size.Width * _size.Height > FullBufferPixels)
        {
            bounds.Intersect(VirtualScreen);
            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                // Keep the popup offscreen with no large backing allocation.
                _popup.SetBounds(new Rectangle(_location, new Size(1, 1)));
                ReleaseBuffer();
                _dirty = true;
                return;
            }
        }
        var viewport = new Rectangle(Point.Subtract(bounds.Location, new Size(_location)), bounds.Size);
        if (viewport != _viewport || Buffer == null) _dirty = true;
        if (!_dirty && !_presentPending)
        {
            _popup.SetBounds(bounds);
            return;
        }

        if (Buffer?.Size != bounds.Size)
        {
            ReleaseBuffer();
            AllocateBuffer(bounds.Size);
        }
        if (_dirty)
        {
            using var graphics = Graphics.FromImage(Buffer);
            graphics.Clear(Color.Transparent);
            graphics.TranslateTransform(-viewport.X, -viewport.Y);
            if (_scene.DamageTint is uint tint)
            {
                var area = _scene.AlertBounds ?? new PreviewRect(0, 0, _size.Width, _size.Height);
                int alpha = (int)Math.Round((tint >> 24) * _scene.DamageFlashIntensity);
                using var brush = new SolidBrush(Color.FromArgb(alpha, Color.FromArgb(unchecked((int)tint))));
                graphics.FillRectangle(brush, area.X, area.Y, area.Width, area.Height);
            }
            OverlaySceneRasterizer.Draw(graphics, _scene, _size);
        }

        // BLENDFUNCTION: AC_SRC_OVER, flags 0, SourceConstantAlpha, AC_SRC_ALPHA.
        uint blend = 0x01000000 | ((uint)Math.Round(255 * _opacity) << 16);
        Check(UpdateLayeredWindow(_popup.Handle, 0, bounds.Location, bounds.Size, _dc, Point.Empty, 0, blend, 2));
        _viewport = viewport;
        _dirty = _presentPending = false;
        PresentCount++;
    }

    private void AllocateBuffer(Size size)
    {
        var header = new BitmapInfo
        {
            Size = Marshal.SizeOf<BitmapInfo>(), Width = size.Width, Height = -size.Height, Planes = 1, Bits = 32
        };
        try
        {
            _dc = CreateCompatibleDC(0);
            Check(_dc != 0);
            _dib = CreateDIBSection(_dc, ref header, 0, out var pixels, 0, 0);
            Check(_dib != 0 && pixels != 0);
            _previous = SelectObject(_dc, _dib);
            Check(_previous != 0);
            Buffer = new Bitmap(size.Width, size.Height, checked(size.Width * 4), PixelFormat.Format32bppPArgb, pixels);
            BufferAllocationCount++;
        }
        catch
        {
            ReleaseBuffer();
            throw;
        }
    }

    private void ReleaseBuffer()
    {
        Buffer?.Dispose();
        Buffer = null;
        if (_previous != 0) SelectObject(_dc, _previous);
        if (_dc != 0) DeleteDC(_dc);
        if (_dib != 0) DeleteObject(_dib);
        _previous = _dc = _dib = 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseBuffer();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public int Size, Width, Height;
        public ushort Planes, Bits;
        public uint Compression, ImageSize;
        public int XPelsPerMeter, YPelsPerMeter;
        public uint ColorsUsed, ColorsImportant;
    }

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern nint CreateDIBSection(nint dc, ref BitmapInfo info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool UpdateLayeredWindow(nint hwnd, nint target, in Point destination, in Size size, nint source, in Point origin, uint key, in uint blend, uint flags);
}
