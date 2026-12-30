using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using EveOPreview.Configuration.Implementation;
using EveOPreview.Configuration.Interface;
using EveOPreview.Services.Esi;
using EveOPreview.Tests.Infrastructure;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed partial class EsiSkillWorkspaceTests
{
    private FilePickerSaveOptions _saveOptions;
    private int _pickerCalls;
    private string ExportPath => Path.Combine(_root, "Skills.json");

    private IStorageProvider Picker(string path) => Stub.Create<IStorageProvider>((method, args) =>
    {
        if (method.Name == "get_CanSave") return true;
        if (args.FirstOrDefault() is not FilePickerSaveOptions options) return Stub.Default(method.ReturnType);
        _saveOptions = options;
        _pickerCalls++;
        IStorageFile selection = path == null ? null : Stub.Create<IStorageFile>((get, _) =>
            get.Name == "get_Path" ? new Uri(path) : Stub.Default(get.ReturnType));
        return Task.FromResult(selection);
    });

    [Fact]
    public async Task ExportUsesOnePickerAndReusesFreshSkillsAndTrainingQueueForExportAll()
    {
        await Connect(43, Skills, Queue);
        await Connect(42, Skills);
        var now = DateTimeOffset.UtcNow;
        _eve.QueueResponse = JsonSerializer.Serialize(new[]
        {
            new { skill_id = 3301, queue_position = 2, finished_level = 3, start_date = now.AddHours(1), finish_date = now.AddHours(4) },
            new { skill_id = 3301, queue_position = 0, finished_level = 1, start_date = now.AddHours(-2), finish_date = now.AddHours(-1) },
            new { skill_id = 3301, queue_position = 1, finished_level = 2, start_date = now.AddHours(-1), finish_date = now.AddHours(1) }
        });
        var result = await _workspace.ExportSkillsAsync(43, Picker(ExportPath), Stop);
        Assert.Equal(1, result.Exported);
        Assert.Empty(result.Skipped);
        Assert.Empty(result.UnavailableQueues);
        Assert.Equal(1, _pickerCalls);
        Assert.True(_saveOptions.ShowOverwritePrompt);
        Assert.EndsWith("Pilot 43.json", _saveOptions.SuggestedFileName);
        Assert.Equal("json", _saveOptions.DefaultExtension);
        Assert.Equal("*.json", Assert.Single(Assert.Single(_saveOptions.FileTypeChoices).Patterns));
        Assert.Equal(new[] { "/characters/43/skills", "/characters/43/skillqueue" }, _eve.Requests);
        using var single = JsonDocument.Parse(File.ReadAllBytes(ExportPath));
        var pilot = Assert.Single(single.RootElement.GetProperty("Characters").EnumerateArray());
        Assert.Equal(43, pilot.GetProperty("CharacterId").GetInt32());
        Assert.Equal(3300, pilot.GetProperty("Skills")[0].GetProperty("SkillId").GetInt32());
        Assert.Equal(JsonValueKind.Null, pilot.GetProperty("Skills")[0].GetProperty("Name").ValueKind);
        var queue = pilot.GetProperty("TrainingQueue");
        Assert.Equal(2, queue.GetArrayLength());
        Assert.Equal(JsonValueKind.Null, queue[0].GetProperty("Name").ValueKind);
        Assert.True(queue[0].GetProperty("IsTraining").GetBoolean());
        Assert.Equal(2, queue[0].GetProperty("TargetLevel").GetInt32());
        Assert.False(queue[1].GetProperty("IsTraining").GetBoolean());
        Assert.Equal(3, queue[1].GetProperty("TargetLevel").GetInt32());

        result = await _workspace.ExportSkillsAsync(null, Picker(ExportPath), Stop);
        Assert.Equal(2, result.Exported);
        Assert.Empty(result.Skipped);
        Assert.Equal("Pilot 42", Assert.Single(result.UnavailableQueues));
        Assert.Equal(2, _pickerCalls);
        Assert.DoesNotContain("Pilot", _saveOptions.SuggestedFileName);
        Assert.Equal(new[] { "/characters/43/skills", "/characters/43/skillqueue", "/characters/42/skills" }, _eve.Requests);
        using var all = JsonDocument.Parse(File.ReadAllBytes(ExportPath));
        var characters = all.RootElement.GetProperty("Characters");
        Assert.Equal(new[] { 42, 43 }, characters.EnumerateArray().Select(p => p.GetProperty("CharacterId").GetInt32()));
        Assert.Equal(JsonValueKind.Null, characters[0].GetProperty("TrainingQueue").ValueKind);
        Assert.Equal(pilot.GetRawText(), characters[1].GetRawText());
    }

    [Fact]
    public async Task ExportDistinguishesEmptyAndFailedQueuesAndNeverLosesTheSkillList()
    {
        await Connect(42, Skills, Queue);
        await Connect(43, Skills, Queue);
        await Connect(44, Skills, Queue);
        _eve.QueueResponse = "[]";
        _eve.BeforeResponse = (path, _) => path is "/characters/43/skillqueue" or "/characters/44/skills"
            ? throw new HttpRequestException() : Task.CompletedTask;

        var result = await _workspace.ExportSkillsAsync(null, Picker(ExportPath), Stop);
        Assert.Equal(2, result.Exported);
        Assert.Equal("Pilot 44", Assert.Single(result.Skipped));
        Assert.Equal("Pilot 43", Assert.Single(result.UnavailableQueues));
        Assert.DoesNotContain("/characters/44/skillqueue", _eve.Requests);
        using var all = JsonDocument.Parse(File.ReadAllBytes(ExportPath));
        var characters = all.RootElement.GetProperty("Characters");
        Assert.Empty(characters[0].GetProperty("TrainingQueue").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, characters[1].GetProperty("TrainingQueue").ValueKind);
        Assert.Single(characters[1].GetProperty("Skills").EnumerateArray());
    }

    [Fact]
    public async Task ExportAllSkipsMissingPermissionsAndIndividualFailuresAndBoundsConcurrentReads()
    {
        await Connect(40, Queue);
        for (int id = 41; id <= 48; id++) await Connect(id, Skills);
        int active = 0;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _eve.BeforeResponse = async (path, token) =>
        {
            int current = Interlocked.Increment(ref active);
            try
            {
                Assert.InRange(current, 1, 3);
                if (current == 3) release.TrySetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
                if (path == "/characters/43/skills") throw new HttpRequestException();
            }
            finally { Interlocked.Decrement(ref active); }
        };
        var result = await _workspace.ExportSkillsAsync(null, Picker(ExportPath), Stop);
        Assert.Equal(7, result.Exported);
        Assert.Equal(new[] { "Pilot 40", "Pilot 43" }, result.Skipped);
        Assert.Equal(1, _pickerCalls);
        Assert.Equal(Enumerable.Range(41, 8).Select(id => $"/characters/{id}/skills"), _eve.Requests.Order());
        using var saved = JsonDocument.Parse(File.ReadAllBytes(ExportPath));
        Assert.Equal(new[] { 41, 42, 44, 45, 46, 47, 48 },
            saved.RootElement.GetProperty("Characters").EnumerateArray().Select(p => p.GetProperty("CharacterId").GetInt32()));
    }

    [Fact]
    public async Task CancelOrNoUsableDataKeepsThePreviousExport()
    {
        File.WriteAllText(ExportPath, "previous");
        await Connect(42, Queue);
        Assert.Equal(0, (await _workspace.ExportSkillsAsync(null, Picker(ExportPath), Stop)).Exported);
        Assert.Equal(0, _pickerCalls);
        await Connect(43, Skills);
        Assert.Null(await _workspace.ExportSkillsAsync(null, Picker(null), Stop));
        Assert.Empty(_eve.Requests);

        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Stop);
        _eve.BeforeResponse = (_, token) =>
        {
            cancel.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _workspace.ExportSkillsAsync(null, Picker(ExportPath), cancel.Token));
        _eve.BeforeResponse = (_, _) => throw new HttpRequestException();
        var result = await _workspace.ExportSkillsAsync(null, Picker(ExportPath), Stop);
        Assert.Equal(0, result.Exported);
        Assert.Equal(new[] { "Pilot 42", "Pilot 43" }, result.Skipped);
        Assert.Equal("previous", File.ReadAllText(ExportPath));
    }

    [Fact]
    public async Task ExportProtectsManagedJsonAndCleansUpFailedWrites()
    {
        await Connect(42, Skills);
        var profiles = Stub.Create<IProfileManager>((method, _) => method.Name == "get_ProfileRootDirectory"
            ? Path.Combine(_root, "Profiles") : Stub.Default(method.ReturnType));
        var preferences = new ApplicationPreferences(Path.Combine(_root, "settings.json"), Serilog.Log.Logger);
        using var workspace = new EsiWorkspace(_sessions, _client, _eve, preferences, profiles);
        foreach (string path in new[] { preferences.FilePath, Path.Combine(profiles.ProfileRootDirectory, "Default", "EVE-O Preview.json"),
            Path.Combine(_root, "Esi.sqlite") })
            await Assert.ThrowsAsync<InvalidDataException>(() => workspace.ExportSkillsAsync(42, Picker(path), Stop));
        Assert.Empty(_eve.Requests);
        File.WriteAllText(ExportPath, "previous");
        string[] before = Directory.GetFiles(_root).Order().ToArray();
        using (File.OpenRead(ExportPath))
        {
            var error = await Record.ExceptionAsync(() => workspace.ExportSkillsAsync(42, Picker(ExportPath), Stop));
            Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
        }
        Assert.Equal(before, Directory.GetFiles(_root).Order());
        Assert.Equal("previous", File.ReadAllText(ExportPath));
    }
}
