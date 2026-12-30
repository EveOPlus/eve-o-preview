using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using static EveOPreview.UI.WorkspaceTheme;

namespace EveOPreview.UI;

/// <summary>One drawing surface at every zoom level. No per-system Avalonia controls.</summary>
public sealed class StarChart : Control
{
    private static readonly IBrush Sky = Brush("#080F1E"), Dot = Brush("#647F9E"), High = Brush("#57D9CA"),
        Low = Brush("#FFB970"), Null = Brush("#EC8196"), Text = Brush("#DAE8F8"), Quiet = Brush("#88A1BC"),
        Amber = Brush("#FFCB6C"), Cyan = Brush("#65F4EA"), Blue = Brush("#A6BBFF"), Plate = Brush("#E60B172A");
    private static readonly Pen Gate = new(Brush("#40617F"), 1.15), Faint = new(Brush("#45547598"), .9),
        Bridge = new(Brush("#8A7DC7"), 1.3, DashStyle.Dash), Route = new(Amber, 2.5), Glow = new(Brush("#30FFCB6C"), 8),
        Selected = new(Amber, 1.6), Lead = new(Amber, 1), Hunter = new(Cyan, 1.8), Other = new(Blue, 1.4),
        Axis = new(Brush("#3049648C"), 1);
    private static readonly IBrush Cool = Halo("#7032D7D0"),
        Nebula = Halo("#3528678C"), Dust = Halo("#31483D85");
    private static IBrush Halo(string color)
    {
        var c = Color.Parse(color);
        return new RadialGradientBrush { GradientStops = [new(c, 0), new(Color.FromArgb(0, c.R, c.G, c.B), 1)] };
    }

    // Reuse the gradient stops across frames, including the universe view.
    private static readonly IBrush[] Heat = Enumerable.Range(0, 65).Select(i => HeatBrush(i / 64d)).ToArray();
    private static IBrush HeatBrush(double intensity)
    {
        // Keep low values yellow, then move through orange to red at the peak.
        // Fade the same hue to the edge so the whole halo reads as one value.
        double ramp = Math.Clamp((intensity - .30) / .68, 0, 1);
        byte green = (byte)Math.Round(235 - 211 * ramp);
        Color Tint(int alpha) => Color.FromArgb((byte)Math.Round(alpha * intensity), 255, green, 24);
        return new RadialGradientBrush { GradientStops =
        [
            new(Color.FromArgb((byte)Math.Round(255 * intensity), 255, (byte)(245 - 100 * ramp), 142), 0),
            new(Tint(245), .2),
            new(Tint(142), .48),
            new(Tint(42), .73),
            new(Tint(0), 1)
        ] };
    }

    private readonly StarLayer[] _stars =
    [
        new(512, .04, 355, .48, "#5988AADD"),
        new(228, .12, 170, .68, "#739BBAED"),
        new(731, .25, 64, .93, "#9DB8D7FA")
    ];
    private Vector _lastPan;
    private StarMap? _map;
    private HuntGraph? _graph;
    private HuntGraph.HuntArea _area = new();
    private readonly Dictionary<int, MapPilot[]> _pilots = new();
    private readonly HashSet<int> _leads = new();
    private readonly Dictionary<int, double> _values = new();
    private readonly Dictionary<string, double> _regionPeaks = new(StringComparer.Ordinal);
    private readonly Dictionary<int, Point> _projected = new();
    private readonly List<(MapSystem System, Point Point, int Priority, double? Value)> _visible = new();
    private readonly List<Rect> _occupied = new();
    private readonly List<(Rect Bounds, MapSystem System)> _labelHits = new();
    private readonly Dictionary<(string, IBrush, double, FontWeight), FormattedText> _labels = new();
    private readonly Dictionary<int, Point> _centers = new();
    private readonly List<(string Text, Point Point)> _regions = new();
    private Point _center, _start, _origin;
    private bool _fit = true, _moved;
    private IPointer? _pointer;
    private int[] _route = [];
    private int? _selected, _hover;
    private double _scale = 1;
    private Rect _extent;
    private HunterSettings _settings = new();
    private MapMetric _metric;
    private string _detached = "";
    internal Size HeadingSize { get; set; }
    public event Action<MapSystem?, bool>? Picked;
    public event Action<MapSystem?>? Hovered;
    public event Action? Panned;
    public double ZoomScale => _scale;

