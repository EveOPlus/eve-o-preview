namespace EveOPreview.UI;

/// <summary>One FC export, with each permanent two-way stargate link listed once.</summary>
public sealed record StarMap(int Build, IReadOnlyList<MapSystem> Systems, IReadOnlyList<MapGate> Gates);

/// <summary>Security is rounded for display. X/Y are screen-oriented diagram coordinates,
/// never jump distances. Systems outside the game schematic occupy a separate index.</summary>
public sealed record MapSystem(int Id, string Name, string Region, double Security,
    double X, double Y, bool Schematic = true);

public sealed record MapGate(int From, int To);
