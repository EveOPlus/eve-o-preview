using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using static EveOPreview.UI.WorkspaceTheme;

namespace EveOPreview.UI;

public sealed partial class EsiView
{
    private string TrainingColor => _theme.Name == "Light" ? "#096D86" : "#70D8EB";
    private string SkillGold => _theme.Name == "Light" ? "#815D0F" : "#E1CC8C";
    private string Number(long points) => points.ToString("N0", CultureInfo.GetCultureInfo(_localization.Code));
    private static string Roman(int level) => level switch { 1 => "I", 2 => "II", 3 => "III", 4 => "IV", 5 => "V", _ => "0" };

    private readonly ComboBox _skillCharacter = new() { Name = "esi-skill-character", Width = 218, FontSize = 13 };
    private readonly ComboBox _skillFilter = new() { Name = "esi-skill-filter", MinWidth = 124, FontSize = 12 };
    private readonly Grid _skillColumns = new() { RowDefinitions = new("Auto,Auto") };
    private readonly StackPanel _skillsBody = new() { Spacing = 10 };
    private readonly StackPanel _catalogue = new() { Spacing = 9 }, _queue = new() { Spacing = 9 };
    private TextBlock _skillsEmpty = null!;
    private TextBox _skillSearch = null!;
    private Button _refreshSkills = null!;
    private int _groupColumns, _skillListColumns;
    private bool _stacked;
    private readonly Dictionary<long, EsiSkillDefinition> _definitions = new();
    private int? _catalogBuild;
    private bool _catalogLoading;
    private TextBlock _catalogStatus = null!;
    private EsiTrainingQueue? _schedule;
    private readonly Dictionary<long, EsiSkill> _learned = new();
    private Dictionary<long, int> _queuedLevels = new();
    private long? _cataloguePilot;

    private Control BuildSkills()
    {
        _skillsEmpty = Label("", 13, false, _theme.Muted);
        _skillsEmpty.IsVisible = false;
        AutomationProperties.SetName(_skillCharacter, L("Character"));
        _skillCharacter.SelectionChanged += (_, _) =>
        {
            int index = _skillCharacter.SelectedIndex;
            if (_settingPilot || index < 0 || index >= _pilots.Length) return;
            _choices.SkillCharacter = _pilots[index].CharacterId;
            if (!_exportingSkills) ShowExportStatus("");
            UpdateExportButtons();
            _renderedPilot = null;
            UpdateTraining();
        };
        _skillSearch = Search("esi-skill-search", "Skills", _choices.SkillSearch);
        _skillSearch.Width = 170;
        _skillSearch.Margin = new(0, 0, 8, 4);
        _skillSearch.TextChanged += (_, _) =>
        {
            _choices.SkillSearch = _skillSearch.Text ?? "";
            RenderCatalogue(true);
        };
        _skillFilter.ItemsSource = new[] { L("All skills"), L("Trained skills"), L("Untrained skills"), L("Queued skills") };
        _skillFilter.SelectedIndex = _choices.SkillFilter;
        _skillFilter.Margin = new(0, 0, 8, 4);
        AutomationProperties.SetName(_skillFilter, L("Skill catalogue"));
        _skillFilter.SelectionChanged += (_, _) =>
        {
            if (_skillFilter.SelectedIndex < 0) return;
            _choices.SkillFilter = _skillFilter.SelectedIndex;
            RenderCatalogue(true);
        };
        _refreshSkills = Action("Refresh", "esi-skills-refresh", () => UpdateTraining(true));
        _refreshSkills.Margin = new(0, 0, 8, 4);
        _skillCharacter.Margin = new(0, 0, 12, 4);
        var tools = new WrapPanel { Children = { _skillCharacter, _skillFilter, _skillSearch, _refreshSkills } };
        AddSkillExports(tools);
        _skillsBody.Children.Add(tools);
        _skillsBody.Children.Add(_exportStatus);
        _catalogStatus = Label("", 12, false, _theme.Muted);
        _catalogStatus.Name = "esi-skill-data-status";
        _catalogStatus.IsVisible = false;
        _skillsBody.Children.Add(_catalogStatus);
        _skillColumns.Children.Add(_catalogue);
        _skillColumns.Children.Add(_queue);
        ArrangeSkills(900);
        _skillColumns.SizeChanged += (_, _) => ArrangeSkills(_skillColumns.Bounds.Width);
        _skillsBody.Children.Add(_skillColumns);
        _skillsBody.IsVisible = false;
        return new StackPanel { Children = { _skillsEmpty, _skillsBody } };
    }

    private void ArrangeSkills(double width)
    {
        if (width <= 0) return;
        bool stack = width < 820;
        double left = stack ? width : (width - 22) * .635;
        int groups = left >= 540 ? 3 : left >= 340 ? 2 : 1;
        int columns = left >= 506 ? 2 : 1;
        if (_stacked == stack && _groupColumns == groups && _skillListColumns == columns) return;
        (_stacked, _groupColumns, _skillListColumns) = (stack, groups, columns);
        _skillColumns.ColumnDefinitions = new(stack ? "*" : "63.5*,22,36.5*");
        Grid.SetColumn(_queue, stack ? 0 : 2);
        Grid.SetRow(_queue, stack ? 1 : 0);
        _queue.Margin = stack ? new(0, 16, 0, 0) : default;
        if (_renderedPilot != null) RenderSkills();
    }

