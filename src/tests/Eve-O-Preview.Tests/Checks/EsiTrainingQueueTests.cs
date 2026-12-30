using System;
using EveOPreview.UI;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed class EsiTrainingQueueTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void QueueUsesPositionAndCountsOnlyUnfinishedLevelsOfTheSameSkill()
    {
        var done = new EsiQueueEntry(3300, 0, 1, FinishDate: Now.AddHours(-2));
        var active = new EsiQueueEntry(3300, 1, 2, Now.AddMinutes(-90), Now.AddMinutes(30), 500, 250, 1415);
        var next = new EsiQueueEntry(3300, 2, 3, Now.AddMinutes(30), Now.AddHours(2), LevelStartSp: 1415, LevelEndSp: 8000);
        EsiQueueEntry[] cached = [next, done, active];
        var queue = new EsiTrainingQueue(cached, Now);

        Assert.Equal(new[] { active, next }, queue.Entries);
        Assert.Same(next, cached[0]);
        Assert.Same(active, queue.Active);
        Assert.Equal(TimeSpan.FromHours(2), queue.Remaining);
        Assert.Equal(TimeSpan.FromMinutes(30), queue.DurationOf(active));
        Assert.Equal(TimeSpan.FromMinutes(90), queue.DurationOf(next));
        Assert.Equal(0.75, queue.ProgressOf(active));
        Assert.Equal(0d, queue.ProgressOf(next));
        Assert.Equal(6814L, queue.PointsRemaining); // 229 left of the 915 resumed points, then 6585.
    }

    [Fact]
    public void CachedQueueAdvancesAtExactBoundariesAndEventuallyExpires()
    {
        var old = new EsiQueueEntry(3300, 0, 1, FinishDate: Now);
        var current = new EsiQueueEntry(3330, 1, 1, Now, Now.AddMinutes(3), LevelStartSp: 0, LevelEndSp: 300);
        EsiQueueEntry[] cached = [old, current];
        var start = new EsiTrainingQueue(cached, Now);
        Assert.Same(current, Assert.Single(start.Entries));
        Assert.Same(current, start.Active);
        Assert.Equal(0d, start.ProgressOf(current));
        Assert.Equal(300L, start.PointsRemaining);
        Assert.Equal(200L, new EsiTrainingQueue(cached, Now.AddMinutes(1)).PointsRemaining);
        Assert.Equal(1L, new EsiTrainingQueue(cached, Now.AddMinutes(3).AddTicks(-1)).PointsRemaining);

        var expired = new EsiTrainingQueue(cached, Now.AddMinutes(3));
        Assert.Empty(expired.Entries);
        Assert.Null(expired.Active);
        Assert.Null(expired.Remaining);
        Assert.Equal(0L, expired.PointsRemaining);
        Assert.Equal(1d, expired.ProgressOf(current));
        Assert.Equal(TimeSpan.Zero, expired.DurationOf(current));
        Assert.Equal(TimeSpan.FromMinutes(3), start.Remaining);
    }

    [Fact]
    public void EmptyPausedAndFutureQueuesHaveNoActiveCountdown()
    {
        var empty = new EsiTrainingQueue([], Now);
        Assert.Empty(empty.Entries);
        Assert.Null(empty.Active);
        Assert.Null(empty.Remaining);

        var paused = new EsiQueueEntry(3300, 0, 1, TrainingStartSp: 75, LevelEndSp: 250);
        var stopped = new EsiTrainingQueue([paused], Now);
        Assert.Null(stopped.Active);
        Assert.Null(stopped.Remaining);
        Assert.Null(stopped.DurationOf(paused));
        Assert.Equal(0d, stopped.ProgressOf(paused));
        Assert.Equal(175L, stopped.PointsRemaining);

        var future = new EsiQueueEntry(3330, 1, 1, Now.AddHours(1), Now.AddHours(3));
        var waiting = new EsiTrainingQueue([future], Now);
        Assert.Null(waiting.Active);
        Assert.Null(waiting.Remaining);
        Assert.Equal(TimeSpan.FromHours(2), waiting.DurationOf(future));
        Assert.Null(waiting.PointsRemaining);
        var blocked = new EsiTrainingQueue([paused, future with { StartDate = Now }], Now);
        Assert.Null(blocked.Active);
        Assert.Null(blocked.Remaining);
    }

    [Fact]
    public void MissingStartStillAllowsACountdownButUndatedTailHasNoEstimatedFinish()
    {
        var current = new EsiQueueEntry(3300, 0, 1, FinishDate: Now.AddMinutes(5), TrainingStartSp: 10, LevelEndSp: 250);
        var queue = new EsiTrainingQueue([current], Now);
        Assert.Same(current, queue.Active);
        Assert.Equal(TimeSpan.FromMinutes(5), queue.Remaining);
        Assert.Equal(queue.Remaining, queue.DurationOf(current));
        Assert.Equal(0d, queue.ProgressOf(current));
        Assert.Equal(240L, queue.PointsRemaining);

        var missingFinish = new EsiQueueEntry(3330, 1, 1, StartDate: Now.AddMinutes(5));
        var incomplete = new EsiTrainingQueue([current, missingFinish], Now);
        Assert.Same(current, incomplete.Active);
        Assert.Null(incomplete.Remaining);
        Assert.Null(incomplete.DurationOf(missingFinish));
        Assert.Null(incomplete.PointsRemaining);
    }

    [Fact]
    public void IncompleteInvertedOrOverflowingPointsNeverProduceAPartialTotal()
    {
        var item = new EsiQueueEntry(3300, 0, 1, LevelStartSp: 0, LevelEndSp: 250);
        Assert.Null(new EsiTrainingQueue([item with { LevelStartSp = null }], Now).PointsRemaining);
        Assert.Null(new EsiTrainingQueue([item with { LevelEndSp = null }], Now).PointsRemaining);
        Assert.Null(new EsiTrainingQueue([item with { TrainingStartSp = 251 }], Now).PointsRemaining);
        Assert.Null(new EsiTrainingQueue([item, item with { QueuePosition = 1, LevelEndSp = long.MaxValue }], Now).PointsRemaining);
    }

    [Theory]
    [InlineData(0, "<1m")]
    [InlineData(59, "<1m")]
    [InlineData(60, "1m")]
    [InlineData(119, "1m")]
    [InlineData(3600, "1h 0m")]
    [InlineData(12 * 3600 + 4 * 60, "12h 4m")]
    [InlineData(264 * 86400 + 17 * 3600 + 36 * 60, "264d 17h 36m")]
    public void DurationShowsWholeMinutesAndKeepsDays(int seconds, string expected) =>
        Assert.Equal(expected, EsiTrainingQueue.Duration(TimeSpan.FromSeconds(seconds)));
}
