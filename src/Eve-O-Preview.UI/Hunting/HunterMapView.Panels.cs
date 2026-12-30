using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using static EveOPreview.UI.WorkspaceTheme;

namespace EveOPreview.UI;

public sealed partial class HunterMapView
{
    private void Tab(string tab, bool force = false)
    {
        _tab = _tab == tab && !force ? "" : tab;
        _list.Offset = default;
        RenderPanel();
    }

    private void RenderPanel()
    {
        _panel.IsVisible = _tab.Length != 0;
        _cards.Clear();
        _rows.Children.Clear();
        StyleButtons();
        switch (_tab)
        {
            case "leads": RenderLeads(); break;
            case "pilots": RenderPilots(); break;
            case "find": RenderSearch(); break;
        }
    }

    private void Hint(string message, string? color = null)
    {
        var label = Text(message, 11, color ?? _theme.Muted);
        label.TextWrapping = TextWrapping.Wrap;
        label.Margin = new(4, 3);
        _rows.Children.Add(label);
    }

    private string ModeLabel(HuntMode mode) => L(mode switch
    {
        HuntMode.Fights => "Fights", HuntMode.Traffic => "Traffic", _ => "Ratters"
    });

    private void RenderLeads()
    {
        var filters = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 5 };
        var mode = Action(ModeLabel(Settings.Mode) + "   ▾", "hunter-mode", () => ModeMenu(filters));
        mode.HorizontalAlignment = HorizontalAlignment.Stretch;
        filters.Children.Add(mode);
        var range = Action((Settings.Range == 1 ? L("1 jump") : F($"{Settings.Range} jumps")) + "  ▾", "hunter-range", () => RangeMenu(filters));
        Add(filters, range, 1);
        _rows.Children.Add(filters);
        var running = _area.Reached.Values.Count(r => r.Distance == 0);
        if (_graph == null) return;
        if (running == 0)
        {
            if (Settings.Hunters.Count != 0) Hint(L("Waiting for a hunter’s location."));
            _rows.Children.Add(Action("Choose hunters", "hunter-choose", () => Tab("pilots")));
            return;
        }
        if (running == _area.Reached.Count)
        {
            Hint(L("No fixed gates here."));
            return;
        }
        var activity = _host.Activity;
        if (activity.Stale(Settings.Mode, DateTimeOffset.UtcNow))
        {
            Hint(L(activity.Error ?? (activity.KillsAsOf == null && activity.JumpsAsOf == null
                ? "Loading hourly activity…" : "Waiting for a fresh report. Leads paused.")));
            return;
        }
        if (Settings.Mode == HuntMode.Ratters && !activity.HasDelta() && _area.Targets.Count > 0)
            Hint(_host.LoadingDelta ? L("Loading previous hour…") : L("Previous hour unavailable"));
        if (_area.Targets.Count == 0)
            Hint(L(Settings.IncludeHighSec ? "No leads in range." : "No low or null-sec leads in range."));
        foreach (var target in _area.Targets.Take(30))
        {
            var s = target.Stats;
            var system = target.System;
            string measure = Settings.Mode switch
            {
                HuntMode.Ratters => F($"{s.Npc:N0} NPC"),
                HuntMode.Fights => s.Ships == 1 ? L("1 ship") : F($"{s.Ships:N0} ships"),
                _ => s.Jumps == 1 ? L("1 jump") : F($"{s.Jumps:N0} jumps")
            };
            string extra = Settings.Mode switch
            {
                HuntMode.Ratters => "Δ " + Delta(s),
                HuntMode.Fights => s.Pods == 1 ? L("1 pod") : F($"{s.Pods:N0} pods"),
                _ => s.Ships == 1 ? L("1 ship") : F($"{Count(s.Ships)} ships")
            };
            var card = new Grid { ColumnDefinitions = new("*,Auto"), RowDefinitions = new("Auto,Auto,Auto"),
                RowSpacing = 2, ColumnSpacing = 6 };
            card.Children.Add(Text(system.Name, 13, bold: true));
            Add(card, Text(target.Distance == 1 ? L("1 jump") : F($"{target.Distance} jumps"), 11, _theme.Muted), 1);
            Add(card, Text(measure, 12, Gold, true), row: 1);
            string color = Settings.Mode == HuntMode.Ratters
                ? s.Delta > 0 ? Teal : s.Delta < 0 ? _theme.Danger : _theme.Muted
                : s.Pods > 0 ? _theme.Danger : _theme.Muted;
            Add(card, Text(extra, 12, color, true), 1, 1);
            var notes = new List<string>();
            if (running > 1) notes.Add(target.Hunter.Name);
            if (_graph.Neighbors(system.Id).Count == 1) notes.Add(L("Dead end"));
            if (Settings.Mode != HuntMode.Fights && s.Pods > 0)
                notes.Add(s.Pods == 1 ? L("1 pod") : F($"{s.Pods} pods"));
            if (notes.Count > 0)
            {
                var route = Text(string.Join("  ·  ", notes), 11, s.Pods > 0 ? _theme.Danger : _theme.Muted);
                Grid.SetColumnSpan(route, 2);
                Add(card, route, row: 2);
            }
            var button = Action("", "hunter-target-" + system.Id, () =>
            {
                _clickedLead = system;
                Select(system, focus: true);
            });
            button.ContextRequested += (sender, e) =>
            {
                if (!CanRoute(system)) return;
                e.Handled = true;
                WaypointMenu(button, system, pointer: e.TryGetPosition(button, out _));
            };
            button.Background = Brush(_selected?.Id == system.Id ? _theme.AccentSurface : _theme.Surface);
            button.HorizontalContentAlignment = button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Padding = new(10, 7);
            button.Content = card;
            string path = RouteText(system);
            AutomationProperties.SetName(button, $"{system.Name}, {measure}, {extra}, {path}");
            ToolTip.SetTip(button, path + "\n" + Stats(system) + "\n" + Exits(system));
            _cards.Add(system.Id, button);
            _rows.Children.Add(button);
        }
    }

    private static string Count(int? value) => value?.ToString("N0", CultureInfo.CurrentCulture) ?? "–";
    private static string Delta(SystemStats stats) => stats.Delta?.ToString("+#,0;-#,0;0", CultureInfo.CurrentCulture) ?? "–";
    private string Exits(MapSystem system)
    {
        int gates = _graph!.Neighbors(system.Id).Count;
        return gates == 1 ? L("Dead end") : F($"{gates} gates");
    }

    private void RenderPilots()
    {
        var pilots = _host.Pilots.Where(p => p.IsRunning).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        if (pilots.Length == 0) Hint(L("Log in to EVE to assign roles."));
        foreach (var pilot in pilots)
        {
            var system = _graph?.Locate(pilot);
            var role = Settings.RoleOf(pilot.Name);
            var picker = MapPilotRolePicker.Create(pilot.Name, role, _language,
                value => Save(Settings.WithRole(pilot.Name, value)), compact: true);
            var row = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 5 };
            var button = Action("", "hunter-locate-" + pilot.Name, () =>
            {
                if (system == null) { Notice(L("No known system. Check EVE ESI or Read EVE logs.")); return; }
                if (Settings.IsHunter(pilot.Name)) FollowHunter(pilot.Name);
                else Select(system, true);
            });
            string place = system?.Name ?? pilot.SystemName ?? L("Unknown");
            string source = pilot.FromEsi ? "ESI" :
                pilot.ObservedAt.HasValue ? L("Log") : L("Waiting");
            button.HorizontalContentAlignment = button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Content = new StackPanel { Spacing = 3, Children =
            {
                Text(pilot.Name, 12, role switch
                {
                    MapPilotRole.Hunter => Teal, MapPilotRole.Follower => _theme.Accent, _ => _theme.Text
                }, true),
                Text($"{place}  ·  {source}  {Age(pilot.ObservedAt)}", 11, _theme.Muted)
            }};
            Help(button, F($"{pilot.Name}  ·  {place}  ·  {pilot.ObservedAt?.UtcDateTime:u}") + "\n" +
                L(pilot.CanWaypoint ? "Waypoint access" : "No waypoint access"));
            row.Children.Add(button);
            Add(row, picker, 1);
            _rows.Children.Add(row);
        }
    }

    private void RenderSearch()
    {
        if (_map == null) return;
        var choices = _map.Systems.Select(s => s.Name).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        var picker = new AutoCompleteBox { Name = "hunter-search", ItemsSource = choices,
            MaxDropDownHeight = 260, PlaceholderText = L("Find system…"), FilterMode = AutoCompleteFilterMode.Contains,
            IsTextCompletionEnabled = false, MinimumPrefixLength = 1, HorizontalAlignment = HorizontalAlignment.Stretch };
        var map = _map;
        void Choose(string? name)
        {
            if (map != _map || _disposed || _tab != "find") return;
            var system = map.Systems.FirstOrDefault(s => s.Name.Equals(name?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (system != null) Select(system, true);
        }
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedItem is string name) Dispatcher.UIThread.Post(() => Choose(name));
        };
        picker.KeyDown += (_, e) => { if (e.Key == Key.Enter) Choose(picker.Text); };
        _rows.Children.Add(WorkspacePickers.Search(picker, choices, L("Browse systems")));
        var key = Row(12);
        key.Margin = new(4, 8);
        key.Children.Add(Text("● " + L("High"), 11, Teal));
        key.Children.Add(Text("● " + L("Low"), 11, Gold));
        key.Children.Add(Text("● " + L("Null"), 11, _theme.Danger));
        _rows.Children.Add(key);
        Hint(L("Dashed gates cross regions."));
        Dispatcher.UIThread.Post(() => { if (!_disposed && _tab == "find") picker.Focus(); });
    }
}
