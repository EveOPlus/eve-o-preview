using Avalonia.Automation;
using Avalonia.Controls;
using static EveOPreview.UI.WorkspaceTheme;

namespace EveOPreview.UI;

public sealed partial class EsiView
{
    private Button _exportSkills = null!, _exportAllSkills = null!;
    private TextBlock _exportStatus = null!;
    private bool _exportingSkills;

    private void AddSkillExports(WrapPanel tools)
    {
        _exportSkills = Action("Export", "esi-skills-export", () => _ = ExportSkillsAsync(false));
        _exportAllSkills = Action("Export all", "esi-skills-export-all", () => _ = ExportSkillsAsync(true));
        _exportSkills.Margin = new(0, 0, 8, 4);
        _exportAllSkills.Margin = new(0, 0, 0, 4);
        tools.Children.Add(_exportSkills);
        tools.Children.Add(_exportAllSkills);
        _exportStatus = Label("");
        _exportStatus.Name = "esi-skills-export-status";
        _exportStatus.IsVisible = false;
        AutomationProperties.SetLiveSetting(_exportStatus, AutomationLiveSetting.Polite);
    }

    private void UpdateExportButtons()
    {
        bool ready = !_exportingSkills && !_snapshot.Loading;
        _exportSkills.IsEnabled = ready && _pilots.Any(p => p.CharacterId == _choices.SkillCharacter && p.CanReadSkills);
        _exportAllSkills.IsEnabled = ready && _pilots.Any(p => p.CanReadSkills);
    }

    private async Task ExportSkillsAsync(bool all)
    {
        if (_disposed || _exportingSkills || _choices.SkillCharacter is not long id || !_rows.TryGetValue(id, out var row)) return;
        var selected = row.Character;
        _exportingSkills = true;
        UpdateExportButtons();
        ShowExportStatus(L("Exporting skills…"));
        try
        {
            var result = await _esi.ExportSkillsAsync(all ? null : selected.CharacterId,
                TopLevel.GetTopLevel(this)?.StorageProvider, _trainingStop.Token);
            if (_disposed) return;
            if (result == null) ShowExportStatus("");
            else if (result.Exported == 0) ShowExportStatus(L("No skill lists could be loaded."), true);
            else
            {
                string summary = L("Skills exported.");
                if (!all && selected.CharacterId != _choices.SkillCharacter) summary = selected.Name + " · " + summary;
                if (result.Skipped.Count > 0)
                    summary = _localization.Format($"Exported {result.Exported} of {result.Exported + result.Skipped.Count} characters.")
                        + " " + _localization.Format($"Skipped {string.Join(", ", result.Skipped)}");
                if (result.UnavailableQueues.Count > 0)
                    summary += " · " + _localization.Format($"Training queue unavailable for {string.Join(", ", result.UnavailableQueues)}.");
                ShowExportStatus(summary, result.Skipped.Count > 0 || result.UnavailableQueues.Count > 0);
            }
        }
        catch (OperationCanceledException) { ShowExportStatus(""); }
        catch (InvalidDataException) { ShowExportStatus(L("Choose a different JSON file outside the profiles folder."), true); }
        catch (Exception) { ShowExportStatus(L("Could not save the skills file."), true); }
        finally
        {
            _exportingSkills = false;
            if (!_disposed) UpdateExportButtons();
        }
    }

    private void ShowExportStatus(string text, bool warning = false)
    {
        if (_disposed) return;
        _exportStatus.Text = text;
        _exportStatus.Foreground = Brush(warning ? SkillGold : _theme.Accent);
        _exportStatus.IsVisible = text.Length != 0;
    }
}
