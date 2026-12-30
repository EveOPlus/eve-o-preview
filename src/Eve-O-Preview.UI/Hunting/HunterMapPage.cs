using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static EveOPreview.UI.WorkspaceTheme;

namespace EveOPreview.UI;

public sealed class HunterMapPage : UserControl, IWorkspaceLiveModule, IDisposable
{
    private readonly IHunterMap _host;
    private readonly WorkspaceTheme _theme;
    private readonly WorkspaceLocalization _language;
    private readonly Button _open, _close;
    private readonly TextBlock _status, _error;
    private readonly StackPanel _roster = new() { Spacing = 3 };
    private readonly List<Action<HunterSettings>> _syncSettings = [];
    private bool _syncing;
    private string? _signature;

    public static WorkspaceModule CreateModule(IHunterMap host) => new("HunterMap", "Hunter map",
        "Follow your pilots and find nearby activity across New Eden.", backend => new HunterMapPage(backend.Read(), host))
    {
        SearchTargets = [new("map", "Hunter map", ["hunter mode", "system map", "solar systems", "universe", "stargates",
            "location", "star map", "thumbnail", "characters", "pilots", "hunters", "PvP", "ratters", "NPC delta",
            "EVE Ref", "system kills", "traffic", "jumps", "waypoint", "set destination for all", "append waypoint",
            "pilot roles", "followers", "filament", "wormhole", "roam", "zoom",
            "map numbers", "labels", "show system names", "hide system names", "parallax", "heat map", "heatmap",
            "regional heat", "heat scale", "glow",
            "NPC kills", "pod kills", "ship kills", "security status"], () => { })]
    };

