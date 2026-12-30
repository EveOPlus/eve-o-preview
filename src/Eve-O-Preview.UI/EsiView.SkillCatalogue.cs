using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using static EveOPreview.UI.WorkspaceTheme;

namespace EveOPreview.UI;

public sealed partial class EsiView
{
    private readonly ScrollViewer _skillList = SkillScroll();
    private readonly Grid _skillRows = new();

    private void RenderCatalogue(bool resetScroll = false)
    {
        if (_disposed || _choices.Tab != Section.Skills || _choices.SkillCharacter is not long id ||
            !_rows.TryGetValue(id, out var row) || !_training.TryGetValue(id, out var data)) return;

        _catalogue.Children.Clear();
        var heading = SkillText(L("Skill catalogue"), 16, bold: true);
        if (!row.Character.CanReadSkills || data.Skills == null)
        {
            _catalogue.Children.Add(heading);
            _catalogue.Children.Add(Label(!row.Character.CanReadSkills ? "Skill access required" :
                data.SkillsFailed ? "Could not load skills." : "Loading…", 13, false, _theme.Muted));
            return;
        }

        var total = SkillText(Number(data.Skills.TotalSp), 14, SkillGold, true);
        total.Name = "esi-skill-total";
        var totalLabel = SkillText(L("Total skill points"), 12, _theme.Muted);
        totalLabel.Margin = new(6, 0, 0, 0);
        _catalogue.Children.Add(SkillLine("*,Auto,Auto", heading, total, totalLabel));
        if (_catalogLoading) return;

        var unknown = _learned.Keys.Where(key => !_definitions.ContainsKey(key))
            .Select(key => new EsiSkillDefinition(key, $"#{key}", 0, L("Unknown skills"), 0));
        var definitions = _definitions.Values.Concat(unknown).ToArray();
        var groups = definitions.GroupBy(s => s.GroupId).ToArray();
        if (_choices.SkillGroup == null || !groups.Any(g => g.Key == _choices.SkillGroup))
            _choices.SkillGroup = groups.FirstOrDefault(g => g.Any(s => _learned.ContainsKey(s.SkillId)))?.Key ?? groups.FirstOrDefault()?.Key;

        bool Matches(EsiSkillDefinition skill) => _choices.SkillFilter switch
        {
            1 => _learned.GetValueOrDefault(skill.SkillId)?.TrainedLevel > 0,
            2 => (_learned.GetValueOrDefault(skill.SkillId)?.TrainedLevel ?? 0) == 0,
            3 => _queuedLevels.ContainsKey(skill.SkillId),
            _ => true
        };
        string query = _choices.SkillSearch.Trim();
        bool searching = query.Length > 0;
        bool MatchesSearch(EsiSkillDefinition skill) => !searching || _localization.Contains(skill.Name, query)
            || _localization.Contains(skill.GroupName, query) || skill.SkillId.ToString().Contains(query, StringComparison.Ordinal);
        var panel = new Grid();
        int rows = (groups.Length + _groupColumns - 1) / _groupColumns;
        for (int i = 0; i < _groupColumns; i++) panel.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        for (int i = 0; i < rows; i++) panel.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (int i = 0; i < groups.Length; i++)
        {
            var group = groups[i];
            int count = group.Count();
            int trained = group.Sum(skill => _learned.GetValueOrDefault(skill.SkillId)?.TrainedLevel ?? 0);
            bool enabled = group.Any(s => Matches(s) && MatchesSearch(s));
            var button = GroupButton(group.First(), count, trained, !searching && _choices.SkillGroup == group.Key);
            if (!enabled) button.Opacity = .5;
            Grid.SetColumn(button, i / rows);
            Grid.SetRow(button, i % rows);
            panel.Children.Add(button);
        }
        _catalogue.Children.Add(panel);
        _catalogue.Children.Add(SkillRule());

        var items = definitions.Where(s => (searching || s.GroupId == _choices.SkillGroup) && Matches(s) && MatchesSearch(s))
            .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        var list = _skillRows;
        list.Children.Clear();
        list.ColumnDefinitions.Clear();
        list.RowDefinitions.Clear();
        int columns = _skillListColumns;
        int perColumn = (items.Length + columns - 1) / columns;
        for (int i = 0; i < columns; i++) list.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        for (int i = 0; i < perColumn; i++) list.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (int i = 0; i < items.Length; i++)
        {
            var entry = SkillRow(items[i]);
            Grid.SetColumn(entry, i / perColumn);
            Grid.SetRow(entry, i % perColumn);
            list.Children.Add(entry);
        }
        if (resetScroll) _skillList.Offset = default;
        _skillList.Height = 224;
        _skillList.Content = items.Length == 0 ? Label("No matches", 13, false, _theme.Muted) : list;
        _catalogue.Children.Add(_skillList);
    }

