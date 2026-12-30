using System;
using System.Collections.Generic;
using System.IO;
using EveOPreview.Services.Esi;
using EveOPreview.UI;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed class HuntHistoryTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);

    private static EsiClient.SystemActivitySnapshot Hour(DateTimeOffset stamp, int npc, int jumps) =>
        new(new Dictionary<long, EsiClient.SystemActivity> { [1] = new(npc, 5, 2, jumps, true, true) },
            stamp, stamp.AddSeconds(13), stamp.AddHours(1));

    [Theory]
    [InlineData(49, null)]
    [InlineData(50, 110)]
    [InlineData(60, 110)]
    [InlineData(70, 110)]
    [InlineData(71, null)]
    [InlineData(180, null)]
    public void CompareOnlyAdjacentHoursAndUseTheNewTotalAsTheNextBaseline(int gapMinutes, int? expected)
    {
        var first = HuntHistory.Merge(MapActivity.Empty, Hour(Start, 40, 10));
        Assert.Null(first.Systems[1].Delta);
        var next = Start.AddMinutes(gapMinutes);
        var second = HuntHistory.Merge(first, Hour(next, 150, 17));
        Assert.Equal(new SystemStats(150, 5, 2, 17, expected), second.Systems[1]);
        var third = HuntHistory.Merge(second, Hour(next.AddHours(1), 90, 23));
        Assert.Equal(-60, third.Systems[1].Delta);
        Assert.Equal(40, first.Systems[1].Npc);
    }

    [Fact]
    public void ArchiveEstimateSurvivesTrafficRefreshUntilLocalKillsTakeOver()
    {
        var first = HuntHistory.Merge(MapActivity.Empty, Hour(Start, 50, 25)) with
        {
            ArchiveCapturedAt = Start.AddMinutes(-4),
            Systems = new Dictionary<int, SystemStats> { [1] = new(50, 5, 2, 25, 18) }
        };
        var jumps = HuntHistory.Merge(first, Hour(Start.AddMinutes(15), 0, 55) with { KillsAsOf = default });
        Assert.Equal(first.ArchiveCapturedAt, jumps.ArchiveCapturedAt);
        Assert.Equal(new SystemStats(50, 5, 2, 55, 18), jumps.Systems[1]);
        var next = HuntHistory.Merge(jumps, Hour(Start.AddHours(1), 20, 60));
        Assert.Null(next.ArchiveCapturedAt);
        Assert.Equal(new SystemStats(20, 5, 2, 60, -30), next.Systems[1]);
        var gap = HuntHistory.Merge(first, Hour(Start.AddHours(2), 20, 60));
        Assert.Null(gap.ArchiveCapturedAt);
        Assert.Null(gap.Systems[1].Delta);
    }

    [Fact]
    public void RepeatedOrOlderHoursCannotReplaceValuesOrDiscardDelta()
    {
        var first = HuntHistory.Merge(MapActivity.Empty, Hour(Start, 10, 25));
        var latest = Hour(Start.AddHours(1), 65, 45);
        var second = HuntHistory.Merge(first, latest);
        var repeated = HuntHistory.Merge(second, latest);
        var older = HuntHistory.Merge(repeated, Hour(Start, 200, 125));
        Assert.Equal(new SystemStats(65, 5, 2, 45, 55), older.Systems[1]);
        Assert.Equal(latest.KillsAsOf, older.KillsAsOf);
        Assert.Equal(latest.JumpsAsOf, older.JumpsAsOf);
    }

    [Fact]
    public void AFailedFeedKeepsItsAgeAndBaselineAcrossIndependentRefreshes()
    {
        var first = HuntHistory.Merge(MapActivity.Empty, Hour(Start, 100, 25));
        var next = Hour(Start.AddHours(1), 70, 30);
        var killsOnly = HuntHistory.Merge(first, next with { JumpsAsOf = default, Error = "Jumps unavailable" });
        Assert.Equal(first.JumpsAsOf, killsOnly.JumpsAsOf);
        Assert.Equal(new SystemStats(70, 5, 2, 25, -30), killsOnly.Systems[1]);
        Assert.Equal("Jumps unavailable", killsOnly.Error);
        var now = Start.AddMinutes(96);
        Assert.True(killsOnly.Stale(HuntMode.Traffic, now));
        Assert.False(killsOnly.Stale(HuntMode.Ratters, now));

        var jumpsOnly = HuntHistory.Merge(killsOnly, next with { KillsAsOf = default, Error = "Kills unavailable" });
        Assert.Equal(next.KillsAsOf, jumpsOnly.KillsAsOf);
        Assert.Equal(next.JumpsAsOf, jumpsOnly.JumpsAsOf);
        Assert.Equal(new SystemStats(70, 5, 2, 30, -30), jumpsOnly.Systems[1]);
        var complete = HuntHistory.Merge(jumpsOnly, Hour(Start.AddHours(2), 180, 10));
        Assert.Equal(110, complete.Systems[1].Delta);
        Assert.Null(complete.Error);
    }

    [Fact]
    public void SparseRowsKeepUnknownsDistinctFromZeroAndDropMissingSystems()
    {
        var first = HuntHistory.Merge(MapActivity.Empty, Hour(Start, 10, 25));
        var next = Hour(Start.AddHours(1), 0, 0) with
        {
            Systems = new Dictionary<long, EsiClient.SystemActivity>
            {
                [1] = new(0, 3, 1, 0, true, false),
                [2] = new(0, 0, 0, 20, false, true),
                [3] = new(140, 0, 0, 0, true, false),
                [0] = new(120, 0, 0, 0, true, false),
                [long.MaxValue] = new(130, 0, 0, 0, true, false)
            }
        };
        var sparse = HuntHistory.Merge(first, next);
        Assert.Equal(3, sparse.Systems.Count);
        Assert.Equal(new SystemStats(0, 3, 1, null, -10), sparse.Systems[1]);
        Assert.Equal(new SystemStats(null, null, null, 20, null), sparse.Systems[2]);
        Assert.Equal(new SystemStats(140, 0, 0, null, null), sparse.Systems[3]);
        var fresh = HuntHistory.Merge(sparse, Hour(Start.AddHours(2), 40, 30));
        Assert.Single(fresh.Systems);
        Assert.Equal(40, fresh.Systems[1].Delta);
    }

    [Fact]
    public void RestartPreservesExpiredBaselinesWithoutRefreshingTheirAge()
    {
        string path = Path.GetTempFileName();
        try
        {
            var storage = new HuntHistory(path);
            var first = HuntHistory.Merge(MapActivity.Empty, Hour(Start, 50, 25));
            storage.Write(new(first, Start.AddHours(1)));
            var second = HuntHistory.Merge(first, Hour(Start.AddHours(1), 25, 14));
            storage.Write(new(second, Start.AddHours(2)));
            var loaded = new HuntHistory(path).Read(Start.AddHours(3));
            Assert.NotNull(loaded);
            Assert.Equal(Start.AddHours(2), loaded.FreshUntil);
            Assert.Equal(second.KillsAsOf, loaded.Activity.KillsAsOf);
            Assert.Equal(second.JumpsAsOf, loaded.Activity.JumpsAsOf);
            Assert.Equal(new SystemStats(25, 5, 2, 14, -25), loaded.Activity.Systems[1]);
            Assert.True(loaded.Activity.Stale(HuntMode.Fights, Start.AddHours(3)));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void UnreadableOrInvalidHistoryIsIgnored()
    {
        string path = Path.GetTempFileName();
        try
        {
            var storage = new HuntHistory(path);
            File.WriteAllText(path, "{broken");
            Assert.Null(storage.Read(Start));
            File.WriteAllText(path, """{"Activity":{"Systems":{"1":null}}}""");
            Assert.Null(storage.Read(Start));
            var activity = HuntHistory.Merge(MapActivity.Empty, Hour(Start, 30, 40));
            storage.Write(new(activity, Start.AddHours(4)));
            Assert.Null(storage.Read(Start));
            storage.Write(new(activity with { KillsAsOf = Start.AddDays(1) }, Start));
            Assert.Null(storage.Read(Start));
            storage.Write(new(HuntHistory.Merge(MapActivity.Empty, Hour(Start, -1, 40)), Start));
            Assert.Null(storage.Read(Start));
            File.Delete(path);
            Assert.Null(storage.Read(Start));
        }
        finally { File.Delete(path); }
    }
}
