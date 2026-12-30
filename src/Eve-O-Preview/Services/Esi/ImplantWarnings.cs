#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace EveOPreview.Services.Esi;

/// <summary>Classify active implant type IDs without requiring a local static data install.</summary>
internal static class ImplantWarnings
{
    private static readonly Dictionary<long, (string? Family, int Slot)> Implants = BuildIndex();

    internal static (bool Training, string[] SpecialSets) Classify(IReadOnlyList<long> typeIds)
    {
        var training = new HashSet<int>();
        var sets = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        foreach (long typeId in typeIds)
        {
            if (!Implants.TryGetValue(typeId, out var implant)) continue;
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

    // EVE SDE build 3503375. Refresh from published types and typeDogma when new implants appear.
    // Group 745 requires an attribute bonus (175-179) >= 4. Group 300 uses the English set family.
    // Order each row by implant slot (attribute 331), since IDs within a grade can be interleaved.
    private static Dictionary<long, (string? Family, int Slot)> BuildIndex()
    {
        var index = new Dictionary<long, (string?, int)>();
        void Add(string? family, long alpha, long beta, long gamma, long delta, long epsilon, long omega = 0)
        {
            index.Add(alpha, (family, 1));
            index.Add(beta, (family, 2));
            index.Add(gamma, (family, 3));
            index.Add(delta, (family, 4));
            index.Add(epsilon, (family, 5));
            if (omega != 0) index.Add(omega, (family, 6));
        }

        // Standard (+4) and Improved (+5), slots 1-5.
        Add(null, 10216, 10208, 10212, 10221, 10225);
        Add(null, 10217, 10209, 10213, 10222, 10226);

        // Low-grade
        Add("Amulet", 33953, 33954, 33957, 33955, 33956, 33958);
        Add("Asklepian", 42145, 42146, 42202, 42200, 42201, 42203);
        Add("Centurion", 33917, 33918, 33921, 33919, 33920, 33922);
        Add("Crystal", 33923, 33924, 33927, 33925, 33926, 33928);
        Add("Edge", 33929, 33930, 33933, 33931, 33932, 33934);
        Add("Grail", 32101, 32102, 32105, 32103, 32104, 32122);
        Add("Halo", 33935, 33936, 33939, 33937, 33938, 33940);
        Add("Harvest", 33941, 33942, 33945, 33943, 33944, 33946);
        Add("Hydra", 54404, 54405, 54406, 54407, 54408, 54409);
        Add("Jackal", 32117, 32118, 32121, 32119, 32120, 32123);
        Add("Mimesis", 52674, 52679, 52680, 52681, 52682, 52683);
        Add("Nirvana", 53853, 53854, 53855, 53856, 53857, 53839);
        Add("Nomad", 33947, 33948, 33951, 33949, 33950, 33952);
        Add("Rapture", 57110, 57111, 57112, 57113, 57114, 57116);
        Add("Savior", 53902, 53903, 53904, 53905, 53906, 53907);
        Add("Snake", 33959, 33960, 33963, 33961, 33962, 33964);
        Add("Spur", 32107, 32108, 32111, 32109, 32110, 32124);
        Add("Talisman", 33965, 33966, 33969, 33967, 33968, 33970);
        Add("Talon", 32112, 32113, 32116, 32114, 32115, 32125);
        Add("Virtue", 33971, 33972, 33975, 33973, 33974, 33976);
        Add("Wedge", 88119, 88120, 88121, 88122, 88123, 88124);

        // Mid-grade
        Add("Amulet", 22119, 22120, 22123, 22121, 22122, 22124);
        Add("Ascendancy", 33555, 33557, 33563, 33559, 33561, 33565);
        Add("Asklepian", 42204, 42205, 42206, 42207, 42208, 42209);
        Add("Centurion", 28790, 28791, 28794, 28792, 28793, 28795);
        Add("Crystal", 22107, 22108, 22111, 22109, 22110, 22112);
        Add("Edge", 28814, 28815, 28818, 28816, 28817, 28819);
        Add("Halo", 22113, 22114, 22117, 22115, 22116, 22118);
        Add("Harvest", 28802, 28803, 28806, 28804, 28805, 28807);
        Add("Hydra", 54398, 54399, 54400, 54401, 54402, 54403);
        Add("Mimesis", 52785, 52786, 52787, 52788, 52789, 52790);
        Add("Nirvana", 53704, 53705, 53708, 53706, 53707, 53709);
        Add("Nomad", 28796, 28797, 28800, 28798, 28799, 28801);
        Add("Rapture", 57117, 57118, 57119, 57120, 57121, 57122);
        Add("Savior", 53896, 53897, 53898, 53899, 53900, 53901);
        Add("Snake", 22125, 22126, 22129, 22127, 22128, 22130);
        Add("Talisman", 22131, 22133, 22136, 22134, 22135, 22137);
        Add("Virtue", 28808, 28809, 28812, 28810, 28811, 28813);
        Add("Wedge", 88125, 88126, 88127, 88128, 88129, 88130);

        // High-grade
        Add("Amulet", 20499, 20501, 20507, 20503, 20505, 20509);
        Add("Ascendancy", 33516, 33525, 33528, 33526, 33527, 33529);
        Add("Asklepian", 42210, 42211, 42212, 42213, 42214, 42215);
        Add("Crystal", 20121, 20157, 20158, 20159, 20160, 20161);
        Add("Grail", 31954, 31955, 31958, 31956, 31957, 31959);
        Add("Halo", 20498, 20500, 20506, 20502, 20504, 20508);
        Add("Hydra", 54392, 54393, 54394, 54395, 54396, 54397);
        Add("Jackal", 31974, 31975, 31978, 31976, 31977, 31979);
        Add("Mimesis", 52917, 52918, 52921, 52919, 52920, 52922);
        Add("Nirvana", 53710, 53711, 53715, 53712, 53713, 53714);
        Add("Rapture", 57123, 57124, 57125, 57126, 57127, 57128);
        Add("Savior", 53890, 53891, 53892, 53893, 53894, 53895);
        Add("Snake", 19540, 19551, 19553, 19554, 19555, 19556);
        Add("Spur", 31968, 31969, 31972, 31970, 31971, 31973);
        Add("Talisman", 19534, 19535, 19536, 19537, 19538, 19539);
        Add("Talon", 31962, 31963, 31966, 31964, 31965, 31967);

        return index;
    }
}
