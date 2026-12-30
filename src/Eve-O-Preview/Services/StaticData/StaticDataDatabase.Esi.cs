#nullable enable
using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using EveOPreview.UI;

namespace EveOPreview.Services.StaticData;

internal sealed record EsiStaticCatalog(int? Build, IReadOnlyList<EsiSkillDefinition> Skills,
    IReadOnlyDictionary<long, (string? Family, int Slot)> Implants)
{
    internal static EsiStaticCatalog Empty { get; } =
        new(null, [], FrozenDictionary<long, (string? Family, int Slot)>.Empty);
}

public sealed partial class StaticDataDatabase
{
    internal EsiStaticCatalog ReadEsiCatalog(CancellationToken cancellation)
    {
        var skillGroups = new Dictionary<int, string>();
        foreach (var record in ReadDataset(_db, "groups")) using (record)
        {
            cancellation.ThrowIfCancellationRequested();
            var group = record.RootElement;
            if (Number(group, "categoryID") == 16 && Published(group) && EnglishName(group) is { Length: > 0 } name)
                skillGroups[group.GetProperty("_key").GetInt32()] = name;
        }

        // The dogma dataset is much smaller than types. Identify candidates there first,
        // then decompress each needed type block once using the existing records index.
        var candidates = new Dictionary<long, (int Rank, int Slot, bool Training)>();
        foreach (var record in ReadDataset(_db, "typeDogma")) using (record)
        {
            cancellation.ThrowIfCancellationRequested();
            var item = record.RootElement;
            if (!item.TryGetProperty("dogmaAttributes", out var attributes)) continue;
            int rank = 0, slot = 0;
            bool training = false;
            foreach (var attribute in attributes.EnumerateArray())
            {
                int id = attribute.GetProperty("attributeID").GetInt32();
                if (id is not (275 or 331 or >= 175 and <= 179)) continue;
                double value = Number(attribute, "value");
                if (!double.IsInteger(value)) continue;
                if (id == 275 && value is > 0 and <= int.MaxValue) rank = (int)value; // skillTimeConstant
                if (id == 331 && value is >= 1 and <= 6) slot = (int)value; // implantness
                if (id is >= 175 and <= 179 && value is 4 or 5) training = true;
            }
            if (rank > 0 || slot > 0) candidates[item.GetProperty("_key").GetInt64()] = (rank, slot, training);
        }

        var skills = new List<EsiSkillDefinition>();
        var implants = new Dictionary<long, (string? Family, int Slot)>();
        foreach (var record in ReadDataset(_db, "types", candidates.Keys)) using (record)
        {
            cancellation.ThrowIfCancellationRequested();
            var item = record.RootElement;
            long id = item.GetProperty("_key").GetInt64();
            if (!candidates.TryGetValue(id, out var stats) || !Published(item)) continue;
            int group = item.GetProperty("groupID").GetInt32();
            if (stats.Rank > 0 && skillGroups.TryGetValue(group, out var groupName) &&
                EnglishName(item) is { Length: > 0 } name)
                skills.Add(new(id, name, group, groupName, stats.Rank));
            if (group == 745 && stats.Training && stats.Slot is >= 1 and <= 5)
                implants[id] = (null, stats.Slot);
            if (group == 300 && stats.Slot > 0 && ImplantFamily(EnglishName(item)) is { } family)
                implants[id] = (family, stats.Slot);
        }
        var ordered = skills.OrderBy(s => s.GroupName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.SkillId).ToArray();
        return new(Build, Array.AsReadOnly(ordered), implants.ToFrozenDictionary());
    }

    private static bool Published(JsonElement item) =>
        item.TryGetProperty("published", out var published) && published.ValueKind == JsonValueKind.True;

    // The English set label sits between the grade and slot, e.g. "Mid-grade Snake Omega".
    // Slots come from dogma, allowing implants from multiple grades to count together.
    private static string? ImplantFamily(string name)
    {
        const string separator = "-grade ";
        int grade = name.IndexOf(separator, StringComparison.OrdinalIgnoreCase);
        int slot = name.LastIndexOf(' ');
        if (grade <= 0 || slot <= grade + separator.Length) return null;
        string family = name[(grade + separator.Length)..slot].Trim();
        return family.Length == 0 ? null : family;
    }
}
