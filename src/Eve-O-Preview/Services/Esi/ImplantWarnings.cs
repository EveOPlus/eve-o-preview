#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using EveOPreview.Services.StaticData;

namespace EveOPreview.Services.Esi;

/// <summary>Count distinct implant slots using the active shared static data catalogue.</summary>
internal static class ImplantWarnings
{
    internal static (bool Training, string[] SpecialSets) Classify(IReadOnlyList<long> typeIds, EsiStaticCatalog catalog)
    {
        var training = new HashSet<int>();
        var sets = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        foreach (long typeId in typeIds)
        {
            if (!catalog.Implants.TryGetValue(typeId, out var implant)) continue;
            if (implant.Family == null)
            {
                training.Add(implant.Slot);
                continue;
            }
            if (!sets.TryGetValue(implant.Family, out var slots))
                sets.Add(implant.Family, slots = []);
            slots.Add(implant.Slot);
        }
        return (training.Count >= 2, sets.Where(pair => pair.Value.Count >= 2)
            .Select(pair => pair.Key).Order(StringComparer.Ordinal).ToArray());
    }
}
