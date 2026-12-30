using System.Globalization;

namespace EveOPreview.UI;

public enum HuntMode { Ratters, Fights, Traffic }
public enum MapMetric { Automatic, NpcKills, NpcDelta, Jumps, ShipKills, PodKills, Security, Distance, None }
public enum MapLabels { ByZoom, InRange, LeadsAndPilots }
public enum MapPilotRole { Unassigned, Hunter, Follower }
public enum WaypointAction { Append, SetDestination, SetDestinationForAll }

internal static class MapMetricNames
{
    public static string Title(this MapMetric metric) => metric switch
    {
        MapMetric.NpcKills => "NPC kills", MapMetric.NpcDelta => "NPC delta",
        MapMetric.Jumps => "Gate jumps", MapMetric.ShipKills => "Ship kills", MapMetric.PodKills => "Pod kills",
        MapMetric.Security => "Security status", MapMetric.Distance => "Jumps from hunter",
        MapMetric.None => "None", _ => "Match hunting mode"
    };
}

public sealed record HunterSettings
{
    public IReadOnlyList<string> Hunters { get; init; } = [];
    public IReadOnlyList<string> Followers { get; init; } = [];
    public int Range { get; init; } = 5;
    public HuntMode Mode { get; init; }
    public bool IncludeHighSec { get; init; }
    public bool Topmost { get; init; } = true;
    public MapMetric Metric { get; init; }
    public MapLabels Labels { get; init; }
    public bool ShowSystemNames { get; init; } = true;
    public bool HeatMap { get; init; } = true;
    public bool PositiveDeltaOnly { get; init; }
    public bool Parallax { get; init; } = true;

    public MapMetric ResolveMetric(MapActivity activity) => Metric != MapMetric.Automatic ? Metric : Mode switch
    {
        HuntMode.Fights => MapMetric.ShipKills,
        HuntMode.Traffic => MapMetric.Jumps,
        _ => activity.HasDelta() ? MapMetric.NpcDelta : MapMetric.NpcKills
    };

    public bool IsHunter(string name) => Hunters.Contains(name, StringComparer.OrdinalIgnoreCase);

    public MapPilotRole RoleOf(string name) => IsHunter(name) ? MapPilotRole.Hunter :
        Followers.Contains(name, StringComparer.OrdinalIgnoreCase) ? MapPilotRole.Follower : MapPilotRole.Unassigned;

    public HunterSettings WithRole(string name, MapPilotRole role)
    {
        if (!Enum.IsDefined(role)) throw new ArgumentOutOfRangeException(nameof(role));
        IReadOnlyList<string> Update(IReadOnlyList<string> names, MapPilotRole target)
        {
            if (role == target)
                return names.Contains(name, StringComparer.OrdinalIgnoreCase) ? names : [.. names, name];
            return names.Where(n => !n.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
        }
        return this with { Hunters = Update(Hunters, MapPilotRole.Hunter), Followers = Update(Followers, MapPilotRole.Follower) };
    }
}

public sealed record SystemStats(int? Npc, int? Ships, int? Pods, int? Jumps, int? Delta);
public sealed record MapActivity(IReadOnlyDictionary<int, SystemStats> Systems, DateTimeOffset? KillsAsOf = null,
    DateTimeOffset? JumpsAsOf = null, string? Error = null)
{
    public static readonly MapActivity Empty = new(new Dictionary<int, SystemStats>());
    // EVE Ref records the time it collected the previous report, not ESI's Last-Modified.
    public DateTimeOffset? ArchiveCapturedAt { get; init; }
    public bool HasDelta() => Systems.Values.Any(x => x.Delta.HasValue);
    public bool Stale(HuntMode mode, DateTimeOffset now) =>
        (mode == HuntMode.Traffic ? JumpsAsOf : KillsAsOf) is not { } end ||
        end < now.AddMinutes(-90) || end > now.AddMinutes(5);

    // Heat and labels share the same unit, freshness checks and missing values.
    public double? Value(MapMetric metric, MapSystem system, int? distance, bool positiveDeltaOnly, DateTimeOffset now)
    {
        if (metric == MapMetric.Security) return Math.Round(system.Security, 1, MidpointRounding.AwayFromZero);
        if (metric == MapMetric.Distance) return distance;
        if (metric is MapMetric.Automatic or MapMetric.None ||
            Stale(metric == MapMetric.Jumps ? HuntMode.Traffic : HuntMode.Ratters, now) ||
            !Systems.TryGetValue(system.Id, out var row)) return null;
        return metric switch
        {
            MapMetric.NpcDelta when !positiveDeltaOnly || row.Delta > 0 => row.Delta,
            MapMetric.NpcKills => row.Npc, MapMetric.Jumps => row.Jumps,
            MapMetric.ShipKills => row.Ships, MapMetric.PodKills => row.Pods, _ => null
        };
    }

    public string Number(MapMetric metric, MapSystem system, int? distance, bool positiveDeltaOnly, DateTimeOffset now) =>
        Value(metric, system, distance, positiveDeltaOnly, now) is double value ? FormatNumber(metric, value) : "";

    internal static string FormatNumber(MapMetric metric, double value) => value.ToString(metric switch
    {
        MapMetric.Security => "0.0", MapMetric.NpcDelta => "+#;-#;0", MapMetric.Distance => "0", _ => "N0"
    }, CultureInfo.CurrentCulture);
}

/// <summary>One optional floating map. The host owns network access and window lifetime.</summary>
public interface IHunterMap
{
    event Action? Changed;
    bool IsOpen { get; }
    bool IsCollapsed { get; }
    (bool Right, bool Bottom) IconCorner { get; }
    void SetCollapsed(bool collapsed);
    int? InstalledBuild { get; }
    HunterSettings Settings { get; }
    IReadOnlyList<MapPilot> Pilots { get; }
    StarMap? Map { get; }
    string? MapError { get; }
    MapActivity Activity { get; }
    bool LoadingDelta { get; }
    void Open();
    void Close();
    CommandResult Save(HunterSettings settings);
    Task<CommandResult> SendWaypointsAsync(int system, IReadOnlyList<MapPilot> pilots, WaypointAction action);
}

public sealed record HuntTarget(MapSystem System, MapPilot Hunter, int Distance, SystemStats Stats, double Score);

/// <summary>Routes are minimum stargate hops only. Neither screen distance nor a previous
/// observation creates a link. Equal-distance origins retain the supplied priority.</summary>
public sealed class HuntGraph
{
    public IReadOnlyDictionary<int, MapSystem> Systems { get; }
    private readonly Dictionary<string, MapSystem> _names;
    private readonly Dictionary<int, List<int>> _links;

