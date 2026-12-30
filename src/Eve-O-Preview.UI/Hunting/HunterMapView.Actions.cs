using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using static EveOPreview.UI.WorkspaceTheme;

namespace EveOPreview.UI;

public sealed partial class HunterMapView
{
    private string Stats(MapSystem system)
    {
        if (!_host.Activity.Systems.TryGetValue(system.Id, out var stats)) return L("No hourly report");
        var parts = new List<string>();
        if (stats.Npc.HasValue)
        {
            var label = stats.Delta.HasValue && _host.Activity.ArchiveCapturedAt.HasValue ? "Δ ≈" : "Δ ";
            parts.Add($"{Count(stats.Npc)} NPC   {label}{Delta(stats)}");
        }
        if (stats.Ships > 0) parts.Add(stats.Ships == 1 ? L("1 ship") : F($"{Count(stats.Ships)} ships"));
        if (stats.Pods > 0) parts.Add(stats.Pods == 1 ? L("1 pod") : F($"{Count(stats.Pods)} pods"));
        if (stats.Jumps.HasValue) parts.Add(stats.Jumps == 1 ? L("1 jump") : F($"{Count(stats.Jumps)} jumps"));
        return string.Join("   ·   ", parts);
    }

    private string RouteText(MapSystem system)
    {
        if (_graph == null || !_area.Reached.TryGetValue(system.Id, out var step)) return system.Region;
        return $"{step.Hunter.Name}  ·  {string.Join(" › ", _area.Route(system.Id).Select(id => _graph.Systems[id].Name))}";
    }

    private string People(MapSystem system) => string.Join(", ", _host.Pilots
        .Where(x => x.IsRunning && _graph?.Locate(x)?.Id == system.Id).Select(p => $"{p.Name} ({Age(p.ObservedAt)})"));

    private void Hover(MapSystem? system)
    {
        _hover.IsVisible = system != null;
        if (system == null || _graph == null) return;
        var stack = new StackPanel { Spacing = 2, MaxWidth = Math.Max(130, _chart.Bounds.Width - 32), Children =
        {
            Text($"{system.Name}   {system.Security:0.0}   /   {system.Region}", 12, "#ECF5FF", true),
            Text(Stats(system), 11, "#AEC6DE")
        }};
        string people = People(system);
        if (people.Length > 0) stack.Children.Add(Text(people, 11, "#75E5DE"));
        _hover.Child = stack;
    }

    private void Details()
    {
        _detail.IsVisible = _selected != null;
        if (_selected is not { } system || _graph == null) { _detail.Child = null; return; }
        var block = new Grid { ColumnDefinitions = new("*,Auto,Auto"), ColumnSpacing = 6 };
        string heading = $"{system.Name}   {system.Security:0.0}   /   {system.Region}";
        string route = RouteText(system);
        if (_area.Reached.TryGetValue(system.Id, out var step) && step.Distance > 0)
        {
            var next = _graph.Systems[_area.Route(system.Id)[1]].Name;
            heading = $"{system.Name}   {system.Security:0.0}   /   {step.Distance}j   ·   {step.Hunter.Name}  ›  {next}";
        }
        string people = People(system);
        var info = new StackPanel { Spacing = 3 };
        info.Children.Add(Text(heading, 13, Gold, true));
        info.Children.Add(Text(Stats(system), 11, _theme.Muted));
        var exits = Exits(system);
        if (people.Length > 0) info.Children.Add(Text(people, 11, Teal));
        else if (_graph.Neighbors(system.Id).Count == 1) info.Children.Add(Text(exits, 11, Gold));
        ToolTip.SetTip(info, $"{heading}\n{Stats(system)}\n{exits}  ·  {route}\n{people}".Trim());
        block.Children.Add(info);
        var waypoint = Action("Waypoint", "hunter-waypoint", () => WaypointMenu(block, system));
        waypoint.IsEnabled = CanRoute(system) && !_sending;
        waypoint.Foreground = Brush(Teal);
        waypoint.FontWeight = FontWeight.SemiBold;
        Help(waypoint, CanRoute(system) ? "Set destination or append a waypoint" : "No permanent stargates");
        Add(block, waypoint, 1);
        var close = Action("×", "hunter-clear", () => Select(null));
        Help(close, "Clear selection");
        Add(block, close, 2);
        _detail.Child = block;
    }

    private bool CanRoute(MapSystem system) => system.Schematic && _graph?.Neighbors(system.Id).Count > 0;

    private static MenuItem Item(string label, Action click, string? name = null)
    {
        var item = new MenuItem { Header = label, Name = name };
        item.Click += (_, _) => click();
        return item;
    }

    private void ShowMenu(Control anchor, IEnumerable<Control> items, bool pointer = false)
    {
        _menu?.Close();
        _toast.IsVisible = false;
        _dismiss.Stop();
        var menu = new ContextMenu { Name = "hunter-map-menu", Placement = pointer ? PlacementMode.Pointer : PlacementMode.BottomEdgeAlignedRight,
            Background = Brush(_theme.Surface), BorderBrush = Brush(_theme.Border), Foreground = Brush(_theme.Text), CornerRadius = new(8) };
        menu.Resources["MenuFlyoutItemForeground"] = Brush(_theme.Text);
        menu.Resources["MenuFlyoutItemBackgroundPointerOver"] = Brush(_theme.AccentSurface);
        menu.Resources["MenuFlyoutItemForegroundPointerOver"] = Brush(_theme.Accent);
        foreach (var item in items) menu.Items.Add(item);
        _menu = menu;
        menu.Open(anchor);
    }

    private void ModeMenu(Control anchor) => ShowMenu(anchor, Enum.GetValues<HuntMode>().Select(mode =>
        Item(ModeLabel(mode), () => Save(Settings with { Mode = mode }), "hunter-mode-" + mode)));

    private void MetricMenu() => ShowMenu(_metricButton, Enum.GetValues<MapMetric>().Select(metric =>
        Item((Settings.Metric == metric ? "✓  " : "") + L(metric.Title()),
            () => Save(Settings with { Metric = metric }), "hunter-numbers-" + metric)));

    private void RangeMenu(Control anchor) => ShowMenu(anchor, Enumerable.Range(1, 12).Select(range =>
        Item(range == 1 ? L("1 jump") : F($"{range} jumps"), () => Save(Settings with { Range = range }), "hunter-range-" + range)));

    private void OpenMenu(MapSystem? system, bool pointer)
    {
        var items = new List<Control>();
        if (system != null)
        {
            items.Add(Item(F($"Inspect {system.Name}"), () => Select(system, true)));
            if (CanRoute(system)) items.AddRange(Waypoints(system));
            items.Add(new Separator());
        }
        items.Add(Item(L("Find system…"), () => Tab("find", true), "hunter-find"));
        items.Add(Item(L(Settings.HeatMap ? "Hide heat map" : "Show heat map"),
            () => Save(Settings with { HeatMap = !Settings.HeatMap }), "hunter-heat"));
        items.Add(Item(L(Settings.ShowSystemNames ? "Hide system names" : "Show system names"),
            () => Save(Settings with { ShowSystemNames = !Settings.ShowSystemNames }), "hunter-system-names"));
        items.Add(Item(L(Settings.IncludeHighSec ? "Exclude high-sec leads" : "Include high-sec leads"),
            () => Save(Settings with { IncludeHighSec = !Settings.IncludeHighSec }), "hunter-high-sec"));
        items.Add(PinItem());
        ShowMenu(pointer ? _chart : _menuButton, items, pointer);
    }
}