    public StarChart()
    {
        ClipToBounds = true;
        Focusable = true;
        Name = "hunter-chart";
        SizeChanged += (_, _) => { if (_fit) Fit(); else InvalidateVisual(); };
        PointerWheelChanged += (_, e) =>
        {
            Zoom(Math.Pow(1.25, Math.Clamp(e.Delta.Y, -4, 4)), e.GetPosition(this));
            e.Handled = true;
        };
        PointerPressed += (_, e) =>
        {
            var point = e.GetCurrentPoint(this);
            if (point.Properties.IsRightButtonPressed)
            {
                Picked?.Invoke(Hit(point.Position), true);
                e.Handled = true;
            }
            else if (point.Properties.IsLeftButtonPressed)
            {
                _start = point.Position;
                _origin = _center;
                _lastPan = default;
                _pointer = e.Pointer;
                _moved = false;
                e.Pointer.Capture(this);
                e.Handled = true;
            }
        };
        PointerMoved += (_, e) =>
        {
            var pos = e.GetPosition(this);
            if (e.Pointer == _pointer)
            {
                var delta = pos - _start;
                if (!_moved && delta.X * delta.X + delta.Y * delta.Y < 16) return;
                if (!_moved) Panned?.Invoke();
                _moved = true;
                _fit = false;
                if (_settings.Parallax)
                    foreach (var layer in _stars) layer.Pan(delta - _lastPan);
                _lastPan = delta;
                _center = _origin - delta / _scale;
                SetHover(null);
                InvalidateVisual();
            }
            else SetHover(Hit(pos));
        };
        PointerReleased += (_, e) =>
        {
            if (e.Pointer != _pointer) return;
            _pointer = null;
            e.Pointer.Capture(null);
            if (!_moved) Picked?.Invoke(Hit(e.GetPosition(this)), false);
            e.Handled = true;
        };
        PointerCaptureLost += (_, _) => _pointer = null;
        PointerExited += (_, _) => SetHover(null);
    }

    private void SetHover(MapSystem? system)
    {
        if (_hover == system?.Id) return;
        _hover = system?.Id;
        Hovered?.Invoke(system);
        InvalidateVisual();
    }

    public void Load(StarMap map, HuntGraph graph, string detached)
    {
        _map = map;
        _graph = graph;
        _detached = detached;
        _values.Clear();
        _regionPeaks.Clear();
        _centers.Clear();
        _regions.Clear();
        _labels.Clear();
        foreach (var s in map.Systems) _centers[s.Id] = new(s.X, s.Y);
        foreach (var region in map.Systems.Where(x => x.Schematic && x.Region.Length > 0).GroupBy(x => x.Region))
            _regions.Add((region.Key.ToUpperInvariant(), new(region.Average(x => x.X), region.Average(x => x.Y))));
        double left = map.Systems.Min(x => x.X), top = map.Systems.Min(x => x.Y);
        _extent = new(left, top, Math.Max(1, map.Systems.Max(x => x.X) - left), Math.Max(1, map.Systems.Max(x => x.Y) - top));
        Fit();
    }

    public void Update(HuntGraph.HuntArea area, IEnumerable<MapPilot> pilots, HunterSettings settings,
        MapActivity activity, DateTimeOffset now, int? selected)
    {
        _area = area;
        _settings = settings;
        _metric = settings.ResolveMetric(activity);
        _selected = selected;
        _route = selected is int id ? area.Route(id) : [];
        _pilots.Clear();
        _leads.Clear();
        if (_graph != null)
            foreach (var group in pilots.Where(x => x.IsRunning).GroupBy(x => _graph.Locate(x)?.Id))
                if (group.Key is int key) _pilots[key] = group.ToArray();
        foreach (var target in area.Targets) _leads.Add(target.System.Id);
        UpdateValues(activity, now);
        SetHover(null);
        InvalidateVisual();
    }

