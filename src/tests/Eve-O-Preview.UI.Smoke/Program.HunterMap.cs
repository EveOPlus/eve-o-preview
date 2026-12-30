using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace EveOPreview.UI.Smoke;

internal static partial class Program
{
    private static int CheckHunterMap(string output)
    {
        CheckStarLayers();
        // The default fixture is offline. An optional full export exercises the same
        // views at real map density with the same fictitious pilots and activity.
        string? file = Environment.GetEnvironmentVariable("EVE_O_SMOKE_STAR_MAP");
        StarMap map = string.IsNullOrWhiteSpace(file) ? SampleStarMap() :
            JsonSerializer.Deserialize<StarMap>(File.ReadAllBytes(file)) ?? throw new InvalidDataException("Missing star map.");
        int renders = 0;
        foreach (string theme in new[] { "Dark", "Light", "Legacy" })
        {
            var host = new HunterBackend(map);
            var backend = new SmokeBackend();
            backend.ExecuteAsync(new("theme", Value: theme)).GetAwaiter().GetResult();
            void Save(Window window, string name)
            {
                Flush();
                Capture(window, Path.Combine(output, $"{theme.ToLowerInvariant()}-hunter-{name}.png"));
                renders++;
            }

            using (var view = new WorkspaceView(backend, [HunterMapPage.CreateModule(host)]))
            {
                var workspace = new Window { Width = 1040, Height = 790, Content = view };
                workspace.Show(); Flush();
                bool Has(string id) => view.GetVisualDescendants().Any(c => c.Name == id);
                const string result = "search-module-HunterMap-map";
                if (theme == "Legacy")
                {
                    view.Navigate("LegacySearch"); Flush();
                    FindControl<TextBox>(view, "search-settings").Text = "stargates"; Flush();
                    Require(!Has("nav-HunterMap") && !Has(result), "Legacy must omit map navigation and search.");
                    view.Navigate("HunterMap"); Flush();
                    Require(!Has("hunter-open"), "Legacy must reject direct navigation to the map.");
                    workspace.Close();
                    continue;
                }

                Click(view, "nav-HunterMap");
                Require(!FindControl<Button>(view, "hunter-open").IsEnabled, "A map requires installed static data.");
                host.Install(); Flush();
                foreach (string query in new[] { "stargates", "NPC delta", "EVE Ref", "waypoint", "set destination",
                    "map numbers", "hide system names", "heat map", "regional heat", "heat scale", "glow", "parallax",
                    "follower", "pilot roles" })
                {
                    FindControl<TextBox>(view, "search-settings").Text = query; Flush();
                    Click(view, result);
                    Require(FindControl<Button>(view, "hunter-open").IsEnabled, "Map search failed for " + query);
                }
                var role = FindControl<ComboBox>(view, "hunter-role-Sera Voss");
                Require(role.Items.Cast<string>().SequenceEqual(["Hunter", "Follower", "None"]) && role.SelectedItem is "None",
                    "A pilot without a saved role should start at None.");
                role.SelectedItem = "Hunter"; Flush();
                Require(host.Settings.Hunters.Count == 2, "Nominating another pilot must preserve the first hunter.");
                FindControl<ComboBox>(view, "hunter-role-Kaelen Orin").SelectedItem = "Follower"; Flush();
                Require(host.Settings.RoleOf("Kaelen Orin") == MapPilotRole.Follower &&
                    host.Settings.RoleOf("Dane Aris") == MapPilotRole.Unassigned, "Roles must be independent of waypoint access.");
                Require(!Has("hunter-role-Rin Malkis"), "An offline follower must not add a workspace pilot.");
                var numbers = FindControl<ComboBox>(view, "hunter-metric");
                var labels = FindControl<ComboBox>(view, "hunter-labels");
                var ranking = FindControl<ComboBox>(view, "hunter-ranking");
                var radius = FindControl<ComboBox>(view, "hunter-radius");
                numbers.SelectedIndex = (int)MapMetric.NpcDelta;
                labels.SelectedIndex = (int)MapLabels.InRange;
                ranking.SelectedIndex = (int)HuntMode.Fights;
                radius.SelectedIndex = 7;
                foreach (string id in new[] { "hunter-positive", "hunter-highsec", "hunter-system-names", "hunter-heat", "hunter-parallax", "hunter-topmost" })
                {
                    var check = FindControl<CheckBox>(view, id);
                    Require(check.IsEnabled, "A relevant map option was disabled: " + id);
                    check.IsChecked = check.IsChecked != true;
                }
                Flush();
                Require(host.Settings is { Metric: MapMetric.NpcDelta, Labels: MapLabels.InRange, Mode: HuntMode.Fights,
                    Range: 8, PositiveDeltaOnly: true, IncludeHighSec: true, ShowSystemNames: false, HeatMap: false, Parallax: false, Topmost: false },
                    "Workspace controls must update map numbers, ranking, range and appearance independently.");
                host.Save(new() { Hunters = host.Settings.Hunters, Followers = host.Settings.Followers }); Flush();
                Require(ranking.SelectedIndex == 0 && radius.SelectedIndex == 4 && labels.SelectedIndex == 0 && numbers.SelectedIndex == 0 &&
                    FindControl<CheckBox>(view, "hunter-system-names").IsChecked == true && FindControl<CheckBox>(view, "hunter-heat").IsChecked == true,
                    "Changes from the floating map must also reach the workspace.");
                numbers.SelectedIndex = (int)MapMetric.Jumps; Flush();
                Require(!FindControl<CheckBox>(view, "hunter-positive").IsEnabled,
                    "Filtering delta signs does not apply to the gate traffic overlay.");
                Click(view, "hunter-open");
                Require(host.IsOpen, "The workspace did not open the map.");
                Save(workspace, "workspace");
                Click(view, "hunter-close");
                Require(!host.IsOpen, "The workspace did not close the map.");
                workspace.Close();
            }

            host.Open();
            using var floating = new HunterMapView(host, WorkspaceTheme.Get(theme), new("en"));
            var window = new Window { Width = 820, Height = 510, Content = floating };
            window.Show(); Flush();
            var chart = FindControl<StarChart>(floating, "hunter-chart");
            ContextMenu MapMenu() => window.OpenedPopups.Select(p => p.Child).OfType<ContextMenu>()
                .Single(m => m.Name == "hunter-map-menu");
            ContextMenu OpenMenu(string button, string name)
            {
                Click(floating, button);
                return CaptureMenu(name);
            }
            ContextMenu CaptureMenu(string name)
            {
                var menu = MapMenu();
                var root = TopLevel.GetTopLevel(menu)!;
                using var image = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(root.Bounds.Width),
                    (int)Math.Ceiling(root.Bounds.Height)));
                image.Render(root);
                image.Save(Path.Combine(output, $"{theme.ToLowerInvariant()}-hunter-{name}.png"), new PngBitmapEncoderOptions());
                renders++;
                return menu;
            }
            void Choose(ContextMenu menu, string name)
            {
                var item = menu.Items.OfType<MenuItem>().Single(i => i.Name == name);
                Require(item.IsEnabled, "Unavailable map menu item " + name);
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                menu.Close();
                Flush();
            }

