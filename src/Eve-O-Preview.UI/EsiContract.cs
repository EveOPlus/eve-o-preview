using Avalonia.Platform.Storage;

namespace EveOPreview.UI;

/// <summary>The platform owns credentials, SSO and scoped ESI requests.</summary>
public interface IWorkspaceEsi
{
    event Action? Changed;
    EsiSnapshot Read();
    Task<CommandResult> ConnectAsync(IReadOnlyList<string> scopes, long? characterId = null, bool privateWindow = false);
    void RestartSignIn();
    void Cancel();
    Task<CommandResult> DisconnectAsync(long characterId);
    Task<CommandResult> CheckOnlineAsync(long characterId);
    Task<CommandResult> SetTrainingWarningAsync(bool enabled);
    Task<IReadOnlyList<EsiSkillDefinition>> GetSkillCatalogAsync(CancellationToken cancellation);
    Task<EsiSkills> GetSkillsAsync(long characterId, CancellationToken cancellation);
    // A null character selects all connected pilots. Cancelling Save As returns null.
    Task<EsiSkillExport?> ExportSkillsAsync(long? characterId, IStorageProvider? picker, CancellationToken cancellation);
    Task<IReadOnlyList<EsiQueueEntry>> GetSkillQueueAsync(long characterId, CancellationToken cancellation);
}

public sealed record EsiSnapshot(IReadOnlyList<string> AvailableScopes, IReadOnlyList<EsiCharacter> Characters,
    IReadOnlyList<string> RecommendedScopes, bool Connecting = false, string Message = "", bool Loading = false,
    IReadOnlyList<string>? PreferredScopes = null)
{
    public bool WarnOnTrainingImplants { get; init; }
    public int? StaticDataBuild { get; init; }
}

public sealed record EsiCharacter(long CharacterId, string Name, IReadOnlyList<string> Scopes,
    DateTimeOffset? LastRefresh, DateTimeOffset? ExpiresAt, string Status, bool NeedsLogin = false)
{
    public bool CanReadSkills { get; init; }
    public bool CanReadQueue { get; init; }
}

public sealed record EsiSkillDefinition(long SkillId, string Name, long GroupId, string GroupName, int Rank);
public sealed record EsiSkill(long SkillId, int TrainedLevel, int ActiveLevel, long Points);
public sealed record EsiSkills(long TotalSp, long? UnallocatedSp, IReadOnlyList<EsiSkill> Skills);
public sealed record EsiSkillExport(int Exported, IReadOnlyList<string> Skipped)
{
    public IReadOnlyList<string> UnavailableQueues { get; init; } = [];
}
public sealed record EsiQueueEntry(long SkillId, int QueuePosition, int FinishedLevel, DateTimeOffset? StartDate = null,
    DateTimeOffset? FinishDate = null, long? TrainingStartSp = null, long? LevelStartSp = null, long? LevelEndSp = null);
