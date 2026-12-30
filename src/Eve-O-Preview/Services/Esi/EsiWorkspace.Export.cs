#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using EveOPreview.Configuration.Implementation;
using EveOPreview.UI;

namespace EveOPreview.Services.Esi;

internal sealed partial class EsiWorkspace
{
    public async Task<EsiSkillExport?> ExportSkillsAsync(long? characterId, IStorageProvider? picker,
        CancellationToken cancellation)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation, _stop.Token);
        stop.Token.ThrowIfCancellationRequested();
        var pilots = Read().Characters.Where(p => characterId == null || p.CharacterId == characterId)
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        if (!pilots.Any(p => p.CanReadSkills)) return new(0, pilots.Select(p => p.Name).ToArray());
        if (picker?.CanSave != true) throw new IOException();

        var text = new WorkspaceLocalization(_preferences?.UiLanguage);
        string name = "EVE " + text.Get("Skills") + (characterId == null ? "" : " - " + pilots[0].Name);
        foreach (char invalid in Path.GetInvalidFileNameChars()) name = name.Replace(invalid, '_');
        using var file = await picker.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = text.Get(characterId.HasValue ? "Export" : "Export all") + " · " + text.Get("Skills"),
            FileTypeChoices = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }],
            DefaultExtension = "json", SuggestedFileName = name + ".json", ShowOverwritePrompt = true
        });
        if (file == null) return null;
        string path = ConfigurationStorage.JsonExportPath(file.TryGetLocalPath() ?? throw new InvalidDataException(),
            _profiles, _preferences);

        // Keep pilot order. A missing or unavailable queue must not discard a usable skill list.
        var results = new (EsiSkills? Skills, IReadOnlyList<EsiQueueEntry>? Queue)[pilots.Length];
        var options = new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = stop.Token };
        await Parallel.ForEachAsync(Enumerable.Range(0, pilots.Length), options, async (index, token) =>
        {
            var pilot = pilots[index];
            if (!pilot.CanReadSkills) return;
            try
            {
                results[index].Skills = await GetSkillsAsync(pilot.CharacterId, token).ConfigureAwait(false);
                if (pilot.CanReadQueue)
                    results[index].Queue = await GetSkillQueueAsync(pilot.CharacterId, token).ConfigureAwait(false);
            }
            catch (EsiException) { /* Report the missing skill list or queue after the batch. */ }
        }).ConfigureAwait(false);

        var skipped = new List<string>();
        var rows = new List<(EsiCharacter Character, EsiSkills Skills, IReadOnlyList<EsiQueueEntry>? Queue)>();
        for (int i = 0; i < pilots.Length; i++)
        {
            if (results[i].Skills is { } skills) rows.Add((pilots[i], skills, results[i].Queue));
            else skipped.Add(pilots[i].Name);
        }
        if (rows.Count == 0) return new(0, skipped);
        var catalog = await GetSkillCatalogAsync(stop.Token).ConfigureAwait(false);
        await Task.Run(() => SaveSkills(path, rows, catalog, stop.Token), stop.Token).ConfigureAwait(false);
        return new(rows.Count, skipped)
        {
            UnavailableQueues = rows.Where(row => row.Queue == null).Select(row => row.Character.Name).ToArray()
        };
    }

    private static void SaveSkills(string path, IEnumerable<(EsiCharacter, EsiSkills, IReadOnlyList<EsiQueueEntry>?)> pilots,
        IReadOnlyList<EsiSkillDefinition> catalog, CancellationToken cancellation)
    {
        // Stage beside the destination so a cancelled or failed export preserves the previous file.
        string temp = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName());
        bool created = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                using var writer = new StreamWriter(stream);
                writer.Write(EsiSkillJson.Format(pilots, DateTimeOffset.UtcNow, catalog));
            }
            cancellation.ThrowIfCancellationRequested();
            File.Move(temp, path, overwrite: true);
            created = false;
        }
        finally
        {
            if (created) File.Delete(temp);
        }
    }
}
