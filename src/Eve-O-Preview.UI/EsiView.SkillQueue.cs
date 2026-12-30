using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static EveOPreview.UI.WorkspaceTheme;

namespace EveOPreview.UI;

public sealed partial class EsiView
{
    private readonly ScrollViewer _queueList = SkillScroll();
    private readonly StackPanel _queueRows = new() { Spacing = 2 };

    private void RenderQueue(EsiCharacter pilot, PilotTraining data)
    {
        _queue.Children.Clear();
        var title = SkillText(L("Training queue"), 16, bold: true);
        var count = SkillText(_schedule == null ? "" : Number(_schedule.Entries.Count), 13, _theme.Muted);
        _queue.Children.Add(SkillLine("*,Auto", title, count));
        if (_schedule == null)
        {
            _queue.Children.Add(Label(!pilot.CanReadQueue ? "Queue access required" :
                data.QueueFailed ? "Could not load training queue." : "Loading…", 13, false, _theme.Muted));
        }
        else if (_schedule.Entries.Count == 0)
            _queue.Children.Add(Label("No skills in queue", 13, false, _theme.Muted));
        else
        {
            _queueRows.Children.Clear();
            foreach (var entry in _schedule.Entries) _queueRows.Children.Add(QueueRow(_schedule, entry));
            _queueList.Height = Math.Min(_stacked ? 294 : 324, _queueRows.Children.Count * 27);
            _queueList.Content = _queueRows;
            _queue.Children.Add(_queueList);
        }
        if (pilot.CanReadSkills && data.Skills?.UnallocatedSp is long spare)
        {
            var available = Label("", 12, false, TrainingColor);
            available.Text = $"{Number(spare)}  {L("Unallocated skill points")}";
            available.TextAlignment = TextAlignment.Center;
            _queue.Children.Add(new Border { Background = Brush(_theme.Inset), Padding = new(6, 8), Child = available });
        }
        if (_schedule == null || _schedule.Entries.Count == 0) return;
        _queue.Children.Add(SkillRule());
        if (_schedule.Remaining is { } remaining)
        {
            var total = SkillText(EsiTrainingQueue.Duration(remaining), 17, _theme.Text, true);
            total.Name = "esi-queue-duration";
            _queue.Children.Add(SkillLine("*,Auto", SkillText(L("Training time"), 12, _theme.Muted), total));
            _queue.Children.Add(QueueTimeline(_schedule));
        }
        else if (_schedule.Entries[0].FinishDate == null)
            _queue.Children.Add(Label("Training paused", 13, true, SkillGold));
        if (_schedule.PointsRemaining is long points)
        {
            var sp = Label("", 12, false, _theme.Muted);
            sp.Text = $"{Number(points)}  {L("Skill points in queue")}";
            _queue.Children.Add(sp);
        }
    }

    private string QueueName(EsiQueueEntry item) =>
        $"{_definitions.GetValueOrDefault(item.SkillId)?.Name ?? $"#{item.SkillId}"}  {Roman(item.FinishedLevel)}";

    private Border QueueRow(EsiTrainingQueue queue, EsiQueueEntry item)
    {
        bool active = queue.Active == item;
        int trained = _learned.GetValueOrDefault(item.SkillId)?.TrainedLevel ?? 0;
        string caption = QueueName(item);
        string duration = queue.DurationOf(item) is { } span ? EsiTrainingQueue.Duration(span) : "";
        var time = SkillText(duration, 11, active ? TrainingColor : _theme.Muted, active);
        time.Margin = new(4, 0, 0, 0);
        var line = SkillLine("51,*,Auto", Levels(trained, item.FinishedLevel, trained),
            SkillText(caption, 12, bold: active), time);
        var content = new Grid();
        if (active)
        {
            content.Children.Add(new TrainingPattern(Brush(TrainingColor)));
            var progress = RatioBar(queue.ProgressOf(item), TrainingColor);
            progress.Height = 2;
            progress.VerticalAlignment = VerticalAlignment.Bottom;
            content.Children.Add(progress);
        }
        content.Children.Add(line);
        var row = new Border
        {
            Name = $"esi-queue-{item.QueuePosition}", Height = 25, Padding = new(4, 0),
            Background = active ? Brush(_theme.AccentSurface) : Brushes.Transparent, Child = content
        };
        var detail = $"{caption}  {duration}";
        ToolTip.SetTip(row, detail);
        AutomationProperties.SetName(row, detail);
        return row;
    }

    private Grid QueueTimeline(EsiTrainingQueue queue)
    {
        var bar = new Grid { Height = 8, FlowDirection = FlowDirection.LeftToRight };
        int i = 0;
        foreach (var item in queue.Entries)
        {
            if (queue.DurationOf(item) is not { } duration || duration <= TimeSpan.Zero) continue;
            bar.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(duration.TotalSeconds, GridUnitType.Star)));
            var segment = new Border
            {
                Background = Brush(item == queue.Active ? TrainingColor : i % 2 == 0 ? _theme.Muted : _theme.Text),
                Opacity = item == queue.Active ? 1 : .68
            };
            ToolTip.SetTip(segment, $"{QueueName(item)}  {EsiTrainingQueue.Duration(duration)}");
            Grid.SetColumn(segment, i++);
            bar.Children.Add(segment);
        }
        bar.IsVisible = i > 0;
        return bar;
    }

    private sealed class TrainingPattern(IBrush color) : Control
    {
        public override void Render(DrawingContext context)
        {
            using var clip = context.PushClip(new Rect(Bounds.Size));
            using var opacity = context.PushOpacity(.12);
            var pen = new Pen(color, 5);
            for (int x = 0; x < Bounds.Width; x += 18)
            {
                var middle = new Point(x + 10, Bounds.Height / 2);
                context.DrawLine(pen, new Point(x, 0), middle);
                context.DrawLine(pen, middle, new Point(x, Bounds.Height));
            }
        }
    }
}
