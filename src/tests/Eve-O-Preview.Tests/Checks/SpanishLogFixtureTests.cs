using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EveOPreview.Services.Logs;
using EveOPreview.UI;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed class SpanishLogFixtureTests
{
    private static readonly EveLogCatalog Catalog = EveLogCatalog.Load();
    private static readonly HashSet<string> Players = new();

    private static ParsedLogEntry[] Read(string file, LogLanguage preference, bool chat = false)
    {
        using var input = CompleteLogReader.OpenShared(Path.Combine(AppContext.BaseDirectory, "Fixtures", "logs", file));
        var batch = CompleteLogReader.Read(input, CompleteLogReader.Identity(input), null);
        Assert.False(batch.More); Assert.Equal(0, batch.OversizedLines);
        Assert.Equal(chat ? "utf-16" : "utf-8", batch.Cursor.Encoding);
        var header = batch.Lines.Aggregate(new LogHeader(), (current, line) => EveLogParser.ReadHeader(current, line.Text));
        Assert.Equal("Sample Observer", header.Listener); Assert.False(header.Ambiguous);
        Assert.Equal(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), header.Session);
        Assert.Equal(chat ? LogLanguage.English : LogLanguage.Spanish, header.Language);
        var entries = batch.Lines.Select(line => EveLogParser.Parse(line.Text, header, chat, Catalog, Players, preference))
            .Where(entry => entry is not null).ToArray();
        Assert.All(entries, entry =>
        {
            Assert.Equal(LogLanguage.Spanish, entry.Language);
            Assert.Equal(header.Listener, entry.Character);
            Assert.DoesNotContain("<", entry.Text);
            if (entry.EventKind != LogEventKind.Damage)
            {
                Assert.Null(entry.Direction); Assert.Equal(0, entry.Amount);
                Assert.Equal(DamageTypes.None, entry.DamageTypes);
            }
            if (entry.EventKind != LogEventKind.SystemChange) Assert.Null(entry.SolarSystemId);
        });
        return entries;
    }

    [Theory]
    [InlineData("Tu Sample Weapon no acierta en Sample Target por mucho. - Other Weapon")]
    [InlineData("Tu Sample Weapon no acierta en Sample Target por mucho. - ")]
    [InlineData("Sample Weapon*, de Sample Pilot, falla por mucho. - Other Weapon")]
    [InlineData("Sample Pilot falla por mucho. - Sample Weapon")]
    public void MalformedMissSuffixesStayUnclassified(string text)
    {
        foreach (var preference in new[] { LogLanguage.Automatic, LogLanguage.Spanish })
        {
            var entry = EveLogParser.Parse("[ 2026.01.01 12:00:00 ] (combat) " + text,
                new("Sample Observer", Language: LogLanguage.Spanish), false, Catalog, Players, preference);
            Assert.Equal(LogEventKind.Unknown, entry.EventKind);
            Assert.Null(entry.Direction); Assert.Equal(0, entry.Amount);
        }
    }

    [Theory]
    [InlineData(LogLanguage.Automatic)]
    [InlineData(LogLanguage.Spanish)]
    public void RecordedHitsAndMissesKeepDamageAndVisibleNameEvidenceSeparate(LogLanguage preference)
    {
        var entries = Read("spanish-combat.txt", preference);
        Assert.Equal(13, entries.Length);
        Assert.Equal(TimeSpan.FromSeconds(5172), entries[^1].Timestamp - entries[0].Timestamp);
        Assert.Equal(new[] { 285203, 285200, 285201 },
            entries.Where(x => x.EventKind == LogEventKind.CombatMiss).Select(x => x.MessageId.Value));
        Assert.Equal("Emergent Sentinel* falla por mucho.", entries[2].Text);
        Assert.EndsWith("por mucho. - Hexa 2500mm Repeating Cannon II", entries[8].Text);
        Assert.StartsWith("Tu grupo de Hexa 2500mm Repeating Cannon II", entries[^1].Text);

        var hits = entries.Where(x => x.EventKind == LogEventKind.Damage).ToArray();
        Assert.Equal(new[] { 36d, 28, 36, 20, 17, 42, 3702, 94, 116, 59 }, hits.Select(x => x.Amount));
        Assert.Equal(389, hits.Where(x => x.Direction == DamageDirection.Incoming).Sum(x => x.Amount));
        Assert.Equal(3761, hits.Where(x => x.Direction == DamageDirection.Outgoing).Sum(x => x.Amount));
        Assert.Equal("Oneiric Missile", hits[0].Weapon);
        Assert.Equal(WeaponPlatform.LightMissile, hits[0].Platform);
        Assert.Equal(DamageEvidence.NamedItem, hits[0].DamageEvidence);
        Assert.Equal(30430, hits[0].DamageSourceTypeId);
        Assert.Equal(DamageTypes.Kinetic | DamageTypes.Explosive, hits[0].DamageTypes);
        var guns = hits.Where(x => x.Weapon is null).ToArray();
        Assert.Equal(new[] { "Impacta", "Perfora", "Alcanza", "Roza", "Destroza", "Destruye" },
            guns.Select(x => x.Text.Split(" - ")[^1]));
        Assert.All(guns, hit =>
        {
            Assert.Equal(CombatantKind.Npc, hit.Kind); Assert.Equal("Emergent Sentinel", hit.Counterparty);
            Assert.Equal(DamageEvidence.NpcAttack, hit.DamageEvidence); Assert.Equal(30215, hit.DamageSourceTypeId);
            Assert.Equal(DamageTypes.EM | DamageTypes.Thermal, hit.DamageTypes);
        });
        Assert.Equal("Upgraded Avenger", hits[6].Counterparty);
        Assert.Equal(WeaponPlatform.Autocannon, hits[6].Platform);
        Assert.Equal(DamageEvidence.Unavailable, hits[6].DamageEvidence); // The charge is hidden.
        Assert.All(hits.TakeLast(2), hit =>
        {
            Assert.Equal(CombatantKind.Player, hit.Kind); Assert.Equal("Sample Pilot", hit.Counterparty);
            Assert.Equal(WeaponPlatform.Smartbomb, hit.Platform); Assert.Equal(DamageEvidence.NamedItem, hit.DamageEvidence);
        });
        Assert.Equal(DamageTypes.Thermal, hits[^2].DamageTypes);
        Assert.Equal(DamageTypes.EM, hits[^1].DamageTypes);
    }

    [Theory]
    [InlineData(LogLanguage.Automatic)]
    [InlineData(LogLanguage.Spanish)]
    public void RecordedDroneMissWarpCapacitorAndCloakEffectsDoNotEnterDamage(LogLanguage preference)
    {
        var entries = Read("spanish-effects.txt", preference);
        Assert.Equal(new[] { LogEventKind.CombatMiss, LogEventKind.WarpDisruption,
            LogEventKind.Capacitor, LogEventKind.Capacitor, LogEventKind.Capacitor,
            LogEventKind.Decloak, LogEventKind.Decloak, LogEventKind.Cloak, LogEventKind.Cloak,
            LogEventKind.Cloak, LogEventKind.Cloak, LogEventKind.Navigation }, entries.Select(x => x.EventKind));
        Assert.Equal(285202, entries[0].MessageId);
        Assert.Equal("Caldari Navy Wasp*, de Sample Pilot, falla por mucho. - Caldari Navy Wasp", entries[0].Text);
        Assert.Contains("Paladin  [SAMPLE] Sample Defender", entries[1].Text);
        Assert.Equal(new[] { 881m, 120m, 0m }, entries.Where(x => x.Unit == "GJ").Select(x => x.Quantity.Value));
        Assert.Equal(581419, entries[5].MessageId); Assert.EndsWith("Fortizar.", entries[5].Text);
        Assert.Equal(581396, entries[6].MessageId);
    }

    [Theory]
    [InlineData(LogLanguage.Automatic)]
    [InlineData(LogLanguage.Spanish)]
    public void RecordedStatusMessagesStaySeparateFromDamageRepairsAndArrival(LogLanguage preference)
    {
        var entries = Read("spanish-status.txt", preference);
        Assert.Equal(new[] { 237925, 237516, 237527, 523684, 251278, 237964, 259140,
            259660, 259496, 258753, 259683, 256493, 258863, 259200, 256676, 257476,
            259492, 636429, 259433, 256802, 256340, 257272 }, entries.Select(x => x.MessageId.GetValueOrDefault()));
        Assert.All(entries[..3], x => Assert.Equal(LogEventKind.Navigation, x.EventKind));
        Assert.Equal(LogEventKind.Cargo, entries[3].EventKind);
        Assert.All(entries[4..7], x => Assert.Equal(LogEventKind.Drone, x.EventKind));
        Assert.All(entries[7..13], x => Assert.Equal(LogEventKind.Targeting, x.EventKind));
        Assert.All(entries[13..21], x => Assert.Equal(LogEventKind.Module, x.EventKind));
        Assert.Equal(LogEventKind.Cargo, entries[^1].EventKind);
        Assert.All(entries, x => Assert.Null(x.Quantity));
        Assert.EndsWith("Drifter Response Battleship", entries[4].Text);
        Assert.Contains("33,010", entries[12].Text);
        Assert.StartsWith("Structure Anti-Subcapital Missile*", entries[18].Text);
    }

    [Theory]
    [InlineData(LogLanguage.Automatic)]
    [InlineData(LogLanguage.Spanish)]
    public void RecordedTravelAndEnglishHeaderLocalOnlyConfirmKnownDestinations(LogLanguage preference)
    {
        var travel = Read("spanish-travel.txt", preference);
        Assert.Equal(new[] { LogEventKind.Connection, LogEventKind.SystemChange, LogEventKind.Navigation,
            LogEventKind.Navigation, LogEventKind.Navigation, LogEventKind.Navigation, LogEventKind.SystemChange },
            travel.Select(x => x.EventKind));
        Assert.Equal("Tanoo", travel[1].SolarSystem); Assert.Equal(30000001, travel[1].SolarSystemId);
        Assert.Contains("Sample Station", travel[1].Text);
        Assert.Equal("Tash-Murkon Prime", travel[^1].SolarSystem); Assert.Equal(30001671, travel[^1].SolarSystemId);
        Assert.All(travel, entry => Assert.DoesNotContain("*", entry.Text));

        var local = Read("spanish-local.txt", preference, chat: true);
        Assert.Equal(2, local.Length);
        Assert.Equal("J100033", local[0].SolarSystem); Assert.Equal(31000542, local[0].SolarSystemId);
        Assert.EndsWith("Tash-Murkon Prime*.", local[1].Text);
        Assert.Equal(travel[^1].SolarSystem, local[1].SolarSystem);
        Assert.Equal(travel[^1].SolarSystemId, local[1].SolarSystemId);
    }
}