    private void UpdateValues(MapActivity activity, DateTimeOffset now)
    {
        _values.Clear();
        _regionPeaks.Clear();
        if (_map == null || _metric == MapMetric.None) return;

        // Compare against the whole region, including systems outside the viewport
        // or hunt range. Automatic mode only draws values on leads.
        foreach (var system in _map.Systems)
        {
            bool show = _settings.Metric != MapMetric.Automatic || _leads.Contains(system.Id);
            if (!show && !_settings.HeatMap) continue;
            int? distance = _metric == MapMetric.Distance ? _area.Reached.GetValueOrDefault(system.Id)?.Distance : null;
            if (activity.Value(_metric, system, distance, _settings.PositiveDeltaOnly, now) is not double value) continue;
            if (show) _values[system.Id] = value;
            if (!_settings.HeatMap) continue;
            double strength = HeatValue(value);
            if (strength > _regionPeaks.GetValueOrDefault(system.Region)) _regionPeaks[system.Region] = strength;
        }
    }

    // Security starts at -1. Activity and distance start at zero.
    private double HeatValue(double value) => _metric == MapMetric.Security ? value + 1 : value;

    private double FitScale => Math.Min(Math.Max(20, Bounds.Width - 48) / Math.Max(1, _extent.Width),
        Math.Max(20, Bounds.Height - 64) / Math.Max(1, _extent.Height));

    public void Fit()
    {
        _fit = true;
        _center = _extent.Center;
        _scale = Math.Min(FitScale, 24);
        SetHover(null);
        InvalidateVisual();
    }

    public void Center(MapSystem system, bool resetZoom = true)
    {
        _fit = false;
        _center = new(system.X, system.Y);
        if (resetZoom) _scale = Math.Clamp(Math.Min(Bounds.Width, Bounds.Height) / 38, 6, 18);
        SetHover(null);
        InvalidateVisual();
    }

    internal void FocusLead(MapSystem lead)
    {
        Center(lead, resetZoom: false);
        // Keep the closest gates in view at the usual map size.
        double closeUp = Math.Max(22, Math.Min(Bounds.Width, Bounds.Height) / 15);
        if (closeUp > _scale) Zoom(closeUp / _scale);
    }

    public void FocusRoute(int[] route)
    {
        if (route.Length == 0) return;
        var points = route.Select(id => _centers[id]).ToArray();
        double left = points.Min(x => x.X), top = points.Min(x => x.Y);
        double width = points.Max(x => x.X) - left, height = points.Max(x => x.Y) - top;
        _center = new(left + width / 2, top + height / 2);
        _scale = Math.Clamp(Math.Min(Math.Max(60, Bounds.Width - 120) / (width + 8),
            Math.Max(60, Bounds.Height - 110) / (height + 8)), Math.Min(1, FitScale), 14);
        _fit = false;
        InvalidateVisual();
    }

    public void Zoom(double factor, Point? anchor = null)
    {
        var offset = (anchor ?? Midpoint) - Midpoint;
        double scale = Math.Clamp(_scale * factor, Math.Min(FitScale, 1) * .75, 120);
        if (_settings.Parallax)
            foreach (var layer in _stars) layer.Zoom(scale / _scale, offset);
        _center += offset / _scale - offset / scale;
        _scale = scale;
        _fit = false;
        SetHover(null);
        InvalidateVisual();
    }

    private Point Midpoint => new(Bounds.Width * .5, Bounds.Height * .5);
    private Point Screen(Point p) => Midpoint + (p - _center) * _scale;

