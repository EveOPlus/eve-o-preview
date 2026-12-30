using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace EveOPreview.UI.Smoke;

internal static partial class Program
{
    private static int CheckStaticData(string output)
    {
        int renders = 0;
        foreach (string theme in new[] { "Dark", "Light" })
        {
            var backend = new CombatBackend();
            backend.ExecuteAsync(new("theme", Value: theme)).GetAwaiter().GetResult();
            var esi = new EsiBackend();
            esi.Data = esi.Data with { Loading = false, StaticDataBuild = backend.ReadStaticData().Build };
            using var view = new WorkspaceView(backend, [EsiView.CreateModule(esi), CombatLogView.CreateModule()]);
            var window = new Window { Width = 784, Height = 581, Content = view };
            window.Show(); Flush();
            Require(FindControl<TextBlock>(view, "static-data-status").Text!.Contains("102 datasets")
                && FindControl<Button>(view, "static-data-download").Content as string == "Update",
                "Overview should report the installed static data without downloading.");
            void CheckDestination(bool busy = false)
            {
                var button = FindControl<Button>(view, busy ? "static-data-cancel" : "static-data-download");
                Require(button.IsFocused && button.IsEffectivelyEnabled, "The shared action should have keyboard focus.");
                var card = FindControl<Border>(view, "static-data");
                var scroll = card.GetVisualAncestors().OfType<ScrollViewer>().First();
                var top = card.TranslatePoint(default, scroll);
                Require(top.HasValue && top.Value.Y >= -1 && top.Value.Y + card.Bounds.Height <= scroll.Bounds.Height + 1,
                    "The complete static data section must be scrolled into view.");
                Require(FindControl<TextBox>(view, "search-settings").Text == "", "Opening static data must clear search.");
            }

            foreach (string query in new[] { "SDE", "FC static data", "ESI download", "Augments static data", "Download / update", "Update" })
            {
                FindControl<TextBox>(view, "search-settings").Text = query; Flush();
                Require(!view.GetVisualDescendants().Any(c => c.Name == "search-module-Dps-data-setup"),
                    "Static data search should lead directly to the shared section.");
                Click(view, "search-static-data");
                CheckDestination();
            }
            Capture(window, Path.Combine(output, theme.ToLowerInvariant() + "-overview-static-data.png")); renders++;
            Click(view, "nav-Characters");
            Capture(window, Path.Combine(output, theme.ToLowerInvariant() + "-esi-static-data-link.png")); renders++;
            for (int tab = 0; tab < 3; tab++)
            {
                FindControl<TabControl>(view, "esi-tabs").SelectedIndex = tab; Flush();
                Click(view, "esi-static-data");
                CheckDestination();
                Click(view, "nav-Characters");
                Require(FindControl<TabControl>(view, "esi-tabs").SelectedIndex == tab, "ESI must retain the selected tab.");
            }
            Click(view, "esi-static-data");
            Require(backend.Downloads == 0, "Opening the shared section must never start a download.");
            Click(view, "static-data-download");
            Require(backend.Downloads == 1, "Download/update must reach the static data service.");
            Task.Run(backend.BeginStaticDownload).GetAwaiter().GetResult(); Flush();
            Require(!FindControl<Button>(view, "static-data-download").IsEnabled &&
                FindControl<ProgressBar>(view, "static-data-progress") is { IsVisible: true, Value: .5 },
                "A background progress event must disable duplicate starts and show progress.");
            Click(view, "nav-Characters");
            Click(view, "esi-static-data");
            CheckDestination(busy: true);
            Capture(window, Path.Combine(output, theme.ToLowerInvariant() + "-overview-static-progress.png")); renders++;
            Click(view, "static-data-cancel");
            Require(!backend.ReadStaticData().Busy && FindControl<TextBlock>(view, "static-data-status").Text!.Contains("cancelled")
                && FindControl<Button>(view, "static-data-download").IsEnabled && !FindControl<ProgressBar>(view, "static-data-progress").IsVisible,
                "Cancel should restore the offline state and leave retry available.");
            window.Close();
        }

        foreach (bool available in new[] { true, false })
        {
            var backend = new CombatBackend { StaticDataAvailable = available };
            backend.SaveLogSettingsAsync(backend.Settings with { Enabled = false }).GetAwaiter().GetResult();
            backend.SetStaticAvailable(false);
            var esi = SkillFixture();
            esi.Data = esi.Data with { StaticDataBuild = null, WarnOnTrainingImplants = true };
            using var view = new WorkspaceView(backend, [EsiView.CreateModule(esi), CombatLogView.CreateModule()]);
            var window = new Window { Width = 940, Height = 700, Content = view };
            window.Show(); Flush();
            bool Has(string name) => view.GetVisualDescendants().Any(control => control.Name == name);
            Require(Has("static-data") == available && !Has("accept-confirmation"), "Disabled logs should not prompt on startup.");
            if (available) Require(FindControl<Button>(view, "static-data-download").Content as string == "Download",
                "A missing local copy must offer Download.");
            Click(view, "nav-Characters");
            Require(Has("esi-static-data") == available && Has("accept-confirmation") == available,
                "A missing download should be offered on ESI only when a service is available.");
            if (available) Click(view, "cancel-confirmation");
            bool Message(string text) => view.GetVisualDescendants().OfType<TextBlock>()
                .Any(label => label.IsEffectivelyVisible && label.Text == text);
            FindControl<TabControl>(view, "esi-tabs").SelectedIndex = 1; Flush();
            Require(Message(available ? "Download FC static data in Overview." : "Static data unavailable."),
                "Alerts should direct users to Overview only when download is available.");
            FindControl<TabControl>(view, "esi-tabs").SelectedIndex = 2; Flush();
            Require(Message(available ? "Download static data for skill names and groups." : "Static data unavailable."),
                "Skills should only suggest downloading when a service is available.");
            Click(view, "nav-Dps");
            FindControl<TabControl>(view, "logs-tabs").SelectedIndex = 2; Flush();
            Require(Has("logs-static-data") == available && !Has("accept-confirmation") && backend.Downloads == 0,
                "Augments must respect both the earlier decision and the service capability.");
            FindControl<TextBox>(view, "search-settings").Text = "SDE"; Flush();
            Require(Has("search-static-data") == available, "Search should only offer usable static data controls.");
            window.Close();
        }
        return renders;
    }
}
