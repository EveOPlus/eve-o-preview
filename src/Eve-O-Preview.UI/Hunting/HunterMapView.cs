using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using static EveOPreview.UI.WorkspaceTheme;

namespace EveOPreview.UI;

/// <summary>The same controls are rendered by the Windows thumbnail and the headless harness.</summary>
public sealed partial class HunterMapView : UserControl, IDisposable
{
    private readonly IHunterMap _host;
    private readonly WorkspaceTheme _theme;
    private readonly WorkspaceLocalization _language;
    private readonly StarChart _chart = new();
    private readonly Grid _frame = new() { RowDefinitions = new("Auto,*,Auto,Auto") };
    private readonly Grid _header = new() { ColumnDefinitions = new("*,Auto"), Height = IconSize - 2 };
    private readonly Grid _footer = new() { Height = 29, ColumnDefinitions = new("Auto,*,Auto,24"), Margin = new(5, 0, 0, 0) };
    private readonly Button _icon;
    private readonly Grid _body = new() { ColumnDefinitions = new("*,Auto") };
    private readonly StackPanel _rows = new() { Spacing = 4, Margin = new(0, 0, 5, 0) };
    private readonly ScrollViewer _list = new()
    {
        AllowAutoHide = false,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };
    private readonly Border _panel, _detail, _hover, _toast, _grip;
    private readonly TextBlock _loading, _title, _time, _heading, _arrival;
    private readonly StackPanel _legend;
    private readonly Button _followButton, _leadsButton, _pilotsButton, _menuButton, _metricButton;
    private readonly Dictionary<int, Button> _cards = new();
    private readonly DispatcherTimer _dismiss = new() { Interval = TimeSpan.FromSeconds(6) };
    private StarMap? _map;
    private HuntGraph? _graph;
    private HuntGraph.HuntArea _area = new();
    private MapSystem? _selected, _clickedLead;
    private Dictionary<string, int> _last = new(StringComparer.OrdinalIgnoreCase);
    private string? _anchor;
    private bool _follow = true, _narrow, _disposed, _sending;
    private string _tab = "leads";
    private ContextMenu? _menu;
    private HunterSettings Settings => _host.Settings;
    private string L(string s) => _language.Get(s);
    private string F(FormattableString s) => _language.Format(s);
    private string Gold => _theme.Name == "Light" ? "#975414" : "#FFCB76";
    private string Teal => _theme.Name == "Light" ? "#02736D" : "#60DFD4";

