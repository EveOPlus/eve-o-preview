#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using EveOPreview.UI;

namespace EveOPreview.Services.Esi;

/// <summary>Only public totals and their previous-hour difference are persisted.
/// A partial feed refresh must never rotate the other feed's baseline.</summary>
internal sealed class HuntHistory(string path)
{
    internal sealed record Sample(MapActivity Activity, DateTimeOffset FreshUntil);

    internal static MapActivity Merge(MapActivity previous, EsiClient.SystemActivitySnapshot next)
    {
        bool kills = next.KillsAsOf != default && (previous.KillsAsOf == null || next.KillsAsOf > previous.KillsAsOf);
        bool jumps = next.JumpsAsOf != default && (previous.JumpsAsOf == null || next.JumpsAsOf > previous.JumpsAsOf);
        bool consecutive = kills && previous.KillsAsOf is { } end &&
            (next.KillsAsOf - end).TotalMinutes is >= 50 and <= 70;

        var systems = new Dictionary<int, SystemStats>();
        foreach (long key in next.Systems.Keys.Concat(previous.Systems.Keys.Select(x => (long)x)).Distinct())
        {
            if (key is <= 0 or > int.MaxValue) continue;
            var old = previous.Systems.GetValueOrDefault((int)key);
            var row = next.Systems.GetValueOrDefault(key);
            int? npc = kills ? row.HasKills ? row.NpcKills : null : old?.Npc;
            int? traffic = jumps ? row.HasJumps ? row.Jumps : null : old?.Jumps;
            if (npc == null && traffic == null) continue;
            systems[(int)key] = new(npc, kills ? row.HasKills ? row.ShipKills : null : old?.Ships,
                kills ? row.HasKills ? row.PodKills : null : old?.Pods, traffic,
                !kills ? old?.Delta : consecutive ? npc - old?.Npc : null);
        }
        return new(systems, kills ? next.KillsAsOf : previous.KillsAsOf,
            jumps ? next.JumpsAsOf : previous.JumpsAsOf, next.Error)
        {
            ArchiveCapturedAt = kills ? null : previous.ArchiveCapturedAt
        };
    }

    public Sample? Read(DateTimeOffset now)
    {
        try
        {
            if (new FileInfo(path) is not { Exists: true, Length: <= 4194304 }) return null;
            var sample = JsonSerializer.Deserialize<Sample>(File.ReadAllBytes(path));
            if (sample?.Activity?.Systems is not { Count: <= 20000 } data ||
                sample.FreshUntil > now.AddHours(2) || sample.Activity.KillsAsOf > now.AddMinutes(5) ||
                sample.Activity.ArchiveCapturedAt is { } capture &&
                    (sample.Activity.KillsAsOf is not { } kills || !EveRefHistory.IsPriorCapture(kills, capture)) ||
                sample.Activity.JumpsAsOf > now.AddMinutes(5) || data.Values.Any(x => x == null ||
                    x.Npc < 0 || x.Ships < 0 || x.Pods < 0 || x.Jumps < 0 || x.Delta == int.MinValue)) return null;
            return sample;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public void Write(Sample sample)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(sample));
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