    public HuntGraph(StarMap map)
    {
        Systems = map.Systems.ToDictionary(x => x.Id);
        _names = new(StringComparer.OrdinalIgnoreCase);
        _links = new(Systems.Count);
        foreach (var system in map.Systems)
        {
            _names.TryAdd(system.Name, system);
            _links.Add(system.Id, []);
        }
        foreach (var gate in map.Gates)
        {
            _links[gate.From].Add(gate.To);
            _links[gate.To].Add(gate.From);
        }
    }

    public MapSystem? Locate(MapPilot pilot) => pilot.SystemId is > 0
        ? pilot.SystemId > int.MaxValue ? null : Systems.GetValueOrDefault((int)pilot.SystemId.Value)
        : _names.GetValueOrDefault(pilot.SystemName ?? "");

    public IReadOnlyList<int> Neighbors(int id) => _links[id];

    public HuntArea Scan(IEnumerable<MapPilot> hunters, HunterSettings settings, MapActivity activity, DateTimeOffset now)
    {
        var area = new HuntArea();
        var queue = new Queue<int>();
        foreach (var pilot in hunters)
        {
            if (!pilot.IsRunning || !settings.IsHunter(pilot.Name) || Locate(pilot) is not { } start) continue;
            if (area.Reached.TryAdd(start.Id, new(pilot, 0, null))) queue.Enqueue(start.Id);
        }
        bool stale = activity.Stale(settings.Mode, now);
        while (queue.TryDequeue(out int id))
        {
            var step = area.Reached[id];
            var system = Systems[id];
            if (!stale && step.Distance > 0 && (settings.IncludeHighSec || system.Security < .5)
                && activity.Systems.TryGetValue(id, out var stats))
            {
                // Prefer fresh increases to a large but falling hourly total. Compress large
                // counts so a distant hub does not automatically dominate the next gate.
                double signal = settings.Mode switch
                {
                    HuntMode.Ratters when stats.Npc > 0 => Math.Log(1 + (double)stats.Npc.Value)
                        + 1.3 * Math.Log(1 + Math.Max(0, stats.Delta ?? 0))
                        - .6 * Math.Log(1 + Math.Max(0, -(stats.Delta ?? 0))),
                    HuntMode.Fights when stats.Ships > 0 => Math.Log(1 + (double)stats.Ships.Value),
                    HuntMode.Traffic when stats.Jumps > 0 => Math.Log(1 + (double)stats.Jumps.Value),
                    _ => 0
                };
                if (signal > 0) area.Targets.Add(new(system, step.Hunter, step.Distance, stats, signal / (1 + .18 * (step.Distance - 1))));
            }
            if (step.Distance >= settings.Range) continue;
            foreach (int next in _links[id])
                if (area.Reached.TryAdd(next, new(step.Hunter, step.Distance + 1, id))) queue.Enqueue(next);
        }
        area.Targets.Sort((a, b) =>
        {
            int result = b.Score.CompareTo(a.Score);
            if (result == 0) result = a.Distance.CompareTo(b.Distance);
            return result == 0 ? a.System.Id.CompareTo(b.System.Id) : result;
        });
        return area;
    }

    public sealed record Step(MapPilot Hunter, int Distance, int? Previous);
    public sealed class HuntArea
    {
        public Dictionary<int, Step> Reached { get; } = new();
        public List<HuntTarget> Targets { get; } = [];
        public int[] Route(int target)
        {
            var path = new List<int>();
            for (int? id = target; id.HasValue && Reached.TryGetValue(id.Value, out var step); id = step.Previous)
                path.Add(id.Value);
            path.Reverse();
            return path.ToArray();
        }
    }
}