    private HunterMapPage(WorkspaceSnapshot snapshot, IHunterMap host)
    {
        _host = host;
        _theme = Get(snapshot.Theme);
        _language = new(snapshot.UiLanguage);
        _open = Button("Open map", "hunter-open", _host.Open);
        _open.Background = Brush(_theme.AccentSurface);
        _open.Foreground = Brush(_theme.Accent);
        _close = Button("Close map", "hunter-close", _host.Close);
        _status = Label("");
        _error = Label("");
        _error.Foreground = Brush(_theme.Danger);
        _error.IsVisible = false;
        var root = new StackPanel { Spacing = 12 };
        var launch = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        launch.Children.Add(new StackPanel { Spacing = 4, Children = { Label("Floating thumbnail", true), _status } });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            Children = { _open, _close } };
        Grid.SetColumn(actions, 1);
        launch.Children.Add(actions);
        root.Children.Add(Card(launch));
        root.Children.Add(Card(Options()));
        root.Children.Add(_error);
        root.Children.Add(Card(new StackPanel { Spacing = 6, Children =
        {
            Label("Pilot roles", true),
            _roster
        }}));
        Content = root;
        _host.Changed += RefreshWorkspace;
        RefreshWorkspace();
    }

    private Control Options()
    {
        var fields = new Grid { ColumnDefinitions = new("*,*"), RowDefinitions = new("Auto,Auto"),
            ColumnSpacing = 16, RowSpacing = 10 };
        var toggles = new Avalonia.Controls.Primitives.UniformGrid { Columns = 3 };
        Choice("Map numbers", "hunter-metric", Enum.GetValues<MapMetric>().Select(m => _language.Get(m.Title())),
            s => (int)s.Metric, (s, i) => s with { Metric = (MapMetric)i });
        Choice("System labels", "hunter-labels", new[] { "By zoom", "In range", "Leads and pilots" }.Select(_language.Get),
            s => (int)s.Labels, (s, i) => s with { Labels = (MapLabels)i });
        Choice("Rank leads by", "hunter-ranking", Enum.GetValues<HuntMode>().Select(m => _language.Get(m.ToString())),
            s => (int)s.Mode, (s, i) => s with { Mode = (HuntMode)i });
        Choice("Hunting range", "hunter-radius", Enumerable.Range(1, 12)
            .Select(n => n == 1 ? _language.Get("1 jump") : _language.Format($"{n} jumps")),
            s => s.Range - 1, (s, i) => s with { Range = i + 1 });
        Toggle("Heat map", "hunter-heat", s => s.HeatMap, (s, v) => s with { HeatMap = v });
        Toggle("Show system names", "hunter-system-names", s => s.ShowSystemNames, (s, v) => s with { ShowSystemNames = v });
        Toggle("Star parallax", "hunter-parallax", s => s.Parallax, (s, v) => s with { Parallax = v });
        var positive = Toggle("Positive deltas only", "hunter-positive", s => s.PositiveDeltaOnly, (s, v) => s with { PositiveDeltaOnly = v },
            "Hide zero and negative NPC deltas on the chart. Ranking stays the same.");
        _syncSettings.Add(s => positive.IsEnabled = s.Metric == MapMetric.NpcDelta ||
            s.Metric == MapMetric.Automatic && s.Mode == HuntMode.Ratters);
        Toggle("Include high-sec leads", "hunter-highsec", s => s.IncludeHighSec, (s, v) => s with { IncludeHighSec = v });
        Toggle("Keep on top", "hunter-topmost", s => s.Topmost, (s, v) => s with { Topmost = v });
        return new StackPanel { Spacing = 9, Children = { fields, toggles } };

        void Choice(string title, string name, IEnumerable<string> choices, Func<HunterSettings, int> read,
            Func<HunterSettings, int, HunterSettings> write)
        {
            var picker = new ComboBox { Name = name, ItemsSource = choices.ToArray(), FontSize = 13, MinHeight = 32,
                MaxDropDownHeight = 320, HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(picker, _language.Get(title));
            _syncSettings.Add(settings => picker.SelectedIndex = read(settings));
            picker.SelectionChanged += (_, _) =>
            {
                if (!_syncing && picker.SelectedIndex >= 0) Save(write(_host.Settings, picker.SelectedIndex));
            };
            var field = new StackPanel { Spacing = 5, Children = { Label(title), picker } };
            Grid.SetRow(field, fields.Children.Count / 2);
            Grid.SetColumn(field, fields.Children.Count % 2);
            fields.Children.Add(field);
        }

        CheckBox Toggle(string title, string name, Func<HunterSettings, bool> read,
            Func<HunterSettings, bool, HunterSettings> write, string? tip = null)
        {
            var check = new CheckBox { Name = name, Content = _language.Get(title), Margin = new(0, 0, 18, 0), FontSize = 13 };
            if (tip != null) ToolTip.SetTip(check, _language.Get(tip));
            _syncSettings.Add(settings => check.IsChecked = read(settings));
            check.IsCheckedChanged += (_, _) =>
            {
                if (!_syncing) Save(write(_host.Settings, check.IsChecked == true));
            };
            toggles.Children.Add(check);
            return check;
        }
    }

    private void Save(HunterSettings settings)
    {
        var result = _host.Save(settings);
        _error.IsVisible = !result.Success;
        _error.Text = result.Localize(_language.Get);
        if (!result.Success) { _signature = null; RefreshWorkspace(); }
    }

    private Button Button(string title, string name, Action click)
    {
        var button = new Button { Content = _language.Get(title), Name = name, Margin = new(0, 0, 8, 0),
            Padding = new(15, 8), CornerRadius = new(7), FontWeight = FontWeight.SemiBold, FontSize = 13 };
        button.Click += (_, _) => click();
        return button;
    }

    private Border Card(Control content) => new() { Background = Brush(_theme.Surface), Padding = new(14),
        CornerRadius = new(_theme.Radius), BorderThickness = new(1), BorderBrush = Brush(_theme.Border), Child = content };
    private TextBlock Label(string text, bool title = false) => new()
    {
        Text = _language.Get(text), TextWrapping = TextWrapping.Wrap, FontSize = title ? 15 : 13,
        FontWeight = title ? FontWeight.SemiBold : FontWeight.Normal,
        Foreground = Brush(title ? _theme.Text : _theme.Muted), VerticalAlignment = VerticalAlignment.Center
    };

    public void RefreshWorkspace()
    {
        _open.IsEnabled = _host.InstalledBuild.HasValue;
        _open.Content = _language.Get(_host.IsCollapsed ? "Expand map" : _host.IsOpen ? "Show map" : "Open map");
        _close.IsVisible = _host.IsOpen;
        _status.Text = _host.InstalledBuild == null ? _language.Get("Download FC static data from Overview to load systems and gates.")
            : _host.Map is { } map ? _language.Format($"{map.Systems.Count:N0} systems  ·  {map.Gates.Count:N0} gate links")
            : _language.Format($"FC static data  ·  Build {_host.InstalledBuild}");
        var pilots = _host.Pilots.Where(p => p.IsRunning).ToArray();
        var options = _host.Settings;
        _syncing = true;
        try { foreach (var sync in _syncSettings) sync(options); }
        finally { _syncing = false; }
        var signature = string.Join('|', pilots.Select(p => $"{p.Name}:{p.SystemName}:{p.CanWaypoint}:{options.RoleOf(p.Name)}"));
        if (_signature == signature) return;
        _signature = signature;
        _roster.Children.Clear();
        foreach (var pilot in pilots)
        {
            var name = pilot.Name;
            var label = Label("");
            label.Text = name;
            label.Foreground = Brush(_theme.Text);
            var role = MapPilotRolePicker.Create(name, options.RoleOf(name), _language,
                value => Save(_host.Settings.WithRole(name, value)));
            var place = Label("");
            place.Text = pilot.SystemName ?? "–";
            var waypoint = Label(pilot.CanWaypoint ? "Waypoint access" : "");
            var line = new Grid { ColumnDefinitions = new("2*,*,1.2*,Auto"), ColumnSpacing = 6 };
            foreach (var item in new Control[] { label, place, waypoint, role })
            {
                Grid.SetColumn(item, line.Children.Count);
                line.Children.Add(item);
            }
            _roster.Children.Add(line);
        }
        if (_roster.Children.Count == 0)
            _roster.Children.Add(Label("Log in to EVE to assign roles."));
    }

    public void Dispose() => _host.Changed -= RefreshWorkspace;
}