    public HunterMapView(IHunterMap host, WorkspaceTheme theme, WorkspaceLocalization language)
    {
        _host = host;
        _theme = theme;
        _language = language;
        var frame = _frame;
        _icon = CreateIcon();
        Content = new Border { BorderThickness = new(1), BorderBrush = Brush(theme.Border),
            Background = Brush(theme.Sidebar), Child = new Grid { Children = { frame, _confirm, _icon } } };
        var header = _header;
        _title = Text(L("Hunter map"), 14, theme.Text, true);
        var drag = new Border { Background = Brushes.Transparent, Cursor = new(StandardCursorType.SizeAll), Child = _title };
        drag.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(drag).Properties.IsLeftButtonPressed) Window()?.BeginMoveDrag(e);
        };
        header.Children.Add(drag);
        var actions = Row(3);
        _followButton = Action("Follow", "hunter-follow", FollowNextHunter);
        _leadsButton = Action("Leads", "hunter-leads", () => Tab("leads"));
        _pilotsButton = Action("Pilots", "hunter-pilots", () => Tab("pilots"));
        actions.Children.Add(_followButton);
        actions.Children.Add(_leadsButton);
        actions.Children.Add(_pilotsButton);
        _menuButton = Action("•••", "hunter-menu", () => OpenMenu(null, false));
        Help(_menuButton, "Map options");
        actions.Children.Add(_menuButton);
        var close = Action("×", "hunter-window-close", _host.Close);
        close.FontSize = 19;
        Help(close, "Close map");
        actions.Children.Add(close);
        Add(header, actions, 1);
        frame.Children.Add(header);

        var viewport = new Grid { ClipToBounds = true };
        viewport.Children.Add(_chart);
        _heading = Text("", 11, "#CBDFF4", true);
        _arrival = Text("", 11, "#84DCDF");
        var caption = new Border { Child = new StackPanel { Spacing = 2, Children = { _heading, _arrival } },
            Background = Brush("#D5091425"), Padding = new(9, 5),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new(10), CornerRadius = new(5), IsHitTestVisible = false };
        caption.SizeChanged += (_, _) => { _chart.HeadingSize = caption.Bounds.Size; _chart.InvalidateVisual(); };
        viewport.Children.Add(caption);
        _loading = Text("", 13, "#CFE6F9", true);
        _loading.HorizontalAlignment = HorizontalAlignment.Center;
        _loading.Margin = new(18);
        _loading.TextWrapping = TextWrapping.Wrap;
        viewport.Children.Add(_loading);
        var zoom = Row(3);
        zoom.VerticalAlignment = VerticalAlignment.Bottom;
        zoom.HorizontalAlignment = HorizontalAlignment.Left;
        zoom.Margin = new(9);
        var less = Action("−", "hunter-zoom-out", () => _chart.Zoom(.7));
        var more = Action("+", "hunter-zoom-in", () => _chart.Zoom(1.4));
        var fit = Action("Fit", "hunter-fit", Fit);
        Help(less, "Zoom out");
        Help(more, "Zoom in");
        Help(fit, "Show all systems");
        foreach (var button in new[] { less, more, fit })
        {
            button.Background = Brush("#ED192A40");
            button.Foreground = Brush("#CFE5FF");
            zoom.Children.Add(button);
        }
        viewport.Children.Add(zoom);
        _hover = new Border { IsVisible = false, IsHitTestVisible = false, Margin = new(9), Padding = new(10, 6),
            CornerRadius = new(6), Background = Brush("#F4101D30"), HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom };
        viewport.Children.Add(_hover);
        _toast = new Border { IsVisible = false, IsHitTestVisible = false, Margin = new(8), Padding = new(11, 8), CornerRadius = new(6),
            Background = Brush(theme.Surface), BorderBrush = Brush(theme.Border), BorderThickness = new(1),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
        _dismiss.Tick += (_, _) => { _toast.IsVisible = false; _dismiss.Stop(); };
        _body.Children.Add(viewport);

        _list.Content = _rows;
        _panel = new Border { Width = 245, Background = Brush(theme.Sidebar), Padding = new(9, 8, 1, 6),
            HorizontalAlignment = HorizontalAlignment.Right, BorderBrush = Brush(theme.Border),
            BorderThickness = new(1, 0, 0, 0), Child = _list };
        Add(_body, _panel, 1);
        // In compact mode Leads covers the chart, including the result of a direct waypoint.
        Grid.SetColumnSpan(_toast, 2);
        _body.Children.Add(_toast);
        Add(frame, _body, row: 1);
        _detail = new Border { IsVisible = false, Padding = new(11, 6), Background = Brush(theme.Surface) };
        Add(frame, _detail, row: 2);
        var footer = _footer;
        _metricButton = Action("", "hunter-numbers", MetricMenu);
        _metricButton.FontSize = 11;
        _metricButton.MinHeight = 23;
        _metricButton.Margin = new(0, 0, 7, 0);
        _metricButton.Padding = new(6, 2);
        _metricButton.Foreground = Brush(theme.Accent);
        Help(_metricButton, "Map numbers");
        footer.Children.Add(_metricButton);
        _time = Text("", 10, theme.Muted);
        Add(footer, _time, 1);
        _legend = Row(12);
        _legend.Children.Add(Text("◎ " + L("Hunter"), 11, Teal));
        _legend.Children.Add(Text("○ " + L("Pilot"), 11, theme.Accent));
        _legend.Children.Add(Text("● " + L("Lead"), 11, Gold));
        Add(footer, _legend, 2);
        _grip = new Border { Background = Brushes.Transparent,
            Child = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M1 11L11 1 M6 11L11 6"),
                Stroke = Brush(theme.Muted), StrokeThickness = 1.5, VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center } };
        _grip.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(_grip).Properties.IsLeftButtonPressed)
                Window()?.BeginResizeDrag(_host.IconCorner.Bottom ? WindowEdge.NorthEast : WindowEdge.SouthEast, e);
        };
        Add(footer, _grip, 3);
        Add(frame, footer, row: 3);

        // Selecting a lead can move its marker or dismiss the compact list.
        // Catch the second press before it reaches whatever is now under the pointer.
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            var lead = _clickedLead;
            _clickedLead = null;
            if (lead == null || lead != _selected || e.ClickCount != 2 ||
                !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            _chart.FocusLead(lead);
        }, RoutingStrategies.Tunnel);
        _chart.Panned += Pause;
        _chart.Picked += (system, right) =>
        {
            if (right) OpenMenu(system, true);
            else
            {
                if (system != null && _area.Targets.Any(t => t.System.Id == system.Id)) _clickedLead = system;
                Select(system);
            }
        };
        _chart.Hovered += Hover;
        KeyDown += (_, e) =>
        {
            if (_host.IsCollapsed) return;
            if (_confirm.IsVisible)
            {
                if (e.Key == Key.Escape) { DismissConfirmation(); e.Handled = true; }
                return;
            }
            if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control)
            {
                Tab("find", true);
                e.Handled = true;
            }
            if (e.Key == Key.Escape)
            {
                if (_selected != null) Select(null);
                else Tab("");
                e.Handled = true;
            }
        };
        SizeChanged += (_, _) =>
        {
            if (_host.IsCollapsed || Bounds.Width < 300) return;
            _title.IsVisible = Bounds.Width >= 450;
            _legend.IsVisible = Bounds.Width >= 530;
            bool narrow = Bounds.Width < 610;
            if (_narrow != narrow)
            {
                _narrow = narrow;
                Grid.SetColumn(_panel, narrow ? 0 : 1);
                if (narrow) _tab = "";
                else if (_tab.Length == 0) _tab = "leads";
                RenderPanel();
            }
        };
        host.Changed += Refresh;
        AlignIcon();
        Refresh();
    }

    private Window? Window() => TopLevel.GetTopLevel(this) as Window;

    private static StackPanel Row(double spacing) => new() { Orientation = Orientation.Horizontal, Spacing = spacing,
        VerticalAlignment = VerticalAlignment.Center };

    private static void Add(Grid grid, Control child, int column = 0, int row = 0)
    {
        Grid.SetColumn(child, column);
        Grid.SetRow(child, row);
        grid.Children.Add(child);
    }

    private TextBlock Text(string text, double size = 12, string? color = null, bool bold = false) => new()
    {
        Text = text, FontSize = size, Foreground = Brush(color ?? _theme.Text), TextTrimming = TextTrimming.CharacterEllipsis,
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center
    };

    private Button Action(string label, string name, Action click)
    {
        var button = new Button { Content = L(label), Name = name, FontSize = 12, MinHeight = 28, MinWidth = 28,
            Background = Brush(_theme.Inset), Foreground = Brush(_theme.Text), BorderThickness = new(0), CornerRadius = new(5),
            HorizontalContentAlignment = HorizontalAlignment.Center, Padding = new(8, 4), VerticalAlignment = VerticalAlignment.Center };
        button.Click += (_, _) => click();
        return button;
    }

    private void Help(Control c, string title)
    {
        ToolTip.SetTip(c, L(title));
        AutomationProperties.SetName(c, L(title));
    }

    private void Notice(string message, bool error = false)
    {
        if (_disposed) return;
        var label = Text(message, 12, error ? _theme.Danger : Teal, true);
        label.TextWrapping = TextWrapping.Wrap;
        _toast.Child = label;
        _toast.IsVisible = true;
        _dismiss.Stop();
        _dismiss.Start();
    }

    private void Save(HunterSettings settings)
    {
        var result = _host.Save(settings);
        if (!result.Success) { Notice(result.Localize(L), true); RenderPanel(); }
    }

    private void Refresh()
    {
        if (_disposed) return;
        if (_frame.IsVisible == _host.IsCollapsed)
        {
            _frame.IsVisible = !_host.IsCollapsed;
            AlignIcon();
            Help(_icon, _host.IsCollapsed ? "Show hunter map" : "Collapse to icon");
            _menu?.Close();
            DismissConfirmation();
            _hover.IsVisible = false;
            _toast.IsVisible = false;
            _dismiss.Stop();
        }
        if (_host.IsCollapsed) return;
        if (_host.Map != _map)
        {
            _menu?.Close();
            DismissConfirmation();
            _map = _host.Map;
            _selected = null;
            _rows.Children.Clear();
            _area = new();
            _last.Clear();
            _graph = _map == null ? null : new(_map);
            if (_map != null) _chart.Load(_map, _graph!, L("OFF MAP"));
        }
        _chart.IsVisible = _graph != null;
        _loading.IsVisible = _graph == null;
        _loading.Text = L(_host.MapError ?? "Loading systems and gates…");
        if (_graph != null)
        {
            var active = _host.Pilots.Where(p => p.IsRunning && Settings.IsHunter(p.Name) && _graph.Locate(p) != null)
                .OrderByDescending(p => p.ObservedAt).ToArray();
            var changed = active.FirstOrDefault(p => _last.GetValueOrDefault(p.Name) != _graph.Locate(p)!.Id);
            bool lost = !active.Any(p => p.Name == _anchor);
            if (changed != null || lost) _anchor = (changed ?? active.FirstOrDefault())?.Name;
            bool first = _last.Count == 0;
            _last = active.ToDictionary(x => x.Name, x => _graph.Locate(x)!.Id, StringComparer.OrdinalIgnoreCase);
            if (_follow && _anchor != null && (changed != null || lost))
            {
                _selected = null;
                _chart.Center(_graph.Systems[_last[_anchor]], first || _chart.ZoomScale < 2);
            }
            _area = _graph.Scan(active.OrderByDescending(x => x.Name == _anchor), Settings, _host.Activity, DateTimeOffset.UtcNow);
        }
        UpdateChart();
        if (_tab != "find" || _rows.Children.Count == 0) RenderPanel();
    }

    private void UpdateChart()
    {
        var activity = _host.Activity;
        var now = DateTimeOffset.UtcNow;
        var metric = Settings.ResolveMetric(activity);
        _metricButton.Content = L(metric switch
        {
            MapMetric.NpcDelta => "NPC Δ", MapMetric.None => Settings.ShowSystemNames ? "Names only" : "Numbers off",
            MapMetric.Distance => "Distance",
            _ => metric.Title()
        }) + "  ▾";
        var feed = metric switch
        {
            MapMetric.Jumps => HuntMode.Traffic,
            MapMetric.NpcKills or MapMetric.NpcDelta or MapMetric.ShipKills or MapMetric.PodKills => HuntMode.Ratters,
            _ => Settings.Mode
        };
        DateTimeOffset? time = feed == HuntMode.Traffic ? activity.JumpsAsOf : activity.KillsAsOf;
        _time.Text = time == null ? L(activity.Error ?? "Loading hourly activity…")
            : (activity.Stale(feed, now) ? L("Stale") + "  ·  " : "") +
                F($"{time.Value.UtcDateTime:HH:mm} UTC") + (activity.Error == null ? "" : "  ·  " + L("Cached"));
        _time.Foreground = Brush(activity.Error != null || time != null && activity.Stale(feed, now) ? _theme.Danger : _theme.Muted);
        if (activity.ArchiveCapturedAt.HasValue && (Settings.Mode == HuntMode.Ratters || metric == MapMetric.NpcDelta))
            _time.Text += "  ·  " + L(metric == MapMetric.NpcDelta ? "EVE Ref estimate" : "Δ estimate via EVE Ref");
        else if (time != null && metric == MapMetric.NpcDelta && !activity.HasDelta())
            _time.Text += "  ·  " + L(_host.LoadingDelta ? "Loading Δ…" : "Δ unavailable");
        else if (time != null) _time.Text += "  ·  " + Age(time);
        ToolTip.SetTip(_time, (activity.Error == null ? "" : L(activity.Error) + "\n") +
            F($"Kills {activity.KillsAsOf?.UtcDateTime:HH:mm} UTC ({Age(activity.KillsAsOf)})  ·  Jumps {activity.JumpsAsOf?.UtcDateTime:HH:mm} UTC ({Age(activity.JumpsAsOf)})") +
            (activity.ArchiveCapturedAt is { } capture
                ? "\n" + F($"NPC Δ compares these kills with the report EVE Ref collected at {capture.UtcDateTime:HH:mm} UTC.")
                : ""));
        _arrival.IsVisible = false;
        if (_follow && _anchor != null && _last.TryGetValue(_anchor, out int id) && _graph != null)
        {
            var location = _graph.Systems[id];
            var pilot = _host.Pilots.First(p => p.Name == _anchor);
            var place = Settings.ShowSystemNames ? $"   /   {location.Name}" : "";
            _heading.Text = $"{_anchor}{place}   ·   {Age(pilot.ObservedAt)}" +
                (_narrow ? "" : $"   ·   {location.Region}");
            if (!_narrow && activity.Systems.TryGetValue(id, out var local))
            {
                _arrival.IsVisible = true;
                _arrival.Text = Settings.Mode switch
                {
                    HuntMode.Ratters => F($"{Count(local.Npc)} NPC   Δ {Delta(local)}"),
                    HuntMode.Fights => F($"{Count(local.Ships)} ships   ·   {Count(local.Pods)} pods"),
                    _ => F($"{Count(local.Jumps)} jumps")
                };
            }
        }
        else _heading.Text = _map == null ? "" : F($"New Eden  ·  {_map.Systems.Count:N0} systems");
        foreach (var (key, card) in _cards)
            card.Background = Brush(_selected?.Id == key ? _theme.AccentSurface : _theme.Surface);
        _chart.Update(_area, _host.Pilots, Settings, activity, now, _selected?.Id);
        StyleButtons();
        Details();
    }

    private static string Age(DateTimeOffset? time)
    {
        if (time == null) return "–";
        var age = DateTimeOffset.UtcNow - time.Value;
        return age.TotalDays >= 1 ? $"{(int)age.TotalDays}d" : age.TotalHours >= 1 ? $"{(int)age.TotalHours}h {age.Minutes}m" :
            age.TotalMinutes < 1 ? "<1m" : $"{(int)age.TotalMinutes}m";
    }

    private void StyleButtons()
    {
        void Style(Button button, bool selected)
        {
            button.Background = Brush(selected ? _theme.AccentSurface : _theme.Sidebar);
            button.Foreground = Brush(selected ? _theme.Accent : _theme.Muted);
        }
        Style(_leadsButton, _tab == "leads");
        Style(_pilotsButton, _tab == "pilots");
        Style(_followButton, _follow);
        _followButton.Foreground = Brush(_follow ? Teal : _theme.Muted);
    }

    private void Pause() { _follow = false; UpdateChart(); }

    private void FollowNextHunter()
    {
        // The Pilots order stays stable as location timestamps change. Cycle
        // by pilot so hunters sharing a system each get their turn.
        var names = _last.Keys.Order(StringComparer.OrdinalIgnoreCase).ToArray();
        if (names.Length == 0)
        {
            _follow = true;
            Tab("pilots", force: true);
            return;
        }
        int current = Array.IndexOf(names, _anchor);
        FollowHunter(names[(current + 1) % names.Length]);
    }

    private void FollowHunter(string name)
    {
        if (_graph == null || !_last.TryGetValue(name, out int id)) return;
        _anchor = name;
        _follow = true;
        _selected = null;
        _chart.Center(_graph.Systems[id]);
        if (_narrow) _tab = "";
        // Refresh route priority as well as the camera for equal-distance leads.
        Refresh();
    }

    private void Fit()
    {
        Pause();
        _chart.Fit();
        if (_narrow) Tab("");
    }

    private void Select(MapSystem? system, bool focus = false)
    {
        _selected = system;
        if (system != null && focus)
        {
            var path = _area.Route(system.Id);
            if (path.Length > 1) _chart.FocusRoute(path);
            else { _chart.Center(system); _follow = false; }
        }
        if (_narrow && system != null) Tab("");
        UpdateChart();
    }

    public void Dispose()
    {
        _disposed = true;
        _dismiss.Stop();
        _menu?.Close();
        _host.Changed -= Refresh;
    }
}
