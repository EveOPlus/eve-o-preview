using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using static EveOPreview.UI.WorkspaceTheme;

namespace EveOPreview.UI;

public sealed partial class HunterMapView
{
    public const int IconSize = 38;

    private void AlignIcon()
    {
        var (right, bottom) = _host.IconCorner;
        _icon.HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        _icon.VerticalAlignment = bottom ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        _header.Margin = right ? new(10, 0, IconSize, 0) : new(IconSize, 0, 5, 0);
        Grid.SetRow(_header, bottom ? 3 : 0);
        Grid.SetRow(_footer, bottom ? 0 : 3);
        _grip.Cursor = new(bottom ? StandardCursorType.TopRightCorner : StandardCursorType.BottomRightCorner);
        _grip.RenderTransform = bottom ? new ScaleTransform(1, -1) : null;
    }

    private Button CreateIcon()
    {
        var icon = Action("", "hunter-icon", () => _host.SetCollapsed(!_host.IsCollapsed));
        icon.Width = icon.Height = IconSize - 2;
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Padding = new(0);
        icon.Background = Brushes.Transparent;
        icon.Cursor = new(StandardCursorType.Hand);
        icon.Content = new Avalonia.Controls.Shapes.Path
        {
            Width = 22, Height = 22,
            Data = Geometry.Parse("M11 3a8 8 0 100 16a8 8 0 100-16 M11 0v6 M11 16v6 M0 11h6 M16 11h6 M11 9.5a1.5 1.5 0 100 3a1.5 1.5 0 100-3"),
            Stroke = Brush(Teal), StrokeThickness = 1.6, StrokeLineCap = PenLineCap.Round
        };
        Help(icon, "Collapse to icon");

        // In icon mode the whole client area doubles as a drag handle. Measure
        // movement in screen pixels so moving the window cannot feed back into it.
        IPointer? pointer = null;
        PixelPoint start = default, origin = default;
        double threshold = 0;
        bool moved = false;
        icon.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!_host.IsCollapsed || Window() is not { } window) return;
            var properties = e.GetCurrentPoint(icon).Properties;
            if (properties.IsRightButtonPressed)
            {
                ShowMenu(icon, [Item(L("Show map"), _host.Open), PinItem(), Item(L("Close map"), _host.Close)]);
                e.Handled = true;
                return;
            }
            if (!properties.IsLeftButtonPressed) return;
            start = icon.PointToScreen(e.GetPosition(icon));
            origin = window.Position;
            threshold = 4 * window.RenderScaling;
            moved = false;
            pointer = e.Pointer;
            pointer.Capture(icon);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        icon.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (pointer != e.Pointer || Window() is not { } window || !_host.IsCollapsed) return;
            var point = icon.PointToScreen(e.GetPosition(icon));
            int dx = point.X - start.X, dy = point.Y - start.Y;
            if (!moved && dx * dx + dy * dy < threshold * threshold) return;
            moved = true;
            var position = new PixelPoint(origin.X + dx, origin.Y + dy);
            if (window.Screens.ScreenFromPoint(point) is { } screen)
            {
                var bounds = screen.WorkingArea;
                int size = (int)Math.Ceiling(IconSize * screen.Scaling);
                position = new(Math.Clamp(position.X, bounds.X, Math.Max(bounds.X, bounds.Right - size)),
                    Math.Clamp(position.Y, bounds.Y, Math.Max(bounds.Y, bounds.Bottom - size)));
            }
            window.Position = position;
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        icon.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (pointer != e.Pointer || e.InitialPressMouseButton != MouseButton.Left) return;
            pointer = null;
            e.Pointer.Capture(null);
            e.Handled = true;
            if (!moved) _host.SetCollapsed(false);
        }, RoutingStrategies.Tunnel);
        icon.PointerCaptureLost += (_, _) => pointer = null;
        return icon;
    }

    private MenuItem PinItem() => Item(L(Settings.Topmost ? "Unpin from top" : "Keep on top"),
        () => Save(Settings with { Topmost = !Settings.Topmost }), "hunter-pin");
}
