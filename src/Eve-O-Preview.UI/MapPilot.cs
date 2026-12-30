namespace EveOPreview.UI;

/// <summary>Last observed position. Running means a named client window is present.
/// Permission flags are hints only. Recheck the current pilot and grant before any write.</summary>
public sealed record MapPilot(string Name, long? CharacterId, long? SystemId, string? SystemName,
    DateTimeOffset? ObservedAt, bool FromEsi, bool IsRunning, bool CanWaypoint, bool CanReadLocation);
