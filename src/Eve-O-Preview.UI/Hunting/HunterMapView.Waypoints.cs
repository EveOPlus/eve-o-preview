using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using static EveOPreview.UI.WorkspaceTheme;

namespace EveOPreview.UI;

public sealed partial class HunterMapView
{
    private readonly Border _confirm = new() { Background = Brush("#99050B16"), IsVisible = false };

    private void WaypointMenu(Control anchor, MapSystem system, bool pointer = false)
    {
        var heading = new MenuItem { Header = Text(system.Name, 13, Gold, true), IsEnabled = false, Name = "hunter-destination" };
        ShowMenu(anchor, [heading, .. Waypoints(system)], pointer);
    }

    private static bool HasWaypointAccess(MapPilot p) => p.IsRunning && p.CanWaypoint && p.CharacterId.HasValue;

    private IEnumerable<Control> Waypoints(MapSystem system)
    {
        var assigned = _host.Pilots.Where(p => p.IsRunning && Settings.RoleOf(p.Name) != MapPilotRole.Unassigned).ToArray();
        var nearest = _area.Reached.GetValueOrDefault(system.Id)?.Hunter.Name;
        var hunters = assigned.Where(p => Settings.IsHunter(p.Name)).OrderByDescending(p => p.Name == nearest).ToArray();
        if (assigned.Length == 0)
        {
            yield return Item(L("Choose pilot roles…"), () => Tab("pilots", true));
            yield break;
        }

        // Keep both actions one click away for small rosters. Larger rosters
        // get a single row per hunter so the group action stays within reach.
        foreach (var pilot in hunters)
        {
            if (!HasWaypointAccess(pilot))
            {
                yield return new MenuItem { Header = F($"{pilot.Name} · No waypoint access"), IsEnabled = false,
                    Name = "hunter-unavailable-" + pilot.Name };
                continue;
            }

            bool nested = hunters.Length > 2;
            var set = Item(nested ? L("Set destination") : F($"Set destination  ·  {pilot.Name}"),
                () => _ = SendWaypointsAsync(system, [pilot], WaypointAction.SetDestination), "hunter-set-" + pilot.Name);
            var append = Item(nested ? L("Append waypoint") : F($"Append waypoint  ·  {pilot.Name}"),
                () => _ = SendWaypointsAsync(system, [pilot], WaypointAction.Append), "hunter-append-" + pilot.Name);
            if (nested)
                yield return new MenuItem { Header = pilot.Name, Items = { set, append }, IsEnabled = !_sending };
            else
            {
                set.IsEnabled = append.IsEnabled = !_sending;
                yield return set;
                yield return append;
            }
        }

        var recipients = assigned.Where(HasWaypointAccess).DistinctBy(p => p.CharacterId).ToArray();
        if (hunters.Length > 0) yield return new Separator();
        var all = Item(F($"Set destination for all ({recipients.Length})…"),
            () => ConfirmDestination(system, recipients, assigned.Where(p => !HasWaypointAccess(p)).Select(p => p.Name).ToArray()),
            "hunter-set-all");
        all.IsEnabled = recipients.Length > 0 && !_sending;
        yield return all;
    }

    private void ConfirmDestination(MapSystem system, MapPilot[] recipients, string[] skipped)
    {
        if (_disposed || _sending || _host.IsCollapsed || _confirm.IsVisible) return;
        var title = new StackPanel { Spacing = 3, Children =
        {
            Text(F($"Set destination to {system.Name}?"), 15, bold: true),
            Text(L("Clears existing waypoints"), 12, Gold)
        }};
        var names = new StackPanel { Spacing = 4 };
        foreach (var pilot in recipients) names.Children.Add(Text(pilot.Name, 13));
        var list = new ScrollViewer { Content = names, AllowAutoHide = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var cancel = Action("Cancel", "hunter-cancel-all", DismissConfirmation);
        var send = Action("", "hunter-confirm-all", () =>
        {
            if (!_confirm.IsVisible) return;
            DismissConfirmation();
            _ = SendWaypointsAsync(system, recipients, WaypointAction.SetDestinationForAll);
        });
        send.Content = F($"Set for all ({recipients.Length})");
        send.Background = Brush(_theme.AccentSurface);
        send.Foreground = Brush(_theme.Accent);
        send.FontWeight = FontWeight.SemiBold;
        var buttons = Row(6);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        buttons.Children.Add(cancel);
        buttons.Children.Add(send);
        var review = new Grid { RowDefinitions = new("*,Auto"), RowSpacing = 4 };
        review.Children.Add(list);
        if (skipped.Length > 0)
        {
            var excluded = Text(skipped.Length == 1 ? F($"No waypoint access · {skipped[0]}")
                : F($"{skipped.Length} skipped · No waypoint access"), 11, _theme.Muted);
            ToolTip.SetTip(excluded, string.Join("\n", skipped));
            Add(review, excluded, row: 1);
        }
        var body = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 12, MaxHeight = 310 };
        body.Children.Add(title);
        Add(body, review, row: 1);
        Add(body, buttons, row: 2);
        KeyboardNavigation.SetTabNavigation(body, KeyboardNavigationMode.Cycle);
        _confirm.Child = new Border { Child = body, Padding = new(16), Margin = new(10), CornerRadius = new(10),
            Background = Brush(_theme.Surface), BorderBrush = Brush(_theme.Border), BorderThickness = new(1),
            MaxWidth = 300, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center };
        _clickedLead = null;
        _frame.IsEnabled = false;
        _confirm.IsVisible = true;
        Dispatcher.UIThread.Post(() => { if (!_disposed && cancel.IsEffectivelyVisible) cancel.Focus(); });
    }

    private void DismissConfirmation()
    {
        _confirm.IsVisible = false;
        _confirm.Child = null;
        _frame.IsEnabled = true;
    }

    private async Task SendWaypointsAsync(MapSystem system, MapPilot[] recipients, WaypointAction action)
    {
        if (_sending || _disposed || _host.IsCollapsed) return;
        _sending = true;
        Details();
        try
        {
            var result = await _host.SendWaypointsAsync(system.Id, recipients, action);
            if (!result.WasCancelled) Notice(result.Localize(L), !result.Success);
        }
        finally
        {
            _sending = false;
            if (!_disposed) Details();
        }
    }
}
