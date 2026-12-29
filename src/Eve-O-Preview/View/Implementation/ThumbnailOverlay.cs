using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using EveOPreview.Configuration.Implementation;
using EveOPreview.Preview;
using EveOPreview.View.Rendering;

namespace EveOPreview.View;

/// <summary>Owns the Win32 overlay independently of the image window's persistent DWM session.</summary>
public class ThumbnailOverlay : IDisposable
{
    private readonly WindowsOverlayPopup _native;
    private IOverlayRenderer _renderer;
    private OverlayScene _scene = new();
    private Rectangle _bounds = new(0, 0, 1, 1);
    private double _overlayOpacity = 1;
    private bool _rendererStateDirty = true;
    private bool _softwareRetryPending;

    public ThumbnailOverlay(Window owner, OverlayRendererKind rendererKind = OverlayRendererKind.Legacy)
    {
        ArgumentNullException.ThrowIfNull(owner);
        owner.VerifyAccess();
        RendererKind = rendererKind;
        _native = new WindowsOverlayPopup(owner.TryGetPlatformHandle()?.Handle ?? 0, ReleaseGraphics);
    }

    internal event Action<ThumbnailOverlay> Recovered;
    internal OverlayScene Scene => _scene;
    internal IOverlayRenderer Renderer => _renderer;
    public IntPtr Handle => _native.Handle;
    public bool IsHandleCreated => Handle != IntPtr.Zero;
    public bool IsDisposed { get; private set; }
    public bool IsVisible { get; private set; }
    public bool Visible => IsVisible;
    public bool TopMost { get => _native.Topmost; set => _native.Topmost = value; }
    public Point Location { get => _bounds.Location; set => SetBounds(new(value, Size)); }
    public Size Size { get => _bounds.Size; set => SetBounds(new(Location, value)); }
    public Size ClientSize { get => Size; set => Size = value; }
    public Point PointToScreen(Point point) => Point.Add(point, new Size(Location));
    public Point PointToClient(Point point) => Point.Subtract(point, new Size(Location));
    public OverlayRendererKind RendererKind { get; private set; }
    public OverlayCapabilities GraphicsCapabilities => _renderer?.Capabilities ?? (OverlayCapabilities.Title | OverlayCapabilities.CycleMarker);

    public double Opacity
    {
        get => _overlayOpacity;
        set
        {
            double opacity = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 1;
            if (_overlayOpacity == opacity) return;
            _overlayOpacity = opacity;
            if (!IsVisible) _rendererStateDirty = true;
            else Render(r => r.SetOpacity(_overlayOpacity));
        }
    }