    private Button GroupButton(EsiSkillDefinition group, int count, int trained, bool selected)
    {
        string name = group.GroupName;
        var icon = new Border { Background = Brush(_theme.Name == "Light" ? "#E0E5EE" : "#242938"),
            Child = EsiSkillIcons.Create(name, Brush(_theme.Text)) };
        var label = SkillText(name, 12, selected ? SkillGold : _theme.Text, selected);
        label.Margin = new(5, 0, 3, 0);
        var number = SkillText(Number(count), 11, _theme.Muted);
        number.Margin = new(3, 0, 3, 0);
        var line = SkillLine("24,*,Auto", icon, label, number);
        var progress = RatioBar((double)trained / (count * 5), _theme.Name == "Light" ? "#EDE2C1" : "#403D32");
        var content = new Grid { Children = { progress, line } };
        var button = new Button
        {
            Name = $"esi-skill-group-{group.GroupId}", Content = content,
            Background = Brush(selected ? (_theme.Name == "Light" ? "#F9F1DB" : "#302D26") : _theme.Inset),
            BorderBrush = selected ? Brush(SkillGold) : Brushes.Transparent, BorderThickness = new(1),
            Padding = new(0), Margin = new(0, 0, 5, 3), Height = 26, MinHeight = 0, CornerRadius = new(2),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch
        };
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, $"{name}  ·  {Number(count)} {L("Skills")}  ·  {trained * 100 / (count * 5)}%");
        button.Click += (_, _) =>
        {
            _choices.SkillGroup = group.GroupId;
            _choices.SkillSearch = "";
            _skillSearch.Text = "";
            RenderCatalogue(true);
            Dispatcher.UIThread.Post(() =>
            {
                if (!_disposed && _choices.Tab == Section.Skills)
                    _catalogue.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Name == button.Name)?.Focus();
            }, DispatcherPriority.Loaded);
        };
        return button;
    }

    private Border SkillRow(EsiSkillDefinition skill)
    {
        var known = _learned.GetValueOrDefault(skill.SkillId);
        int trained = known?.TrainedLevel ?? 0, active = known?.ActiveLevel ?? 0;
        int target = _queuedLevels.GetValueOrDefault(skill.SkillId);
        var name = SkillText(skill.Name, 12, trained > 0 || target > 0 ? _theme.Text : _theme.Muted);
        var next = _schedule?.Entries.FirstOrDefault(entry => entry.SkillId == skill.SkillId);
        var duration = next == null ? null : _schedule!.DurationOf(next);
        var level = duration is { } time ? SkillText(EsiTrainingQueue.Duration(time), 11, TrainingColor)
            : SkillText(trained == 0 ? "" : Roman(trained), 11, trained == 5 ? SkillGold : _theme.Muted);
        level.Margin = new(4, 0, 4, 0);
        var entry = new Border
        {
            Name = $"esi-skill-{skill.SkillId}", Margin = new(0, 0, 5, 2), Padding = new(4, 0), Height = 26,
            Background = Brush(_schedule?.Active?.SkillId == skill.SkillId ? _theme.AccentSurface : _theme.Inset),
            Child = SkillLine("51,*,Auto", Levels(trained, target, active), name, level)
        };
        string caption = skill.Rank > 0 ? $"{skill.Name}  ({skill.Rank}×)" : skill.Name;
        string info = $"{caption}\n{L("Trained level")}  {trained}  ·  {L("Active level")}  {active}\n{Number(known?.Points ?? 0)} {L("Skill points")}";
        ToolTip.SetTip(entry, info);
        AutomationProperties.SetName(entry, info);
        return entry;
    }

    private static Grid RatioBar(double fraction, string color)
    {
        fraction = Math.Clamp(fraction, 0, 1);
        var bar = new Grid { IsHitTestVisible = false };
        bar.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(fraction, GridUnitType.Star)));
        bar.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1 - fraction, GridUnitType.Star)));
        bar.Children.Add(new Border { Background = Brush(color) });
        return bar;
    }
}