            Point Middle(Control control) => control.TranslatePoint(new Rect(control.Bounds.Size).Center, window)!.Value;
            bool Following(string pilot, string system) => floating.GetVisualDescendants().OfType<TextBlock>().Any(t =>
                t.IsEffectivelyVisible && t.Text?.StartsWith(pilot, StringComparison.Ordinal) == true && t.Text.Contains(system));
            void CheckFollow(string pilot, string system, string button = "hunter-follow")
            {
                Click(floating, button);
                Require(Following(pilot, system), $"{button} should follow {pilot} in {system}.");
                var middle = Middle(chart);
                window.MouseDown(middle, MouseButton.Right); window.MouseUp(middle, MouseButton.Right); Flush();
                var menu = MapMenu();
                Require(menu.Items.OfType<MenuItem>().Any(i => i.Header?.ToString() == $"Inspect {system}"),
                    $"Following {pilot} must center the chart on {system}.");
                menu.Close(); Flush();
                window.MouseMove(new Point(1, 1), RawInputModifiers.None);
            }
            Require(Following("Aura Asuna", "Thera"), "Expected the newest hunter in wormhole space.");
            host.ExitWormhole(); Flush();
            Require(Following("Aura Asuna", "1DQ1-A"), "A system change must move the followed hunter without another click.");
            CheckFollow("Sera Voss", "FM-JK5");
            CheckFollow("Aura Asuna", "1DQ1-A");
            Require(floating.GetVisualDescendants().OfType<TextBlock>().Any(t =>
                t.IsEffectivelyVisible && t.Text?.Contains("EVE Ref") == true), "Show where the estimated delta came from.");
            Require(host.Settings.Mode == HuntMode.Ratters && host.Settings.Metric == MapMetric.Jumps,
                "The map must honor an independent number saved from the workspace.");
            Save(window, "jumps");
            Choose(OpenMenu("hunter-numbers", "numbers"), "hunter-numbers-NpcKills");
            Require(host.Settings.Mode == HuntMode.Ratters && host.Settings.Metric == MapMetric.NpcKills,
                "Changing the overlay must preserve lead ranking.");
            Save(window, "npc");
            Choose(OpenMenu("hunter-numbers", "numbers-npc"), "hunter-numbers-Automatic");
            Require(host.Settings.ResolveMetric(host.Activity) == MapMetric.NpcDelta, "Automatic should show the available delta.");
            Save(window, "leads");
            double scale = chart.ZoomScale;
            var center = Middle(chart);
            Choose(OpenMenu("hunter-menu", "hide-names"), "hunter-system-names");
            Require(!host.Settings.ShowSystemNames && host.Settings.Metric == MapMetric.Automatic && chart.ZoomScale == scale &&
                !Following("Aura Asuna", "1DQ1-A"), "Hiding names must preserve chart scale and the selected number.");
            Save(window, "numbers-only");
            var heated = host.Settings;
            Choose(OpenMenu("hunter-menu", "hide-heat"), "hunter-heat");
            Require(host.Settings == (heated with { HeatMap = false }), "The heat toggle should only change the glow.");
            Save(window, "heat-off");
            Choose(OpenMenu("hunter-menu", "show-heat"), "hunter-heat");
            Require(host.Settings == heated && chart.ZoomScale == scale, "Restoring heat must preserve the view.");
            host.Save(host.Settings with { Metric = MapMetric.Security });
            chart.Zoom(.4);
            Save(window, "numbers-regional");
            chart.Zoom(4);
            Save(window, "numbers-local");
            chart.Zoom(.625);
            host.Save(host.Settings with { Metric = MapMetric.Automatic }); Flush();
            bool HasHoverName() => floating.GetVisualDescendants().OfType<TextBlock>().Any(t =>
                t.IsEffectivelyVisible && t.Text?.StartsWith("1DQ1-A   ", StringComparison.Ordinal) == true);
            window.MouseMove(center, RawInputModifiers.None); Flush();
            Require(HasHoverName(), "Hover must still identify a system when names are hidden.");
            Save(window, "hover-name");
            window.MouseMove(new Point(1, 1), RawInputModifiers.None); Flush();
            Require(!HasHoverName(), "The hover name must disappear on pointer exit.");
            Choose(OpenMenu("hunter-menu", "show-names"), "hunter-system-names");
            Require(host.Settings.ShowSystemNames && Following("Aura Asuna", "1DQ1-A"),
                "Showing names must restore the followed system.");
            window.MouseWheel(center, new Vector(0, 1), RawInputModifiers.None); Flush();
            Require(chart.ZoomScale > scale, "The wheel must zoom the chart under the pointer.");
            window.MouseDown(center, MouseButton.Right); window.MouseUp(center, MouseButton.Right); Flush();
            var context = MapMenu();
            Require(context.Items.OfType<MenuItem>().Any(i => i.Header?.ToString()?.Contains("1DQ1-A") == true),
                "Right-click at the zoom anchor must offer actions for that system.");
            Require(context.Items.OfType<MenuItem>().Any(i => i.Name == "hunter-set-all" && i.IsEnabled),
                "Chart systems should offer the same destination actions as leads.");
            context.Close(); Flush();
            var drag = center + new Vector(62, 20);
            window.MouseDown(center, MouseButton.Left); Flush();
            window.MouseMove(drag, RawInputModifiers.LeftMouseButton); Flush();
            window.MouseUp(drag, MouseButton.Left); Flush();
            Require(!Following("Aura Asuna", "1DQ1-A"), "Panning must pause automatic recentering.");
            window.MouseMove(new Point(1, 1), RawInputModifiers.None);
            CheckFollow("Sera Voss", "FM-JK5");
            CheckFollow("Aura Asuna", "1DQ1-A");
            Click(floating, "hunter-zoom-in");
            Require(chart.ZoomScale > scale, "Zoom in must increase map scale.");
            double enlarged = chart.ZoomScale;
            Click(floating, "hunter-zoom-out");
            Require(chart.ZoomScale < enlarged, "Zoom out must reduce map scale.");
            ContextMenu LeadMenu(int system)
            {
                var point = Middle(FindControl<Button>(floating, "hunter-target-" + system));
                window.MouseDown(point, MouseButton.Right);
                window.MouseUp(point, MouseButton.Right); Flush();
                return MapMenu();
            }
            void CheckLeadScrollbar(string screenshot)
            {
                var lead = FindControl<Button>(floating, "hunter-target-30004761");
                var list = lead.GetVisualAncestors().OfType<ScrollViewer>().First();
                var bar = list.GetVisualDescendants().OfType<ScrollBar>().Single(b =>
                    b.Orientation == Orientation.Vertical && b.IsEffectivelyVisible);
                list.ScrollToEnd(); Flush();
                window.MouseMove(Middle(bar), RawInputModifiers.None); Flush();
                Require(list.Offset.Y > 0, "The Leads list must scroll when it overflows.");
                double left = bar.TranslatePoint(default, list)!.Value.X;
                foreach (var card in list.GetVisualDescendants().OfType<Button>().Where(b =>
                    b.Name?.StartsWith("hunter-target-") == true))
                    Require(card.TranslatePoint(new Point(card.Bounds.Width, 0), list)!.Value.X <= left,
                        "The scrollbar must stay to the right of the entire lead card, including while hovered.");
                Save(window, screenshot);
                list.ScrollToHome(); Flush();
            }
            void Tap(Point at)
            {
                window.MouseDown(at, MouseButton.Left);
                window.MouseUp(at, MouseButton.Left);
                Flush();
            }
            void CheckLeadZoom(double before)
            {
                Require(chart.ZoomScale > before && chart.ZoomScale >= 22, "Double-click must zoom into the lead.");
                var middle = Middle(chart);
                window.MouseDown(middle, MouseButton.Right); window.MouseUp(middle, MouseButton.Right); Flush();
                var menu = MapMenu();
                Require(menu.Items.OfType<MenuItem>().Any(i => i.Header?.ToString()?.Contains("5BTK-M") == true),
                    "The selected lead must be centered after double-click.");
                menu.Close(); Flush();
                Require(host.Waypoints.Count == 0, "Double-clicking a lead must not issue a waypoint.");
            }
            double originalScale = chart.ZoomScale;
            var leadMenu = LeadMenu(30004761);
            Require(leadMenu.Items.OfType<MenuItem>().First(i => i.IsEnabled).Name == "hunter-set-Aura Asuna" &&
                !floating.GetVisualDescendants().Any(c => c.Name == "hunter-waypoint" && c.IsEffectivelyVisible),
                "Right-click should offer the nearest hunter first without selecting the lead.");
            leadMenu.Close(); Flush();
            Require(host.Waypoints.Count == 0 && chart.ZoomScale == originalScale,
                "Dismissing the lead menu must leave the route and zoom alone.");
            var leadPoint = Middle(FindControl<Button>(floating, "hunter-target-30004761"));
            Tap(leadPoint);
            Require(FindControl<Button>(floating, "hunter-waypoint").IsEffectivelyVisible,
                "Selecting a reachable destination must offer explicit waypoint choices.");
            double previewScale = chart.ZoomScale;
            Tap(leadPoint);
            CheckLeadZoom(previewScale);
            Save(window, "lead-closeup");
            chart.Zoom(.5); Flush();
            var marker = Middle(chart);
            double markerScale = chart.ZoomScale;
            Tap(marker); Tap(marker);
            CheckLeadZoom(markerScale);
            Click(floating, "hunter-target-30004761");
            Save(window, "route");
            CheckLeadScrollbar("scrolled");
            var iconPoint = new Point(19, 19);
            var routeScale = chart.ZoomScale;
            window.MouseDown(iconPoint, MouseButton.Left);
            window.MouseUp(iconPoint, MouseButton.Left); Flush();
            Require(host.IsCollapsed && !chart.IsEffectivelyVisible, "Clicking the icon must hide the map.");
            window.Width = window.Height = HunterMapView.IconSize; Flush();
            Save(window, "icon");
            var offset = iconPoint + new Vector(12, 6);
            window.MouseDown(iconPoint, MouseButton.Left); Flush();
            window.MouseMove(offset, RawInputModifiers.LeftMouseButton); Flush();
            window.MouseUp(offset, MouseButton.Left); Flush();
            Require(host.IsCollapsed, "Dragging the icon must not open the map.");
            host.IconCorner = (true, true);
            window.MouseDown(iconPoint, MouseButton.Left);
            window.MouseUp(iconPoint, MouseButton.Left); Flush();
            window.Width = 820; window.Height = 510; Flush();
            Require(!host.IsCollapsed && chart.IsEffectivelyVisible && chart.ZoomScale == routeScale &&
                FindControl<Button>(floating, "hunter-target-30004761").IsEffectivelyVisible,
                "Restoring from the icon must preserve zoom and the active panel.");
            var bottomRight = new Point(window.ClientSize.Width - 19, window.ClientSize.Height - 19);
            var icon = FindControl<Button>(floating, "hunter-icon");
            Require(icon.TranslatePoint(new Rect(icon.Bounds.Size).Center, window) == bottomRight,
                "The crosshair must remain in the chosen corner.");
            Save(window, "anchored");
            window.MouseDown(bottomRight, MouseButton.Left); window.MouseUp(bottomRight, MouseButton.Left); Flush();
            Require(host.IsCollapsed, "The bottom-right crosshair must also collapse the map.");
            host.IconCorner = default;
            host.SetCollapsed(false); Flush();
            var choices = OpenMenu("hunter-waypoint", "waypoint-menu");
            Require(host.Waypoints.Count == 0 && choices.Items.OfType<MenuItem>().Where(i => i.IsEnabled).Select(i => i.Name)
                .SequenceEqual(["hunter-set-Aura Asuna", "hunter-append-Aura Asuna", "hunter-set-Sera Voss",
                    "hunter-append-Sera Voss", "hunter-set-all"]),
                "Each hunter should offer both actions. Browsing must never write a route.");
            Choose(choices, "hunter-append-Sera Voss");
            Require(host.Waypoints.Single() == ("Sera Voss", 30004761, WaypointAction.Append),
                "An explicit waypoint must target only the chosen pilot and system.");
            var direct = LeadMenu(30004736);
            CaptureMenu("lead-waypoint");
            Require(direct.Items.OfType<MenuItem>().First(i => i.IsEnabled).Name == "hunter-set-Sera Voss" &&
                direct.Items.OfType<MenuItem>().Single(i => i.Name == "hunter-destination").Header is TextBlock { Text: "4X0-8B" },
                "Waypoint options should belong to the right-clicked lead even with another system selected.");
            Choose(direct, "hunter-append-Aura Asuna");
            Require(host.Waypoints.Count == 2 && host.Waypoints.Last() == ("Aura Asuna", 30004736, WaypointAction.Append) &&
                chart.ZoomScale == routeScale, "A direct waypoint must use the chosen hunter and leave the view in place.");
            Choose(LeadMenu(30004736), "hunter-set-Sera Voss");
            Require(host.Waypoints.Count == 3 && host.Waypoints.Last() == ("Sera Voss", 30004736, WaypointAction.SetDestination),
                "Replacing a single route should use the right-clicked system and explicitly chosen hunter.");
            Choose(LeadMenu(30004736), "hunter-set-all");
            Save(window, "confirm-all");
            var confirm = FindControl<Button>(floating, "hunter-confirm-all");
            var review = confirm.GetVisualAncestors().OfType<Grid>().First().GetVisualDescendants().OfType<TextBlock>()
                .Select(t => t.Text).ToArray();
            Require(review.Contains("Aura Asuna") && review.Contains("Sera Voss") &&
                !review.Any(t => t?.Contains("Rin Malkis") == true || t?.Contains("Dane Aris") == true) &&
                !review.Contains("Kaelen Orin") && review.Contains("No waypoint access · Kaelen Orin") &&
                review.Any(t => t?.Contains("4X0-8B") == true),
                "Confirm the actual system and eligible recipients before changing routes.");
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None); Flush();
            Require(host.Waypoints.Count == 3 && !floating.GetVisualDescendants().Any(c => c.Name == "hunter-confirm-all"),
                "Escape must cancel a group destination without writing any waypoints.");
            Choose(OpenMenu("hunter-menu", "options"), "hunter-find");
            var search = FindControl<AutoCompleteBox>(floating, "hunter-search");
            search.SelectedItem = "Thera";
            Flush();
            Require(!FindControl<Button>(floating, "hunter-waypoint").IsEnabled,
                "A system found by name without permanent stargates must disable waypoints.");
            Save(window, "search");
            Click(floating, "hunter-pilots");
            CheckFollow("Aura Asuna", "1DQ1-A", "hunter-locate-Aura Asuna");
            CheckFollow("Sera Voss", "FM-JK5", "hunter-locate-Sera Voss");
            CheckFollow("Aura Asuna", "1DQ1-A");
            ComboBox Role(string name) => FindControl<ComboBox>(floating, "hunter-role-" + name);
            Require(Role("Sera Voss").SelectedItem is "Hunter" && Role("Kaelen Orin").SelectedItem is "Follower" &&
                Role("Dane Aris").SelectedItem is "None", "The thumbnail must share roles with the workspace.");
            Require(!floating.GetVisualDescendants().Any(c => c.Name == "hunter-role-Rin Malkis"),
                "Offline pilots must stay out of the floating roster.");
            Save(window, "pilots");
            Role("Sera Voss").IsDropDownOpen = true; Flush();
            Save(window, "role-choices");
            Role("Sera Voss").IsDropDownOpen = false; Flush();
            Role("Sera Voss").SelectedItem = "None"; Flush();
            Require(host.Settings.RoleOf("Sera Voss") == MapPilotRole.Unassigned, "None must remove a prior role.");
            Role("Sera Voss").SelectedItem = "Follower"; Flush();
            Require(host.Settings.Hunters.SequenceEqual(["Aura Asuna"]) && host.Settings.RoleOf("Sera Voss") == MapPilotRole.Follower,
                "A follower stays in the group without being a hunter.");
            Click(floating, "hunter-pilots");
            window.Width = 1080;
            window.Height = 820;
            Flush();
            Click(floating, "hunter-fit");
            Require(chart.ZoomScale < scale, "Fit must show all systems.");
            Save(window, "universe");
            host.Save(host.Settings with { Metric = MapMetric.Security });
            Save(window, "heat-universe");
            host.Save(host.Settings with { Metric = MapMetric.Automatic });
            window.Width = 320;
            window.Height = 230;
            Flush();
            CheckFollow("Aura Asuna", "1DQ1-A");
            Require(chart.Bounds.Width > 300 && chart.Bounds.Height > 100, "Compact mode must leave the chart usable.");
            Save(window, "compact");
            Click(floating, "hunter-leads");
            CheckLeadScrollbar("compact-scrolled");
            host.Save(host.Settings.WithRole("Kaelen Orin", MapPilotRole.Hunter)); Flush();
            var compactMenu = LeadMenu(30004761);
            Require(!compactMenu.Items.OfType<MenuItem>().Single(i => i.Name == "hunter-unavailable-Kaelen Orin").IsEnabled,
                "The direct menu must disable a hunter without waypoint access.");
            Require(compactMenu.Items.OfType<MenuItem>().All(i => i.Name?.Contains("Sera Voss") != true),
                "A follower must stay out of individual hunter commands.");
            Choose(compactMenu, "hunter-set-all");
            Save(window, "compact-confirm");
            Require(host.Waypoints.Count == 3, "A group action must wait for confirmation.");
            Tap(Middle(FindControl<Button>(floating, "hunter-confirm-all")));
            Require(host.Waypoints.Skip(3).SequenceEqual([
                ("Aura Asuna", 30004761, WaypointAction.SetDestinationForAll),
                ("Sera Voss", 30004761, WaypointAction.SetDestinationForAll)]),
                "All includes eligible hunters and followers and excludes None, offline and unauthorized pilots.");
            Save(window, "compact-sent");
            host.Save(host.Settings.WithRole("Kaelen Orin", MapPilotRole.Unassigned)); Flush();
            var compactLead = Middle(FindControl<Button>(floating, "hunter-target-30004761"));
            Tap(compactLead);
            double compactScale = chart.ZoomScale;
            Tap(compactLead);
            Require(chart.ZoomScale > compactScale && chart.ZoomScale >= 22,
                "Double-click must work even when the compact list closes after the first click.");
            host.AddWing(); Flush();
            Click(floating, "hunter-leads");
            var wingMenu = LeadMenu(30004761);
            CaptureMenu("wing-menu");
            var firstHunter = wingMenu.Items.OfType<MenuItem>().First(i => i.IsEnabled);
            Require(firstHunter.Items.OfType<MenuItem>()
                .Select(i => i.Name).SequenceEqual(["hunter-set-Aura Asuna", "hunter-append-Aura Asuna"]),
                "Larger hunter rosters must retain both commands under the nearest hunter.");
            firstHunter.IsSubMenuOpen = true; Flush();
            CaptureMenu("wing-actions");
            firstHunter.IsSubMenuOpen = false; Flush();
            Choose(wingMenu, "hunter-set-all");
            var roster = FindControl<Button>(floating, "hunter-confirm-all").GetVisualAncestors().OfType<Grid>().First()
                .GetVisualDescendants().OfType<ScrollViewer>().Single();
            roster.ScrollToEnd(); Flush();
            Require(roster.Offset.Y > 0, "The confirmation must scroll independently of its buttons.");
            Save(window, "wing-confirm");
            Click(floating, "hunter-cancel-all");
            Choose(LeadMenu(30004761), "hunter-set-all");
            Click(floating, "hunter-icon");
            Require(host.IsCollapsed && !floating.GetVisualDescendants().Any(c => c.Name == "hunter-confirm-all"),
                "Collapsing the map must also dismiss a pending group destination.");
            Click(floating, "hunter-icon");
            host.ShuffleWing(); Flush();
            Click(floating, "hunter-pilots");
            CheckFollow("Aura Asuna", "1DQ1-A", "hunter-locate-Aura Asuna");
            CheckFollow("Sera Voss", "FM-JK5");
            CheckFollow("Wing 1", "FM-JK5");
            CheckFollow("Aura Asuna", "1DQ1-A");
            Click(floating, "hunter-window-close");
            Require(!host.IsOpen, "The floating close control must reach the host.");
            Require(host.Waypoints.Count == 5, "Cancelling and map updates must not resend a waypoint.");
            window.Close();
        }
        return renders;
    }

    private static void CheckStarLayers()
    {
        // With no systems loaded, only the decorative stars move. Compare pixels
        // that dimmed at one position and brightened at the expected offset.
        var chart = new StarChart();
        var window = new Window { Width = 720, Height = 430, Content = chart };
        window.Show();
        byte[] Frame()
        {
            Flush();
            using var image = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No chart frame.");
            using var pixels = image.Lock();
            var result = new byte[pixels.RowBytes * pixels.Size.Height];
            System.Runtime.InteropServices.Marshal.Copy(pixels.Address, result, 0, result.Length);
            return result;
        }
        var start = new Point(300, 180);
        var original = Frame();
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(start + new Vector(100, 0), RawInputModifiers.LeftMouseButton);
        var moved = Frame();
        int Matches(int offset)
        {
            int count = 0;
            for (int i = 1; i + 4 * offset < moved.Length; i += 4)
                if (original[i] - moved[i] > 6 && moved[i + 4 * offset] - original[i + 4 * offset] > 6) count++;
            return count;
        }
        foreach (int distance in new[] { 4, 12, 25 })
            Require(Matches(distance) > Matches(100) + 8, $"Missing star layer at {distance}% of the drag.");
        window.MouseMove(start, RawInputModifiers.LeftMouseButton);
        window.MouseUp(start, MouseButton.Left);
        Require(Frame().SequenceEqual(original), "Reversing a drag must restore the same star field.");
        chart.Zoom(1.25, start);
        var zoomed = Frame();
        Require(!zoomed.SequenceEqual(original) && Frame().SequenceEqual(zoomed),
            "Zoom must move the stars and leave them still while idle.");
        chart.Update(new(), [], new() { Parallax = false }, MapActivity.Empty, DateTimeOffset.UtcNow, null);
        chart.Zoom(1.25, start);
        Require(Frame().SequenceEqual(zoomed), "Disabling parallax must keep the background still during zoom.");
        CheckSystemNames(chart, Frame);
        CheckHeatMap(chart, Frame);
        window.Close();
    }

    private static void CheckSystemNames(StarChart chart, Func<byte[]> frame)
    {
        // Renaming a selected system must not change a single chart pixel while
        // names are hidden. Changing the number must still affect the rendering.
        byte[] Render(string name, bool show, MapMetric metric)
        {
            var system = new MapSystem(1, name, "Test", 0.3, 0, 0);
            var map = new StarMap(1, [system], []);
            chart.Load(map, new HuntGraph(map), "");
            chart.Center(system);
            chart.Update(new(), [], new() { ShowSystemNames = show, Metric = metric, HeatMap = false },
                MapActivity.Empty, DateTimeOffset.UtcNow, system.Id);
            return frame();
        }
        var numbers = Render("West", false, MapMetric.Security);
        Require(numbers.SequenceEqual(Render("Longer system name", false, MapMetric.Security)),
            "A selected marker must also respect hidden names.");
        var blank = Render("West", false, MapMetric.None);
        Require(!numbers.SequenceEqual(blank),
            "Hiding names must leave the selected map metric visible.");
        // Compare the same digits in both modes, ignoring the dark label background.
        int Ink(byte[] pixels) => pixels.Zip(blank, (value, baseline) => value - baseline).Count(delta => delta > 90);
        Require(Ink(numbers) > Ink(Render(0.3.ToString("0.0"), true, MapMetric.None)),
            "Standalone numbers should be more prominent than the same text in a named label.");
        Require(!numbers.SequenceEqual(Render("West", true, MapMetric.Security)),
            "Restoring names must restore the system label.");
    }

    private static void CheckHeatMap(StarChart chart, Func<byte[]> frame)
    {
        var now = DateTimeOffset.UtcNow;
        var map = new StarMap(1, [new(1, "Reference", "Test", 0.1, -12, 0), new(2, "Local", "Test", 0.2, 0, 0),
            new(3, "Distant", "Test", 0.9, 200, 0), new(4, "Neighbor", "Other", 0.3, 12, 0),
            new(5, "Remote", "Other", 0.8, 220, 0)], []);
        chart.Load(map, new HuntGraph(map), "");
        chart.Center(map.Systems[1]);
        // Suppress labels so the pixel differences measure only the glow.
        byte[] Render(MapMetric metric, int delta, int distant = 100, int neighbor = 0, int remote = 0,
            bool heat = true, bool stale = false)
        {
            var data = new MapActivity(new Dictionary<int, SystemStats>
            {
                [1] = new(100, 0, 0, 0, 100),
                [2] = new(100, 0, 0, 0, delta),
                [3] = new(distant, 0, 0, 0, distant),
                [4] = new(neighbor, 0, 0, 0, neighbor),
                [5] = new(remote, 0, 0, 0, remote)
            }, stale ? now.AddHours(-2) : now, now);
            chart.Update(new(), [], new() { Metric = metric, HeatMap = heat, Labels = MapLabels.LeadsAndPilots }, data, now, null);
            return frame();
        }
        var cold = Render(MapMetric.None, 0);
        Require(cold.SequenceEqual(Render(MapMetric.NpcDelta, 100, heat: false)) &&
            cold.SequenceEqual(Render(MapMetric.NpcDelta, 100, stale: true)) && cold.SequenceEqual(Render(MapMetric.Jumps, 100)),
            "Missing, disabled, zero and stale numbers must not produce heat.");
        var baseline = Render(MapMetric.NpcDelta, 0);
        Require(baseline.SequenceEqual(Render(MapMetric.NpcDelta, -100)), "Falling delta must not glow.");
        long Brightness(byte[] pixels, byte[] background) => pixels.Zip(background, (p, b) => (long)p - b).Sum();
        double GreenToRed(byte[] pixels)
        {
            long green = 0, red = 0;
            for (int i = 0; i < pixels.Length; i += 4)
            {
                // Red is the brighter outer channel of the warm glow in both BGRA and RGBA.
                int gain = Math.Max(pixels[i] - baseline[i], pixels[i + 2] - baseline[i + 2]);
                if (gain < 12) continue;
                red += gain;
                green += pixels[i + 1] - baseline[i + 1];
            }
            return (double)green / red;
        }
        var low = Render(MapMetric.NpcDelta, 10);
        var medium = Render(MapMetric.NpcDelta, 40);
        var high = Render(MapMetric.NpcDelta, 100);
        long full = Brightness(high, baseline);
        Require(Brightness(low, baseline) > 0 && full > Brightness(low, baseline), "Higher values must produce a brighter glow.");
        double orange = GreenToRed(medium);
        Require(GreenToRed(low) > orange && orange > GreenToRed(high),
            "With a fixed peak, rising activity must shift the glow from yellow through orange to red.");
        // Subtract the matching frame with Local at zero so Reference's own dimming cancels out.
        var regionalBaseline = Render(MapMetric.NpcDelta, 0, distant: 300);
        long reduced = Brightness(Render(MapMetric.NpcDelta, 100, distant: 300), regionalBaseline);
        Require(reduced > full / 5 && reduced < full * 3 / 4,
            "With an offscreen regional peak of 300, 100 should be clear and visibly dimmer than the peak.");
        Require(Brightness(Render(MapMetric.NpcDelta, 300, distant: 300), regionalBaseline) == full,
            "A local 300 matching the regional peak must have full brightness.");
        var outlierBaseline = Render(MapMetric.NpcDelta, 0, distant: 5000);
        Require(Brightness(Render(MapMetric.NpcDelta, 300, distant: 5000), outlierBaseline) > full / 10,
            "A regional outlier must leave a busy system visible.");
        Require(high.SequenceEqual(Render(MapMetric.NpcDelta, 100, remote: 300)),
            "An offscreen 300 in a different region must leave the glow unchanged.");
        var both = Render(MapMetric.NpcDelta, 100, neighbor: 100);
        Require(!both.SequenceEqual(high) && both.SequenceEqual(Render(MapMetric.NpcDelta, 100, neighbor: 300)),
            "Two visible regions must each display their own peak at full brightness.");
        Require(high.SequenceEqual(Render(MapMetric.NpcKills, 10)), "Switching metrics must immediately update the heat.");
    }

    private sealed class HunterBackend : IHunterMap
    {
        private readonly StarMap _map;
        private readonly DateTimeOffset _now = DateTimeOffset.UtcNow;
        private MapPilot[] _pilots;
        public event Action? Changed;
        public bool IsOpen { get; private set; }
        public bool IsCollapsed { get; private set; }
        public (bool Right, bool Bottom) IconCorner { get; set; }
        public void SetCollapsed(bool collapsed) { IsCollapsed = collapsed; Changed?.Invoke(); }
        public int? InstalledBuild { get; private set; }
        public HunterSettings Settings { get; private set; } = new() { Hunters = ["Aura Asuna"], Followers = ["Rin Malkis"] };
        public IReadOnlyList<MapPilot> Pilots => _pilots;
        public StarMap? Map => IsOpen ? _map : null;
        public string? MapError => null;
        public MapActivity Activity { get; }
        public bool LoadingDelta => false;
        public List<(string Hunter, int System, WaypointAction Action)> Waypoints { get; } = [];

        public HunterBackend(StarMap map)
        {
            _map = map;
            _pilots =
            [
                new("Aura Asuna", 101, 31000005, "Thera", _now.AddSeconds(-10), true, true, true, true),
                new("Sera Voss", 102, 30004732, "FM-JK5", _now.AddMinutes(-1), true, true, true, true),
                new("Kaelen Orin", 103, 30004765, "MO-GZ5", _now.AddMinutes(-3), false, true, false, false),
                new("Rin Malkis", 104, 30004735, "T5ZI-S", _now.AddHours(-6), false, false, true, false),
                new("Dane Aris", 105, 30004760, "8WA-Z6", _now.AddMinutes(-2), true, true, true, true)
            ];
            var end = _now.AddMinutes(-18);
            Activity = new(new Dictionary<int, SystemStats>
            {
                [30004761] = new(683, 1, 0, 100, 273),
                [30004730] = new(436, 3, 2, 82, 128),
                [30004736] = new(179, 0, 0, 19, 47),
                [30004764] = new(197, 13, 6, 300, -58),
                [30004760] = new(89, 0, 0, 9, 12),
                [30004762] = new(125, 4, 2, 200, null)
            }, end, end) { ArchiveCapturedAt = end.AddMinutes(-17) };
        }

        public void Install() { InstalledBuild = _map.Build; Changed?.Invoke(); }
        public void Open() { IsOpen = true; Changed?.Invoke(); }
        public void Close() { IsOpen = false; Changed?.Invoke(); }
        public void ExitWormhole()
        {
            _pilots[0] = _pilots[0] with { SystemId = 30004759, SystemName = "1DQ1-A", ObservedAt = _now };
            Changed?.Invoke();
        }
        public CommandResult Save(HunterSettings settings)
        {
            Settings = settings;
            Changed?.Invoke();
            return CommandResult.Ok();
        }
        public void AddWing()
        {
            _pilots = [.. _pilots, .. Enumerable.Range(1, 10).Select(i => _pilots[1] with { Name = $"Wing {i}", CharacterId = 200 + i })];
            var settings = Settings.WithRole("Sera Voss", MapPilotRole.Hunter).WithRole("Wing 1", MapPilotRole.Hunter);
            for (int i = 2; i <= 10; i++) settings = settings.WithRole($"Wing {i}", MapPilotRole.Follower);
            Save(settings);
        }
        public void ShuffleWing()
        {
            // Neither the backend order nor the newest sightings match the Pilots list.
            _pilots = _pilots.Reverse().Select(p => p.Name switch
            {
                "Wing 1" => p with { ObservedAt = _now.AddSeconds(-30) },
                "Wing 2" => p with { SystemId = null, SystemName = null, ObservedAt = null },
                "Wing 3" => p with { SystemId = int.MaxValue },
                _ => p
            }).ToArray();
            Save(Settings.WithRole("Rin Malkis", MapPilotRole.Hunter)
                .WithRole("Wing 2", MapPilotRole.Hunter).WithRole("Wing 3", MapPilotRole.Hunter));
        }
        public Task<CommandResult> SendWaypointsAsync(int system, IReadOnlyList<MapPilot> pilots, WaypointAction action)
        {
            Waypoints.AddRange(pilots.Select(p => (p.Name, system, action)));
            return Task.FromResult(action == WaypointAction.SetDestinationForAll
                ? CommandResult.OkFormat($"{_map.Systems.Single(x => x.Id == system).Name} · {pilots.Count}/{pilots.Count} sent")
                : CommandResult.Cancelled());
        }
    }

    private static StarMap SampleStarMap() => new(42,
    [
        new(30004759, "1DQ1-A", "Delve", -0.4, 0, 0),
        new(30004735, "T5ZI-S", "Delve", -0.1, 0, -14),
        new(30004760, "8WA-Z6", "Delve", -0.6, -6, 6),
        new(30004762, "N-8YET", "Delve", -0.9, 0, 6),
        new(30004765, "MO-GZ5", "Delve", -0.7, -6, 0),
        new(30004730, "D-W7F0", "Delve", -0.1, 4, -20),
        new(30004761, "5BTK-M", "Delve", -0.7, -6, 12),
        new(30004764, "3-DMQT", "Delve", -1, 0, 12),
        new(30004731, "JP4-AA", "Delve", -0.1, 8, -12),
        new(30004732, "FM-JK5", "Delve", -0.2, 14, -6),
        new(30004736, "4X0-8B", "Delve", -0.2, 8, -6),
        new(31000005, "Thera", "G-R00031", -1, 95, -10, false)
    ],
    [
        new(30004735, 30004759), new(30004759, 30004760), new(30004759, 30004762),
        new(30004759, 30004765), new(30004760, 30004765), new(30004760, 30004761),
        new(30004762, 30004764), new(30004730, 30004735), new(30004730, 30004731),
        new(30004731, 30004732), new(30004731, 30004736), new(30004732, 30004736)
    ]);
}