    public void Show()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        bool opening = !IsVisible;
        IsVisible = true;
        if (_renderer == null)
        {
            if (RendererKind == OverlayRendererKind.NativeComposition)
            {
                try { _renderer = CreateNativeRenderer(Handle); }
                catch (Exception ex) { UseCompatibilityRenderer(ex); }
            }
            else TryCreateCompatibilityRenderer();
        }
        RestoreGraphicsVisibility();
        if (opening) _native.Show();
    }

    public void Hide()
    {
        if (IsDisposed || !IsVisible) return;
        IsVisible = false;
        _native.Hide();
        Render(r => r.SetVisible(false));
    }

    public void RestoreGraphicsVisibility()
    {
        if (!IsVisible) return;
        if (_rendererStateDirty) ApplyRendererState();
        else Render(r => r.SetVisible(true));
    }

    public void ClearAlerts() => Render(r => r.ClearAlerts());
    public void ShowAlert(PreviewAlert alert)
    {
        if (IsVisible) Render(r => r.ShowAlert(alert.Normalize()));
    }

    protected virtual IOverlayRenderer CreateNativeRenderer(IntPtr handle) => new NativeCompositionOverlayRenderer(handle);
    internal virtual IOverlayRenderer CreateCompatibilityRenderer() => new CompatibilityOverlayRenderer(_native);

    private void TryCreateCompatibilityRenderer()
    {
        try { _renderer = CreateCompatibilityRenderer(); }
        catch (Win32Exception ex) { DeferSoftwarePresentation(ex); }
    }

    private void DeferSoftwarePresentation(Win32Exception ex)
    {
        // Handle a second, transient GDI/window failure without retaining a
        // disposed device or retrying on every scene change. Keep the HWND.
        _renderer?.Dispose();
        _renderer = null;
        _rendererStateDirty = true;
        if (!_softwareRetryPending)
            Serilog.Log.Warning(ex, "Layered preview presentation failed, retrying on maintenance");
        _softwareRetryPending = true;
    }

    private void ApplyRendererState()
    {
        if (_renderer == null || !IsVisible) return;
        _rendererStateDirty = false;
        Render(r =>
        {
            ApplyBounds(r);
            r.SetScene(_scene);
            r.SetOpacity(_overlayOpacity);
            r.SetVisible(true);
        });
        if (_renderer != null) _softwareRetryPending = false;
    }

    private void UseCompatibilityRenderer(Exception ex)
    {
        _renderer?.Dispose();
        _renderer = null;
        RendererKind = OverlayRendererKind.Legacy;
        _rendererStateDirty = true;
        Serilog.Log.Warning(ex, "Native preview overlay unavailable, using compatibility graphics");
        // The owner must inset the image and restore its frame before presenting
        // even one software frame. This can run outside the maintenance tick.
        Recovered?.Invoke(this);
        TryCreateCompatibilityRenderer();
        ApplyRendererState();
    }

    internal void MaintainGraphics()
    {
        if (_softwareRetryPending && IsVisible)
        {
            TryCreateCompatibilityRenderer();
            ApplyRendererState();
            return;
        }
        if (_renderer is not NativeCompositionOverlayRenderer native) return;
        try { native.CheckDeviceHealth(); }
        catch (COMException ex) { UseCompatibilityRenderer(ex); }
    }

    private void Render(Action<IOverlayRenderer> action)
    {
        if (_renderer == null || IsDisposed) return;
        try { action(_renderer); }
        catch (Exception ex) when (RendererKind == OverlayRendererKind.NativeComposition && ex is COMException or Win32Exception)
        {
            UseCompatibilityRenderer(ex);
        }
        catch (Win32Exception ex) when (RendererKind == OverlayRendererKind.Legacy)
        {
            DeferSoftwarePresentation(ex);
        }
    }

    internal void SetBounds(Rectangle bounds)
    {
        _bounds = bounds;
        Refresh();
    }

    public void Refresh()
    {
        if (!IsVisible) _rendererStateDirty = true;
        else Render(ApplyBounds);
    }

    private void ApplyBounds(IOverlayRenderer renderer)
    {
        var size = new PreviewSize(Size.Width, Size.Height);
        if (renderer is CompatibilityOverlayRenderer software)
            software.SetBounds(Location, size);
        else
        {
            _native.SetBounds(_bounds);
            renderer.Resize(size);
        }
    }

    private void SetScene(OverlayScene scene)
    {
        if (_scene == scene) return;
        _scene = scene;
        if (!IsVisible) _rendererStateDirty = true;
        else if (!_rendererStateDirty) Render(r => r.SetScene(scene));
    }

    public void SetOverlayLabel(string label) => SetScene(_scene with { Title = label });
    public void EnableOverlayLabel(bool enable) => SetScene(_scene with { ShowTitle = enable });
    public void SetOverlayFont(FontSettings settings) => SetScene(_scene with
    {
        Font = new OverlayFont(settings.Name, settings.Size, (OverlayFontStyle)settings.Style,
            unchecked((uint)settings.ForeColor.ToArgb()), unchecked((uint)settings.OutlineColor.ToArgb()),
            settings.OutlineWidth, settings.PositionOffsetFromLeft, settings.PositionOffsetFromTop)
    });
    public void SetCycleSkipIndicator(bool skipped, string style, Color color) => SetScene(_scene with
    {
        CycleSkipped = skipped, MarkerStyle = style switch { "Pause" => CycleMarkerStyle.Pause, "Cross" => CycleMarkerStyle.Cross, _ => CycleMarkerStyle.CircleSlash },
        MarkerColor = unchecked((uint)color.ToArgb())
    });
    public void SetStats(IReadOnlyList<OverlayStat> stats, OverlayStatsStyle style = null)
    {
        var next = stats?.Take(8).ToArray() ?? Array.Empty<OverlayStat>(); style ??= _scene.StatsStyle;
        if (!_scene.Stats.SequenceEqual(next) || _scene.StatsStyle != style) SetScene(_scene with { Stats = next, StatsStyle = style });
    }
    public void SetSubtitle(string text, uint color, SubtitlePlacement placement = SubtitlePlacement.Below, float? fontSize = null) =>
        SetScene(_scene with { Subtitle = text, SubtitleColor = color, SubtitlePlacement = placement, SubtitleFontSize = fontSize });
    public void SetTitleColor(uint? color) => SetDamageFlash(color, _scene.DamageTint, _scene.DamageFlashIntensity);
    public void SetTitlePosition(OverlayPosition position) => SetScene(_scene with { TitlePosition = position });
    public void SetDamageFlash(uint? titleColor, uint? tint, double intensity = 1) => SetScene(_scene with
    {
        TitleColor = titleColor, DamageTint = tint, DamageFlashIntensity = double.IsFinite(intensity) ? Math.Clamp(intensity, 0, 1) : 0
    });
    internal void SetAlertBounds(PreviewRect? bounds) => SetScene(_scene with { AlertBounds = bounds });
    internal void SetActiveBorder(OverlayBorder border) => SetScene(_scene with { ActiveBorder = border, AlertBounds = border?.InnerBounds });

    private void ReleaseGraphics()
    {
        if (IsDisposed) return;
        IsDisposed = true;
        IsVisible = false;
        Recovered = null;
        var renderer = _renderer;
        _renderer = null;
        renderer?.Dispose();
    }

    public void Dispose()
    {
        if (IsDisposed) return;
        try { ReleaseGraphics(); }
        finally { _native.Dispose(); }
    }
}
