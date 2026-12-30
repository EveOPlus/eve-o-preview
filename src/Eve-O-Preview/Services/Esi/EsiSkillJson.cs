#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using EveOPreview.UI;

namespace EveOPreview.Services.Esi;

internal static class EsiSkillJson
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private static readonly Dictionary<long, EsiSkillDefinition> Definitions =
        EsiSkillCatalog.All.ToDictionary(skill => skill.SkillId);

    internal static string Format(
        IEnumerable<(EsiCharacter Character, EsiSkills Skills, IReadOnlyList<EsiQueueEntry>? Queue)> pilots, DateTimeOffset now)
    {
        // Project only export fields. Connection metadata stays in the application.
        var characters = pilots.Select(pilot =>
        {
            var queue = pilot.Queue is null ? null : new EsiTrainingQueue(pilot.Queue, now);
            return new
            {
                pilot.Character.CharacterId,
                pilot.Character.Name,
                pilot.Skills.TotalSp,
                pilot.Skills.UnallocatedSp,
                Skills = pilot.Skills.Skills
                    .Select(skill => (Skill: skill, Definition: Definitions.GetValueOrDefault(skill.SkillId)))
                    .OrderBy(row => row.Definition is null)
                    .ThenBy(row => row.Definition?.GroupName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(row => row.Definition?.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(row => row.Skill.SkillId)
                    .Select(row => new
                    {
                        row.Skill.SkillId,
                        Name = row.Definition?.Name,
                        GroupId = row.Definition?.GroupId,
                        GroupName = row.Definition?.GroupName,
                        row.Skill.TrainedLevel,
                        row.Skill.ActiveLevel,
                        row.Skill.Points
                    }),
                TrainingQueue = queue?.Entries.Select((entry, index) => new
                {
                    entry.QueuePosition,
                    entry.SkillId,
                    Name = Definitions.GetValueOrDefault(entry.SkillId)?.Name,
                    TargetLevel = entry.FinishedLevel,
                    IsTraining = index == 0 && queue.Active is not null,
                    entry.StartDate,
                    entry.FinishDate,
                    entry.TrainingStartSp,
                    entry.LevelStartSp,
                    entry.LevelEndSp
                })
            };
        });
        return JsonSerializer.Serialize(new { Characters = characters }, Options);
    }
}
