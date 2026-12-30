namespace EveOPreview.UI;

/// <summary>A point-in-time view of a cached queue. ESI can retain completed levels until the next login.</summary>
public sealed class EsiTrainingQueue
{
    private readonly DateTimeOffset _now;

    public IReadOnlyList<EsiQueueEntry> Entries { get; }
    public EsiQueueEntry? Active { get; }
    public TimeSpan? Remaining { get; }
    public long? PointsRemaining { get; }

    public EsiTrainingQueue(IReadOnlyList<EsiQueueEntry> entries, DateTimeOffset now)
    {
        _now = now;
        Entries = Array.AsReadOnly(entries.Where(e => e.FinishDate is null || e.FinishDate > now)
            .OrderBy(e => e.QueuePosition).ToArray());
        // A paused or future first entry must not be skipped to infer training from a later one.
        if (Entries.FirstOrDefault() is { FinishDate: { } finish } first &&
            (first.StartDate is null || first.StartDate <= now))
        {
            Active = first;
            if (Entries[^1].FinishDate is { } end && end >= finish)
                Remaining = end - now;
        }
        PointsRemaining = CountPoints();
    }

    public TimeSpan? DurationOf(EsiQueueEntry item)
    {
        if (item.FinishDate is not { } finish) return null;
        if (finish <= _now) return TimeSpan.Zero;
        if (item == Active) return finish - _now;
        return item.StartDate is { } start && start >= _now && start < finish ? finish - start : null;
    }

    public double ProgressOf(EsiQueueEntry item)
    {
        if (item.FinishDate is not { } finish) return 0;
        if (finish <= _now) return 1;
        if (item != Active || item.StartDate is not { } start) return 0;
        return (_now - start).Ticks / (double)(finish - start).Ticks;
    }

    private long? CountPoints()
    {
        long total = 0;
        foreach (var item in Entries)
        {
            if ((item.TrainingStartSp ?? item.LevelStartSp) is not { } start ||
                item.LevelEndSp is not { } end || start < 0 || end < start) return null;
            long points = end - start;
            if (item == Active && item.StartDate is { } began && item.FinishDate is { } finish)
            {
                // Only subtract whole points already earned. Integer ticks avoid rounding up at a boundary.
                long earned = (long)((Int128)points * (_now - began).Ticks / (finish - began).Ticks);
                points -= earned;
            }
            if (points > long.MaxValue - total) return null;
            total += points;
        }
        return total;
    }

    public static string Duration(TimeSpan duration)
    {
        if (duration < TimeSpan.FromMinutes(1)) return "<1m";
        if (duration.Days > 0) return FormattableString.Invariant($"{duration.Days}d {duration.Hours}h {duration.Minutes}m");
        if (duration.Hours > 0) return FormattableString.Invariant($"{duration.Hours}h {duration.Minutes}m");
        return FormattableString.Invariant($"{duration.Minutes}m");
    }
}
