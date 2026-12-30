using System;
using System.Collections.Generic;
using System.Linq;
using EveOPreview.UI;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed class HuntGraphTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 1, 15, 0, 0, TimeSpan.Zero);
    private static readonly MapPilot Scout = new("Scout", 101, 1, "West", Now, true, true, false, true);
    private static readonly MapPilot Wing = new("Wing", 102, 6, "East", Now, false, true, true, false);
    private static readonly HunterSettings Settings = new() { Hunters = ["scout", "Wing"], Range = 3 };

    // Gate cycle 1-2-8-4-3-1, spur 4-5-6, unconnected 7. Screen positions are
    // deliberately misleading. The short route from 1 to 4 passes through high-sec.
    private static readonly HuntGraph Graph = new(new(42,
    [
        new(1, "West", "Test", 0, 0, 0),
        new(2, "South", "Test", 0.4, 1, 0),
        new(3, "High", "Test", 0.5, 100, 200),
        new(4, "Center", "Test", -0.3, 4, 0),
        new(5, "North", "Test", 0, 3, 0),
        new(6, "East", "Test", 0, 2, 0),
        new(7, "J000001", "Wormhole", -1, 0, 1, Schematic: false),
        new(8, "Bend", "Test", 0, 5, 0)
    ], [new(1, 2), new(2, 8), new(4, 8), new(3, 4), new(1, 3), new(4, 5), new(5, 6)]));

    private static readonly MapActivity Active = new(Graph.Systems.Keys.ToDictionary(id => id,
        id => new SystemStats(100, 5, 0, 100, null)), Now, Now);

    [Fact]
    public void GateDistanceIsInclusiveAndUnaffectedByDisplayCoordinatesOrTargetFilter()
    {
        var settings = Settings with { Range = 2 };
        var scan = Graph.Scan([Scout], settings, Active, Now);
        Assert.Equal(new[] { 1, 2, 3, 4, 8 }, scan.Reached.Keys.Order());
        Assert.Equal(new[] { 1, 3, 4 }, scan.Route(4));
        Assert.Equal(new[] { 1 }, scan.Route(1));
        Assert.Empty(scan.Route(5));
        Assert.Empty(scan.Route(7));
        Assert.Equal(new[] { 2, 4, 8 }, scan.Targets.Select(t => t.System.Id));
        Assert.Equal(2, scan.Reached[4].Distance);
        var unrestricted = Graph.Scan([Scout], settings with { IncludeHighSec = true }, Active, Now);
        Assert.Equal(new[] { 2, 3, 4, 8 }, unrestricted.Targets.Select(t => t.System.Id));
        Assert.Equal(scan.Route(4), unrestricted.Route(4));
    }

    [Fact]
    public void NearestHunterOwnsEachTargetOnceWithInputPriorityOnTies()
    {
        var scan = Graph.Scan([Scout, Wing], Settings, Active, Now);
        Assert.Equal(new[] { 6, 5 }, scan.Route(5));
        Assert.Equal(new[] { 1, 3, 4 }, scan.Route(4));
        Assert.Same(Wing, Assert.Single(scan.Targets, t => t.System.Id == 5).Hunter);
        Assert.Same(Scout, Assert.Single(scan.Targets, t => t.System.Id == 4).Hunter);
        Assert.Equal(new[] { 2, 5, 4, 8 }, scan.Targets.Select(t => t.System.Id));
        var reversed = Graph.Scan([Wing, Scout], Settings, Active, Now);
        Assert.Equal(new[] { 6, 5, 4 }, reversed.Route(4));
        Assert.Same(Wing, reversed.Reached[4].Hunter);
        Assert.Same(Scout, reversed.Reached[8].Hunter);
        var stacked = Graph.Scan([Wing with { SystemId = 1 }, Scout], Settings, Active, Now);
        Assert.Equal("Wing", stacked.Reached[2].Hunter.Name);
    }

    [Fact]
    public void LocatableMarkersDoNotStartSearchesUnlessRunningAndNominated()
    {
        var offline = Scout with { IsRunning = false };
        var byName = Wing with { SystemId = null, SystemName = "eAsT" };
        var ordinary = Wing with { Name = "Unassigned" };
        var unknown = Scout with { SystemId = 404 };
        var missing = Wing with { SystemId = null, SystemName = null };
        Assert.Equal(1, Graph.Locate(offline)?.Id);
        Assert.Equal(6, Graph.Locate(byName)?.Id);
        Assert.Equal(6, Graph.Locate(ordinary)?.Id);
        Assert.Null(Graph.Locate(unknown));
        Assert.Null(Graph.Locate(Scout with { SystemId = long.MaxValue }));
        Assert.Null(Graph.Locate(missing));
        Assert.Empty(Graph.Scan([offline, ordinary, unknown, missing], Settings, Active, Now).Reached);
        var logged = Graph.Scan([byName], Settings, Active, Now);
        Assert.Equal(new[] { 6, 5, 4 }, logged.Route(4));
        Assert.Empty(Graph.Scan([Scout], Settings.WithRole("Scout", MapPilotRole.Unassigned), Active, Now).Targets);
    }

    [Fact]
    public void FollowersStayLocatableWithoutContributingOriginsOrDistances()
    {
        var settings = Settings.WithRole("WING", MapPilotRole.Follower);
        Assert.Equal(MapPilotRole.Follower, settings.RoleOf(Wing.Name));
        Assert.Equal(6, Graph.Locate(Wing)?.Id);
        Assert.Empty(Graph.Scan([Wing], settings, Active, Now).Reached);
        var scan = Graph.Scan([Wing, Scout], settings, Active, Now);
        Assert.Equal(new[] { 1, 3, 4, 5 }, scan.Route(5));
        Assert.Same(Scout, scan.Reached[5].Hunter);
        Assert.DoesNotContain(6, scan.Reached.Keys);
    }

    [Fact]
    public void ExitingAnIsolatedSystemRecomputesTheAreaWithoutInventingALink()
    {
        var inside = Scout with { SystemId = 7, SystemName = "J000001" };
        var first = Graph.Scan([inside], Settings, Active, Now);
        Assert.Equal(7, Assert.Single(first.Reached).Key);
        Assert.Empty(first.Targets);
        Assert.Empty(Graph.Neighbors(7));
        var after = Graph.Scan([Scout], Settings, Active, Now);
        Assert.Empty(after.Route(7));
        Assert.NotEmpty(after.Targets);
        Assert.Equal(7, Assert.Single(first.Reached).Key);
    }

    [Fact]
    public void MissingOrExpiredFeedSuspendsOnlyItsOwnRecommendations()
    {
        var traffic = Settings with { Mode = HuntMode.Traffic };
        foreach (var end in new DateTimeOffset?[] { null, Now.AddMinutes(-91), Now.AddMinutes(6) })
        {
            var noKills = Active with { KillsAsOf = end };
            var scan = Graph.Scan([Scout], Settings, noKills, Now);
            Assert.Empty(scan.Targets);
            Assert.Equal(new[] { 1, 3, 4 }, scan.Route(4));
            Assert.Empty(Graph.Scan([Scout], Settings with { Mode = HuntMode.Fights }, noKills, Now).Targets);
            Assert.NotEmpty(Graph.Scan([Scout], traffic, noKills, Now).Targets);
            var noJumps = Active with { JumpsAsOf = end };
            Assert.Empty(Graph.Scan([Scout], traffic, noJumps, Now).Targets);
            Assert.NotEmpty(Graph.Scan([Scout], Settings, noJumps, Now).Targets);
        }
        Assert.Empty(Graph.Scan([Scout], Settings, MapActivity.Empty, Now).Targets);
        Assert.False(Active.Stale(HuntMode.Ratters, Now.AddMinutes(90)));
    }

    [Fact]
    public void RattersFavorIncreasingActivityAndFallbackToHourlyCountsWithoutDeltas()
    {
        var feed = new MapActivity(new Dictionary<int, SystemStats>
        {
            [2] = new(500, 0, 0, null, -400),
            [4] = new(120, 0, 0, null, 100),
            [8] = new(200, 0, 0, null, null),
            [5] = new(0, 0, 0, null, null)
        }, Now);
        var targets = Graph.Scan([Scout], Settings, feed, Now).Targets;
        Assert.Equal(new[] { 4, 8, 2 }, targets.Select(t => t.System.Id));
        Assert.Null(targets[1].Stats.Delta);
        var baseline = feed with { Systems = feed.Systems.ToDictionary(kv => kv.Key, kv => kv.Value with { Delta = null }) };
        Assert.Equal(new[] { 2, 8, 4 }, Graph.Scan([Scout], Settings, baseline, Now).Targets.Select(t => t.System.Id));
    }

    [Theory]
    [InlineData(HuntMode.Ratters, 2)]
    [InlineData(HuntMode.Fights, 4)]
    [InlineData(HuntMode.Traffic, 8)]
    public void ModesRequireTheCorrespondingPositiveSignal(HuntMode mode, int expected)
    {
        var feed = new MapActivity(new Dictionary<int, SystemStats>
        {
            [2] = new(100, 0, 20, null, null),
            [4] = new(0, 10, 0, 0, null),
            [8] = new(null, null, null, 100, null)
        }, Now, Now);
        Assert.Equal(expected, Assert.Single(Graph.Scan([Scout], Settings with { Mode = mode }, feed, Now).Targets).System.Id);
    }
}
