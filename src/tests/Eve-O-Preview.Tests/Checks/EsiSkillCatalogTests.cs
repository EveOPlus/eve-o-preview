using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using EveOPreview.Services.Esi;
using EveOPreview.Services.StaticData;
using EveOPreview.UI;
using Serilog;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed partial class EsiSkillWorkspaceTests
{
    [Fact]
    public async Task InstallingSharedDataUpdatesSkillsAndBothListsInTheExportWithoutNewCharacterRequests()
    {
        using var logger = new LoggerConfiguration().CreateLogger();
        var archive = new StaticDataTests.EsiExportHandler();
        using var data = new StaticDataService(Path.Combine(_root, "StaticData"), logger, archive);
        using var workspace = new EsiWorkspace(_sessions, _client, _eve, staticData: data);
        await Connect(42, Skills, Queue);
        _eve.QueueResponse = """[{"skill_id":3301,"queue_position":0,"finished_level":3}]""";

        Assert.Null(workspace.Read().StaticDataBuild);
        Assert.Empty(await workspace.GetSkillCatalogAsync(Stop));
        Assert.Equal(1, (await workspace.ExportSkillsAsync(42, Picker(ExportPath), Stop)).Exported);
        using var before = JsonDocument.Parse(File.ReadAllBytes(ExportPath));
        var character = before.RootElement.GetProperty("Characters")[0];
        Assert.Equal(JsonValueKind.Null, character.GetProperty("Skills")[0].GetProperty("Name").ValueKind);
        Assert.Equal(JsonValueKind.Null, character.GetProperty("TrainingQueue")[0].GetProperty("Name").ValueKind);

        int? announced = null;
        workspace.Changed += () => announced = workspace.Read().StaticDataBuild;
        Assert.True((await data.UpdateStaticDataAsync()).Success);
        Assert.Equal(42, announced);
        var skills = await workspace.GetSkillCatalogAsync(Stop);
        Assert.Contains(new EsiSkillDefinition(3300, "Sample Gunnery", 255, "Synthetic Gunnery", 1), skills);
        Assert.Contains(new EsiSkillDefinition(3301, "Sample Turret", 255, "Synthetic Gunnery", 2), skills);
        Assert.Equal(1, (await workspace.ExportSkillsAsync(null, Picker(ExportPath), Stop)).Exported);
        using var after = JsonDocument.Parse(File.ReadAllBytes(ExportPath));
        character = after.RootElement.GetProperty("Characters")[0];
        var skill = character.GetProperty("Skills")[0];
        Assert.Equal("Sample Gunnery", skill.GetProperty("Name").GetString());
        Assert.Equal("Synthetic Gunnery", skill.GetProperty("GroupName").GetString());
        Assert.Equal("Sample Turret", character.GetProperty("TrainingQueue")[0].GetProperty("Name").GetString());
        Assert.Equal(new[] { "/characters/42/skills", "/characters/42/skillqueue" }, _eve.Requests);
    }
}
