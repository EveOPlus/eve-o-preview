using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using EveOPreview.Services.Esi;
using EveOPreview.UI;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed class EsiSkillJsonTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);
    private static readonly EsiSkillDefinition[] Catalog =
    [
        new(3300, "Gunnery", 255, "Gunnery", 1),
        new(3392, "Mechanics", 1210, "Armor", 1),
        new(33078, "Armor Layering", 1210, "Armor", 3),
        new(3444, "Test skill", 1, "Test group", 1)
    ];

    private static EsiCharacter Pilot(long id, string name) => new(id, name, ["private scope"],
        DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddHours(1), "private status", true)
        { CanReadSkills = true, CanReadQueue = true };

    [Fact]
    public void ExportsOnlyTheRequestedFieldsWithIndentedPascalCaseAndNoBom()
    {
        var skills = new EsiSkills(256000, null, [new(3300, 5, 4, 256000)]);
        var active = new EsiQueueEntry(3392, 0, 2, Now.AddHours(-1), Now.AddHours(1), 500, 250, 1415);
        var json = EsiSkillJson.Format([(Pilot(42, "Pilot"), skills, [active])], Now, Catalog);
        Assert.StartsWith("{", json);
        Assert.Contains("\n  \"Characters\": [", json);
        var expected = JsonNode.Parse("""
            {
              "Characters": [
                {
                  "CharacterId": 42,
                  "Name": "Pilot",
                  "TotalSp": 256000,
                  "UnallocatedSp": null,
                  "Skills": [
                    {
                      "SkillId": 3300,
                      "Name": "Gunnery",
                      "GroupId": 255,
                      "GroupName": "Gunnery",
                      "TrainedLevel": 5,
                      "ActiveLevel": 4,
                      "Points": 256000
                    }
                  ],
                  "TrainingQueue": [
                    {
                      "QueuePosition": 0,
                      "SkillId": 3392,
                      "Name": "Mechanics",
                      "TargetLevel": 2,
                      "IsTraining": true,
                      "StartDate": "2026-11-19T11:00:00+00:00",
                      "FinishDate": "2026-11-19T13:00:00+00:00",
                      "TrainingStartSp": 500,
                      "LevelStartSp": 250,
                      "LevelEndSp": 1415
                    }
                  ]
                }
              ]
            }
            """);
        Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(json)), json);
    }

    [Fact]
    public void KeepsPilotOrderEmptyPilotsAndInjectedLevelsAndSortsByGroupThenSkill()
    {
        var skills = new EsiSkills(8000, 100, [
            new(3300, 3, 2, 8000),
            new(3392, 0, 0, 0),
            new(33078, 0, 0, 0)
        ]);
        const string name = "Éclair, \"One\"\r\n二";
        using var document = JsonDocument.Parse(EsiSkillJson.Format([
            (Pilot(42, "Zulu"), skills, null),
            (Pilot(30, name), new EsiSkills(0, null, []), []),
            (Pilot(25, "Alpha"), new EsiSkills(250, null, [new(3300, 1, 1, 250)]), [])
        ], Now, Catalog));
        var pilots = document.RootElement.GetProperty("Characters");
        Assert.Equal(new long[] { 42, 30, 25 }, pilots.EnumerateArray().Select(p => p.GetProperty("CharacterId").GetInt64()));
        Assert.Equal(100L, pilots[0].GetProperty("UnallocatedSp").GetInt64());
        var rows = pilots[0].GetProperty("Skills");
        Assert.Equal(new long[] { 33078, 3392, 3300 }, rows.EnumerateArray().Select(s => s.GetProperty("SkillId").GetInt64()));
        Assert.Equal(0, rows[0].GetProperty("TrainedLevel").GetInt32());
        Assert.Equal(0, rows[0].GetProperty("ActiveLevel").GetInt32());
        Assert.Equal(0L, rows[0].GetProperty("Points").GetInt64());
        Assert.Equal(3300L, skills.Skills[0].SkillId);
        Assert.Equal(name, pilots[1].GetProperty("Name").GetString());
        Assert.Empty(pilots[1].GetProperty("Skills").EnumerateArray());
        Assert.Equal(250L, pilots[2].GetProperty("Skills")[0].GetProperty("Points").GetInt64());
    }

    [Fact]
    public void UnknownSkillsKeepNumericIdsAndPointsAndUseExplicitNullMetadata()
    {
        var skills = new EsiSkills(6_000_000_000, null, [
            new(10_000_000_000, 4, 3, 6_000_000_000),
            new(999_999, 0, 0, 0),
            new(3444, 0, 0, 0)
        ]);
        using var document = JsonDocument.Parse(EsiSkillJson.Format([(Pilot(4_500_000_000, "Pilot"), skills, null)], Now, Catalog));
        var pilot = document.RootElement.GetProperty("Characters")[0];
        Assert.Equal(4_500_000_000L, pilot.GetProperty("CharacterId").GetInt64());
        var rows = pilot.GetProperty("Skills");
        Assert.Equal(new long[] { 3444, 999_999, 10_000_000_000 }, rows.EnumerateArray().Select(s => s.GetProperty("SkillId").GetInt64()));
        Assert.Equal(6_000_000_000L, rows[2].GetProperty("Points").GetInt64());
        foreach (var row in rows.EnumerateArray().Skip(1))
        {
            Assert.Equal(JsonValueKind.Null, row.GetProperty("Name").ValueKind);
            Assert.Equal(JsonValueKind.Null, row.GetProperty("GroupId").ValueKind);
            Assert.Equal(JsonValueKind.Null, row.GetProperty("GroupName").ValueKind);
        }
    }

    [Fact]
    public void KeepsQueuePositionsAndSuccessiveLevelsAndMarksOnlyTheActiveLevel()
    {
        var done = new EsiQueueEntry(3300, 0, 1, FinishDate: Now);
        var active = new EsiQueueEntry(3300, 1, 2, Now, Now.AddHours(1));
        var future = new EsiQueueEntry(3300, 2, 3, Now.AddHours(1), Now.AddHours(4));
        var skills = new EsiSkills(250, 0, [new(3300, 1, 1, 250)]);
        using var document = JsonDocument.Parse(EsiSkillJson.Format([
            (Pilot(42, "Pilot"), skills, [future, done, active])
        ], Now, Catalog));
        var queue = document.RootElement.GetProperty("Characters")[0].GetProperty("TrainingQueue");
        Assert.Equal(new[] { 1, 2 }, queue.EnumerateArray().Select(entry => entry.GetProperty("QueuePosition").GetInt32()));
        Assert.Equal(new[] { 2, 3 }, queue.EnumerateArray().Select(entry => entry.GetProperty("TargetLevel").GetInt32()));
        Assert.True(queue[0].GetProperty("IsTraining").GetBoolean());
        Assert.False(queue[1].GetProperty("IsTraining").GetBoolean());
        Assert.Equal(new[]
        {
            "QueuePosition", "SkillId", "Name", "TargetLevel", "IsTraining",
            "StartDate", "FinishDate", "TrainingStartSp", "LevelStartSp", "LevelEndSp"
        }, queue[0].EnumerateObject().Select(property => property.Name));
    }

    [Fact]
    public void PausedUnknownSkillRetainsItsIdAndMissingFields()
    {
        var paused = new EsiQueueEntry(999999, 0, 5);
        using var document = JsonDocument.Parse(EsiSkillJson.Format([
            (Pilot(42, "Pilot"), new EsiSkills(0, null, []), [paused])
        ], Now, Catalog));
        var entry = Assert.Single(document.RootElement.GetProperty("Characters")[0].GetProperty("TrainingQueue").EnumerateArray());
        Assert.Equal(999999L, entry.GetProperty("SkillId").GetInt64());
        Assert.Equal(5, entry.GetProperty("TargetLevel").GetInt32());
        Assert.False(entry.GetProperty("IsTraining").GetBoolean());
        foreach (var key in new[] { "Name", "StartDate", "FinishDate", "TrainingStartSp", "LevelStartSp", "LevelEndSp" })
            Assert.Equal(JsonValueKind.Null, entry.GetProperty(key).ValueKind);
    }

    [Fact]
    public void UnavailableQueuesAreNullWhileEmptyAndCompletedQueuesAreEmptyArrays()
    {
        var skills = new EsiSkills(0, null, []);
        var done = new EsiQueueEntry(3300, 0, 1, FinishDate: Now.AddMinutes(-1));
        using var document = JsonDocument.Parse(EsiSkillJson.Format([
            (Pilot(42, "Missing scope") with { CanReadQueue = false }, skills, null),
            (Pilot(43, "Fetch failed"), skills, null),
            (Pilot(44, "No entries"), skills, []),
            (Pilot(45, "All done"), skills, [done])
        ], Now, Catalog));
        var pilots = document.RootElement.GetProperty("Characters");
        Assert.Equal(JsonValueKind.Null, pilots[0].GetProperty("TrainingQueue").ValueKind);
        Assert.Equal(JsonValueKind.Null, pilots[1].GetProperty("TrainingQueue").ValueKind);
        Assert.Empty(pilots[2].GetProperty("TrainingQueue").EnumerateArray());
        Assert.Empty(pilots[3].GetProperty("TrainingQueue").EnumerateArray());
    }

    [Fact]
    public void EmptyInputHasAnEmptyCharactersArray()
    {
        using var document = JsonDocument.Parse(EsiSkillJson.Format([], Now, []));
        Assert.Empty(document.RootElement.GetProperty("Characters").EnumerateArray());
    }
}