    private void UpdateCatalog(bool refresh)
    {
        var build = _snapshot.StaticDataBuild;
        if (_catalogBuild == build && (!refresh || _catalogLoading || _definitions.Count > 0)) return;
        _catalogBuild = build;
        _definitions.Clear();
        _cataloguePilot = _renderedPilot = null;
        _catalogLoading = build.HasValue;
        if (build.HasValue) _ = LoadCatalogAsync(build.Value);
    }

    private async Task LoadCatalogAsync(int build)
    {
        IReadOnlyList<EsiSkillDefinition> skills;
        try { skills = await _esi.GetSkillCatalogAsync(_trainingStop.Token); }
        catch (OperationCanceledException) when (_disposed) { return; }
        catch (Exception) { skills = []; }
        if (_disposed || _catalogBuild != build) return;
        _catalogLoading = false;
        foreach (var skill in skills) _definitions[skill.SkillId] = skill;
        _cataloguePilot = _renderedPilot = null;
        if (_choices.SkillGroup == 0) _choices.SkillGroup = null;
        RenderSkills();
    }

    private void RenderSkills()
    {
        if (_disposed || _choices.Tab != Section.Skills || _choices.SkillCharacter is not long id ||
            !_rows.TryGetValue(id, out var row) || !_training.TryGetValue(id, out var data)) return;
        var pilot = row.Character;
        var now = DateTimeOffset.UtcNow;
        _catalogStatus.IsVisible = (pilot.CanReadSkills || pilot.CanReadQueue) && _definitions.Count == 0;
        _catalogStatus.Text = L(_catalogLoading ? "Loading…" : !_canDownloadStaticData ? "Static data unavailable."
            : _catalogBuild.HasValue ? "Saved static data is unavailable. Download it again."
            : "Download static data for skill names and groups.");
        _renderedPilot = id;
        _nextQueueTick = now.AddMinutes(1);
        _refreshSkills.IsEnabled = (pilot.CanReadQueue || pilot.CanReadSkills) && !data.ReadingQueue && !data.ReadingSkills;
        _skillFilter.IsEnabled = _skillSearch.IsEnabled = pilot.CanReadSkills && data.Skills != null;
        _schedule = pilot.CanReadQueue && data.Queue != null ? new EsiTrainingQueue(data.Queue, now) : null;
        if (_schedule?.Active?.FinishDate is { } finish && finish < _nextQueueTick) _nextQueueTick = finish;
        _queuedLevels = _schedule?.Entries.GroupBy(x => x.SkillId).ToDictionary(g => g.Key, g => g.Max(x => x.FinishedLevel)) ?? new();
        _learned.Clear();
        if (pilot.CanReadSkills && data.Skills != null)
            foreach (var skill in data.Skills.Skills) _learned[skill.SkillId] = skill;

        if (_cataloguePilot != id)
        {
            _cataloguePilot = id;
            if (_choices.SkillGroup == null && _schedule?.Active is { } active)
                _choices.SkillGroup = _definitions.GetValueOrDefault(active.SkillId)?.GroupId;
            _skillList.Offset = _queueList.Offset = default;
        }
        RenderCatalogue();
        RenderQueue(pilot, data);
    }

    private TextBlock SkillText(string text, double size = 12, string? color = null, bool bold = false)
    {
        var label = Label("", size, bold, color);
        label.Text = text;
        label.TextWrapping = TextWrapping.NoWrap;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        return label;
    }

    private Border SkillRule() => new() { Height = 1, Background = Brush(_theme.Border) };

    private static Grid SkillLine(string columns, params Control[] controls)
    {
        var grid = new Grid { ColumnDefinitions = new(columns) };
        for (int i = 0; i < controls.Length; i++)
        {
            Grid.SetColumn(controls[i], i);
            grid.Children.Add(controls[i]);
        }
        return grid;
    }

    private static ScrollViewer SkillScroll() => new()
    {
        AllowAutoHide = false,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };

    private Control Levels(int trained, int queued, int active)
    {
        var marks = new StackPanel
        {
            Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.LeftToRight,
            VerticalAlignment = VerticalAlignment.Center, Spacing = 2
        };
        for (int i = 1; i <= 5; i++)
        {
            bool empty = trained == 0 && queued < i && active == 0;
            string color = i <= trained ? (i <= active ? _theme.Text : SkillGold)
                : i <= queued || i <= active ? TrainingColor : _theme.Muted;
            marks.Children.Add(new Border { Background = Brush(color), Width = 7, Height = empty ? 4 : 9,
                Opacity = i > Math.Max(active, Math.Max(trained, queued)) ? .34 : 1 });
        }
        return marks;
    }
}
