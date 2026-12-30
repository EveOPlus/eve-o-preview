using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace EveOPreview.UI;

public sealed partial class WorkspaceView
{
    private bool _staticDataPromptShown;
    private Action? _refreshStaticData;
    private IWorkspaceStaticData? StaticData => _backend is IWorkspaceStaticData { StaticDataAvailable: true } data ? data : null;

    internal void OpenStaticData()
    {
        if (_disposed || _theme.Legacy || StaticData == null) return;
        _staticDataPromptShown = true;
        Navigate("Overview");
        // Clearing settings search can recreate the Overview before layout. Focus its current action.
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || _theme.Legacy || _pageId != "Overview" || _query.Length != 0) return;
            var card = _page.Children.FirstOrDefault(c => c.Name == "static-data");
            card?.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsVisible && b.IsEnabled)?.Focus();
            card?.BringIntoView();
        }, DispatcherPriority.Background);
    }

    private bool MatchesStaticDataSearch(string[] words)
    {
        if (_theme.Legacy || StaticData == null) return false;
        var labels = $"FC static data SDE download / update game data {L("FC static data")} {L("Download")} {L("Update")} {L("Download / update")} {L("Cancel download")}";
        return words.Any(word => _localization.Contains(labels, word)) && words.All(word =>
            _localization.Contains($"{labels} Overview ESI Augments skills {L("Overview")} {L("Augments")} {L("Skills")}", word));
    }

    private Control StaticDataCard(IWorkspaceStaticData data)
    {
        var status = Text("", 12, _theme.Muted);
        status.Name = "static-data-status";
        var progress = new ProgressBar { Name = "static-data-progress", Minimum = 0, Maximum = 1, Height = 5 };
        AutomationProperties.SetName(progress, L("FC static data"));
        var details = new StackPanel { Spacing = 5, Children = { Text("FC static data", 14, bold: true), status, progress } };
        var download = ActionButton("Download", async () => await UpdateStaticDataAsync(data), "static-data-download");
        var cancel = ActionButton("Cancel download", data.CancelStaticDataUpdate, "static-data-cancel");
        var buttons = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { download, cancel } };
        Grid.SetColumn(buttons, 1);
        var card = Card(new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 12, Children = { details, buttons } });
        card.Name = "static-data";

        _refreshStaticData = () =>
        {
            var state = data.ReadStaticData();
            status.Text = state.Localize(L) + (state.Build is { } build
                ? "\n" + F($"Build {build} · {state.Datasets} datasets · {state.Records:N0} records · {state.StoredBytes / 1048576d:N0} MB on disk") : "");
            download.Content = L(state.Build.HasValue ? "Update" : "Download");
            download.IsEnabled = !state.Busy;
            cancel.IsVisible = progress.IsVisible = state.Busy;
            progress.IsIndeterminate = state.Busy && state.Progress == null;
            progress.Value = state.Progress ?? 0;
        };
        _refreshStaticData();
        return card;
    }

    private void OnStaticDataChanged()
    {
        if (_refreshStaticData != null) Dispatcher.UIThread.Post(() => _refreshStaticData?.Invoke());
    }

    private async Task UpdateStaticDataAsync(IWorkspaceStaticData data)
    {
        if (_disposed || data.ReadStaticData().Busy) return;
        _staticDataPromptShown = true;
        // This action has its own busy state so navigation and cancellation remain available.
        CommandResult result;
        try
        {
            var update = data.UpdateStaticDataAsync();
            _refreshStaticData?.Invoke();
            result = await update;
        }
        catch { result = CommandResult.Error("The static data update failed. Please retry."); }
        if (_disposed) return;
        _refreshStaticData?.Invoke();
        if (_pageId != "Overview" || _theme.Legacy || _query.Length != 0) return;
        _lastResult = result;
        _message = result.Message;
        _messageError = !result.Success;
        UpdateFooter();
    }

    private void OfferStaticDataDownload()
    {
        if (_disposed || _theme.Legacy || _staticDataPromptShown || _confirmation is not null
            || StaticData is not { } data || data.ReadStaticData() is { Build: not null } or { Busy: true }) return;
        if (_pageId is not ("Dps" or "Characters" or "HunterMap") && (_backend is not IWorkspaceCombatLogs logs || !logs.ReadLogSettings().Enabled)) return;
        _staticDataPromptShown = true;
        Confirm("Download FC static data?", "Static data provides skill names, item lookups and combat simulation. You can download it later in Overview.",
            "Download", () =>
            {
                OpenStaticData();
                return UpdateStaticDataAsync(data);
            });
    }
}
