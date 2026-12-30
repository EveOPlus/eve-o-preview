using System;
using System.Collections.Generic;
using System.Linq;
using EveOPreview.UI;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed class MapMetricTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 16, 0, 0, TimeSpan.Zero);
    private static readonly MapSystem Pocket = new(2, "Pocket", "Test", 0.36, 1, 0);

    private static MapActivity Report(int? delta) => new(new Dictionary<int, SystemStats>
    {
        [2] = new(150, 7, 2, 65, delta),
        [3] = new(40, 1, 0, 90, null)
    }, Now, Now);

    [Fact]
    public void AutomaticFollowsTheHuntModeWhileExplicitChoicesSurviveMissingData()
    {
        var settings = new HunterSettings();
        Assert.Equal(MapMetric.Automatic, settings.Metric);
        Assert.Equal(MapLabels.ByZoom, settings.Labels);
        Assert.True(settings.HeatMap);
        Assert.False(settings.PositiveDeltaOnly);
        Assert.True(settings.Parallax);
        var totals = Report(null);
        Assert.Equal(MapMetric.NpcKills, settings.ResolveMetric(totals));
        Assert.Equal(150d, totals.Value(settings.ResolveMetric(totals), Pocket, 1, false, Now));
        Assert.Equal(MapMetric.NpcDelta, settings.ResolveMetric(Report(0)));
        var partial = Report(12);
        Assert.Null(partial.Value(settings.ResolveMetric(partial), Pocket with { Id = 3 }, 1, false, Now));
        Assert.Equal(MapMetric.ShipKills, (settings with { Mode = HuntMode.Fights }).ResolveMetric(Report(20)));
        Assert.Equal(MapMetric.Jumps, (settings with { Mode = HuntMode.Traffic }).ResolveMetric(Report(20)));
        foreach (var metric in Enum.GetValues<MapMetric>().Where(m => m != MapMetric.Automatic))
            Assert.Equal(metric, (settings with { Metric = metric }).ResolveMetric(MapActivity.Empty));
    }

    [Theory]
    [InlineData(25, "+25", "+25")]
    [InlineData(0, "0", "")]
    [InlineData(-25, "-25", "")]
    [InlineData(null, "", "")]
    public void DeltaLabelsAndHeatDistinguishMissingZeroAndFallingActivity(int? delta, string all, string rising)
    {
        var report = Report(delta);
        Assert.Equal<double?>(delta, report.Value(MapMetric.NpcDelta, Pocket, 1, false, Now));
        Assert.Equal<double?>(delta is > 0 ? delta : null, report.Value(MapMetric.NpcDelta, Pocket, 1, true, Now));
        Assert.Equal(all, report.Number(MapMetric.NpcDelta, Pocket, 1, false, Now));
        Assert.Equal(rising, report.Number(MapMetric.NpcDelta, Pocket, 1, true, Now));
        Assert.Equal("150", report.Number(MapMetric.NpcKills, Pocket, 1, true, Now));
    }

    [Fact]
    public void HeatAndLabelsDependOnlyOnTheirOwnReport()
    {
        var report = Report(12);
        var noJumps = report with { JumpsAsOf = Now.AddMinutes(-91) };
        var noKills = report with { KillsAsOf = Now.AddMinutes(-91) };
        Check(noJumps, MapMetric.Jumps, null, "");
        Check(noKills, MapMetric.Jumps, 65, "65");
        foreach (var (metric, value, label) in new[] { (MapMetric.NpcKills, 150, "150"), (MapMetric.NpcDelta, 12, "+12"),
            (MapMetric.ShipKills, 7, "7"), (MapMetric.PodKills, 2, "2") })
        {
            Check(noJumps, metric, value, label);
            Check(noKills, metric, null, "");
            Check(report, metric, null, "", system: Pocket with { Id = 4 });
        }
        Check(MapActivity.Empty, MapMetric.Security, 0.4, $"{0.4:0.0}", null);
        Check(MapActivity.Empty, MapMetric.Distance, 4, "4", 4);
        Check(report, MapMetric.Distance, null, "", null);
        Check(report, MapMetric.None, null, "");
        Check(report, MapMetric.Automatic, null, "");

        static void Check(MapActivity data, MapMetric metric, double? value, string label, int? distance = 1,
            MapSystem system = null)
        {
            Assert.Equal(value, data.Value(metric, system ?? Pocket, distance, false, Now));
            Assert.Equal(label, data.Number(metric, system ?? Pocket, distance, false, Now));
        }
    }

    [Fact]
    public void ChangingHeatMapNumbersAndFiltersLeavesLeadRankingIntact()
    {
        var graph = new HuntGraph(new(42, [new(1, "Start", "Test", 0, 0, 0), Pocket,
            new(3, "Hub", "Test", 0, 0, 1)], [new(1, 2), new(1, 3)]));
        var scout = new MapPilot("Scout", 101, 1, "Start", Now, true, true, false, true);
        var settings = new HunterSettings { Hunters = [scout.Name], Mode = HuntMode.Fights };
        var report = Report(-25);
        var original = graph.Scan([scout], settings, report, Now).Targets;
        Assert.Equal(new[] { 2, 3 }, original.Select(t => t.System.Id));
        Assert.Equal(original, graph.Scan([scout], settings with { HeatMap = false }, report, Now).Targets);
        foreach (var metric in new[] { MapMetric.Jumps, MapMetric.NpcDelta, MapMetric.None })
        {
            var changed = settings with { Metric = metric, PositiveDeltaOnly = true, Labels = MapLabels.LeadsAndPilots };
            Assert.Equal(original, graph.Scan([scout], changed, report, Now).Targets);
        }
    }
}