    private MapSystem? Hit(Point pos)
    {
        foreach (var hit in _labelHits)
            if (hit.Bounds.Contains(pos)) return hit.System;
        double nearest = 11 * 11;
        MapSystem? best = null;
        foreach (var item in _visible)
        {
            var delta = item.Point - pos;
            double distance = delta.X * delta.X + delta.Y * delta.Y;
            if (distance > nearest) continue;
            nearest = distance;
            best = item.System;
        }
        return best;
    }

    public override void Render(DrawingContext context)
    {
        var view = new Rect(Bounds.Size);
        context.FillRectangle(Sky, view);
        context.DrawEllipse(Nebula, null, new Rect(-view.Width * .3, -view.Height * .6, view.Width * 1.6, view.Height * 1.9));
        context.DrawEllipse(Dust, null, new Rect(view.Width * .36, view.Height * .2, view.Width, view.Height * 1.3));
        foreach (var layer in _stars) layer.Draw(context, view);
        for (double x = view.Center.X % 80; x < view.Width; x += 80)
            for (double y = view.Center.Y % 80; y < view.Height; y += 80)
            {
                context.DrawLine(Axis, new(x - 3, y), new(x + 3, y));
                context.DrawLine(Axis, new(x, y - 3), new(x, y + 3));
            }
        if (_map == null || _graph == null) return;

        var edge = view.Inflate(36);
        _visible.Clear();
        _occupied.Clear();
        _labelHits.Clear();
        _occupied.Add(new(8, 8, HeadingSize.Width + 4, HeadingSize.Height + 4));
        _occupied.Add(new(6, view.Height - 42, 102, 38));
        _projected.Clear();
        bool overview = _scale < 1.6;
        bool heat = _settings.HeatMap && _metric != MapMetric.None;
        foreach (var system in _map.Systems)
        {
            var p = Screen(new(system.X, system.Y));
            _projected[system.Id] = p;
            if (!edge.Contains(p)) continue;
            bool lead = _leads.Contains(system.Id);
            int order = system.Id == _hover ? 7 : system.Id == _selected ? 6 :
                _area.Reached.GetValueOrDefault(system.Id)?.Distance == 0 ? 5 :
                _pilots.ContainsKey(system.Id) ? 4 : _route.Contains(system.Id) ? 3 :
                lead ? 2 : _area.Reached.ContainsKey(system.Id) ? 1 : 0;
            _visible.Add((system, p, order, _values.TryGetValue(system.Id, out var value) ? value : null));
        }
        if (heat) DrawHeat(context);
        foreach (var gate in _map.Gates)
        {
            var a = _projected[gate.From];
            var b = _projected[gate.To];
            if (Math.Min(a.X, b.X) > view.Right || Math.Min(a.Y, b.Y) > view.Bottom ||
                Math.Max(a.X, b.X) < 0 || Math.Max(a.Y, b.Y) < 0) continue;
            var pen = overview ? Faint : _graph.Systems[gate.From].Region != _graph.Systems[gate.To].Region
                ? Bridge : _area.Reached.Count == 0 || _area.Reached.ContainsKey(gate.From) || _area.Reached.ContainsKey(gate.To) ? Gate : Faint;
            context.DrawLine(pen, a, b);
        }
        for (int i = 1; i < _route.Length; i++)
        {
            var a = _projected[_route[i - 1]];
            var b = _projected[_route[i]];
            context.DrawLine(Glow, a, b);
            context.DrawLine(Route, a, b);
        }

        _visible.Sort((a, b) => a.Priority != b.Priority ? a.Priority.CompareTo(b.Priority) : a.System.Id.CompareTo(b.System.Id));
        foreach (var (system, p, priority, value) in _visible)
        {
            int id = system.Id;
            bool origin = _area.Reached.GetValueOrDefault(id)?.Distance == 0;
            bool lead = _leads.Contains(id);
            bool crew = _pilots.ContainsKey(id);
            bool special = priority >= 3;
            double size = overview ? Math.Clamp(_scale * 1.4, .85, 2) : Math.Clamp(_scale * .55, 2.3, 4.5);
            if (lead) size = Math.Max(size, 3.4);
            if (special) size = Math.Max(size, 4.6);
            if (origin && (!heat || !value.HasValue)) context.DrawEllipse(Cool, null, p, 26, 26);
            var color = !system.Schematic ? Dot : system.Security >= .5 ? High : system.Security > 0 ? Low : Null;
            if (origin || crew) color = origin ? Cyan : Blue;
            if (id == _selected || _route.Contains(id)) color = Amber;
            if (!overview || special) context.DrawEllipse(Sky, null, p, size + 1.4, size + 1.4);
            context.DrawEllipse(color, null, p, size, size);
            if (lead && !crew) context.DrawEllipse(null, Lead, p, size + 1.4, size + 1.4);
            if (crew)
            {
                context.DrawEllipse(null, origin ? Hunter : Other, p, 8.5, 8.5);
                if (origin)
                {
                    context.DrawLine(Hunter, p - new Vector(0, 13), p - new Vector(0, 6));
                    context.DrawLine(Hunter, p + new Vector(0, 13), p + new Vector(0, 6));
                    context.DrawLine(Hunter, p - new Vector(13, 0), p - new Vector(6, 0));
                    context.DrawLine(Hunter, p + new Vector(13, 0), p + new Vector(6, 0));
                }
            }
            if (id == _selected || id == _hover) context.DrawEllipse(null, Selected, p, 12, 12);
            if (special || !overview && _visible.Count < 105) _occupied.Add(new(p.X - size, p.Y - size, size * 2, size * 2));
        }
        for (int i = _visible.Count - 1; i >= 0; i--)
        {
            var (system, p, priority, value) = _visible[i];
            if (!view.Contains(p) || overview && priority < 3) continue;
            if (priority < 2 && _settings.Labels == MapLabels.LeadsAndPilots ||
                priority == 0 && _settings.Labels == MapLabels.InRange) continue;
            bool crew = _pilots.TryGetValue(system.Id, out var pilots);
            // At regional zoom, reserve names for priority systems. With names off,
            // even the hovered system gets its name only in the hover panel.
            string label = _settings.ShowSystemNames && (_scale >= 5 || priority >= 2) ? system.Name : "";
            if (pilots is { Length: > 1 })
                label = label.Length == 0 ? $"×{pilots.Length}" : $"{label}  ×{pilots.Length}";
            if (!overview && value.HasValue)
            {
                string number = MapActivity.FormatNumber(_metric, value.Value);
                label = label.Length == 0 ? number : $"{label}  {number}";
            }
            if (label.Length == 0) continue;
            var color = system.Id == _selected || priority == 2 ? Amber : crew ? Cyan : priority > 0 ? Text : Quiet;
            Label(context, view, label, p, color, priority >= 3, system);
        }
        if (overview)
        {
            foreach (var region in _regions)
                Label(context, view, region.Text, Screen(region.Point), Quiet, false);
            var detached = _visible.FirstOrDefault(x => !x.System.Schematic);
            if (detached.System != null) Label(context, view, _detached, detached.Point, Text, true);
        }
    }

    private void DrawHeat(DrawingContext context)
    {
        bool security = _metric == MapMetric.Security;
        // Activity peaks should extend beyond the marker at Fit. Security
        // covers every system, so keep its footprint smaller at that density.
        double extent = Math.Clamp(_scale * 3, security ? 5 : 14, 36);
        foreach (var (system, point, _, value) in _visible)
        {
            if (value is not double number) continue;
            double strength = HeatValue(number);
            if (strength <= 0 || !_regionPeaks.TryGetValue(system.Region, out double peak)) continue;
            // The log component keeps busy systems visible beside an outlier.
            // The linear component preserves contrast at the top of the scale.
            double fraction = strength / peak;
            double intensity = security ? fraction : .4 * fraction + .6 * Math.Log(1 + strength) / Math.Log(1 + peak);
            double radius = extent * (.36 + .64 * intensity);
            int index = (int)Math.Round(intensity * (Heat.Length - 1));
            if (index > 0) context.DrawEllipse(Heat[index], null, point, radius, radius);
        }
    }

    // Decorative stars are independent of the route projection and hit testing.
    // Move each repeating layer a fraction of the drag and zoom around the same
    // pointer as the foreground. No animation loop or randomness during rendering.
    private sealed class StarLayer(int seed, double depth, int count, double radius, string color)
    {
        private const double Width = 960, Height = 700;
        private readonly Point[] _points = Seed(seed, count);
        private readonly IBrush _ink = Brush(color);
        private Vector _drift;
        private double _zoom = 1;

        private static Point[] Seed(int seed, int count)
        {
            var random = new Random(seed);
            var points = new Point[count];
            for (int i = 0; i < count; i++) points[i] = new(random.NextDouble() * Width, random.NextDouble() * Height);
            return points;
        }

        public void Pan(Vector delta) => _drift += delta * depth;

        public void Zoom(double factor, Vector anchor)
        {
            double next = Math.Clamp(_zoom * Math.Pow(factor, depth * .65), .65, 1.55);
            _drift = anchor + (_drift - anchor) * (next / _zoom);
            _zoom = next;
        }

        public void Draw(DrawingContext dc, Rect view)
        {
            double width = Width * _zoom, height = Height * _zoom;
            var origin = view.Center + _drift;
            // Wrap whole tiles outside the viewport so stars enter smoothly at the edges.
            double left = (origin.X + 2) % width - 2, top = (origin.Y + 2) % height - 2;
            if (left > -2) left -= width;
            if (top > -2) top -= height;
            int stride = Math.Max(1, (int)Math.Ceiling(view.Width * view.Height / 2200000));
            for (double x = left; x < view.Width + 2; x += width)
                for (double y = top; y < view.Height + 2; y += height)
                    for (int i = 0; i < _points.Length; i += stride)
                    {
                        var p = new Point(x + _points[i].X * _zoom, y + _points[i].Y * _zoom);
                        if (p.X < -2 || p.Y < -2 || p.X > view.Width + 2 || p.Y > view.Height + 2) continue;
                        dc.DrawEllipse(_ink, null, p, radius, radius);
                    }
        }
    }

    private void Label(DrawingContext dc, Rect view, string label, Point at, IBrush color, bool important,
        MapSystem? system = null)
    {
        // Keep compact spacing around ordinary markers even when the number is emphasized.
        bool numbersOnly = system != null && !_settings.ShowSystemNames;
        double size = system == null ? 10 : numbersOnly ? 14 : important ? 12 : 11;
        var weight = numbersOnly || important ? FontWeight.SemiBold : FontWeight.Normal;
        var key = (label, color, size, weight);
        if (!_labels.TryGetValue(key, out var text))
        {
            if (_labels.Count >= 1200) _labels.Clear();
            _labels[key] = text = new(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(FontFamily.Default, weight: weight), size, color);
        }
        double w = text.Width + 10, h = text.Height + 3;
        double gap = important ? 14 : 7;
        for (int side = 0; side < 4; side++)
        {
            var rect = side switch
            {
                0 => new Rect(at.X - w / 2, at.Y - h - gap, w, h),
                1 => new Rect(at.X - w / 2, at.Y + gap, w, h),
                2 => new Rect(at.X + gap, at.Y - h / 2, w, h),
                _ => new Rect(at.X - gap - w, at.Y - h / 2, w, h)
            };
            if (!view.Contains(rect)) continue;
            bool blocked = false;
            foreach (var occupied in _occupied)
                if (rect.Intersects(occupied)) { blocked = true; break; }
            if (blocked) continue;
            _occupied.Add(rect);
            if (system != null) _labelHits.Add((rect, system));
            dc.DrawRectangle(Plate, null, rect, 4, 4);
            dc.DrawText(text, rect.TopLeft + new Vector(5, 1));
            return;
        }
    }
}
