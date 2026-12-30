using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using EveOPreview.Services.Esi;
using EveOPreview.UI;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed partial class EsiSkillWorkspaceTests : IDisposable
{
    private const string Skills = "esi-skills.read_skills.v1";
    private const string Queue = "esi-skills.read_skillqueue.v1";
    private static CancellationToken Stop => TestContext.Current.CancellationToken;
    private readonly string _root = Directory.CreateTempSubdirectory("EveOPreview-EsiSkills-").FullName;
    private readonly OfflineEve _eve = new();
    private readonly EsiSessions _sessions;
    private readonly EsiClient _client;
    private readonly EsiWorkspace _workspace;

    public EsiSkillWorkspaceTests()
    {
        _sessions = new(new EsiStore(Path.Combine(_root, "Esi.sqlite")), _eve, TimeProvider.System, automatic: false);
        _client = new(_sessions, EsiHttp.CreateClient(_eve), new(), () => DateTimeOffset.UtcNow);
        _workspace = new(_sessions, _client, _eve);
    }

    private Task Connect(long id, params string[] scopes) =>
        _sessions.ConnectAsync(new(id, "Pilot " + id, "owner", scopes, DateTimeOffset.UtcNow.AddMinutes(20),
            "mock-access", "mock-refresh"), [Skills, Queue], Stop);

    [Fact]
    public async Task OverviewAndRequestsUseEachActualGrantIndependentlyOfSavedPreferences()
    {
        await Connect(42, Skills);
        await Connect(43, Queue);
        await Connect(44, "esi-location.read_online.v1");
        var snapshot = _workspace.Read();
        Assert.Equal(new[] { Skills, Queue }, snapshot.PreferredScopes);
        var characters = snapshot.Characters.ToDictionary(c => c.CharacterId);
        Assert.True(characters[42].CanReadSkills);
        Assert.False(characters[42].CanReadQueue);
        Assert.False(characters[43].CanReadSkills);
        Assert.True(characters[43].CanReadQueue);
        Assert.False(characters[44].CanReadSkills);
        Assert.False(characters[44].CanReadQueue);
        await Assert.ThrowsAsync<EsiException>(() => _workspace.GetSkillQueueAsync(42, Stop));
        await Assert.ThrowsAsync<EsiException>(() => _workspace.GetSkillsAsync(43, Stop));
        var missing = await Assert.ThrowsAsync<EsiException>(() => _workspace.GetSkillQueueAsync(99, Stop));
        Assert.True(missing.NeedsLogin);
        Assert.Empty(_eve.Requests);
        await _workspace.GetSkillsAsync(42, Stop);
        await _workspace.GetSkillQueueAsync(43, Stop);
        Assert.Equal(new[] { "/characters/42/skills", "/characters/43/skillqueue" }, _eve.Requests);
    }

    [Fact]
    public async Task WorkspaceMapsSkillsAndOrdersQueueByPositionWithoutInventingDatesOrPoints()
    {
        await Connect(42, Skills, Queue);
        var skills = await _workspace.GetSkillsAsync(42, Stop);
        Assert.Equal(256000L, skills.TotalSp);
        Assert.Equal(1000L, skills.UnallocatedSp);
        Assert.Equal(new EsiSkill(3300, 5, 4, 256000), Assert.Single(skills.Skills));
        var queue = await _workspace.GetSkillQueueAsync(42, Stop);
        var start = new DateTimeOffset(2026, 11, 19, 11, 0, 0, TimeSpan.Zero);
        Assert.Equal(new[]
        {
            new EsiQueueEntry(3301, 0, 2, start, start.AddHours(1), 300, 250, 1415),
            new EsiQueueEntry(3301, 1, 3)
        }, queue);
    }

    [Fact]
    public async Task RevokedGrantHidesBothCapabilitiesAndBlocksEvenFreshCacheHits()
    {
        await Connect(42, Skills, Queue);
        var before = Assert.Single(_workspace.Read().Characters);
        Assert.True(before.CanReadSkills);
        Assert.True(before.CanReadQueue);
        await _workspace.GetSkillsAsync(42, Stop);
        await _workspace.GetSkillQueueAsync(42, Stop);
        await Assert.ThrowsAsync<EsiException>(() => _sessions.GetAccessAsync(42, [Skills], "mock-access", Stop));
        var after = Assert.Single(_workspace.Read().Characters);
        Assert.True(after.NeedsLogin);
        Assert.Equal(before.Scopes, after.Scopes);
        Assert.False(after.CanReadSkills);
        Assert.False(after.CanReadQueue);
        await Assert.ThrowsAsync<EsiException>(() => _workspace.GetSkillsAsync(42, Stop));
        await Assert.ThrowsAsync<EsiException>(() => _workspace.GetSkillQueueAsync(42, Stop));
        Assert.Equal(2, _eve.Requests.Count);
    }

    public void Dispose()
    {
        _workspace.Dispose();
        _client.Dispose();
        _sessions.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private sealed class OfflineEve : HttpMessageHandler, IEveSso
    {
        internal readonly ConcurrentQueue<string> Requests = new();
        internal Func<string, CancellationToken, Task> BeforeResponse;
        internal string QueueResponse;

        public Task<EsiGrant> RefreshAsync(string refreshToken, CancellationToken cancellation) =>
            throw new EsiException("Revoked", needsLogin: true);

        public Task RunAsync(IReadOnlyList<string> scopes, Func<EsiGrant, Task> connected,
            Action<string> status, EsiSignIn signIn) => throw new InvalidOperationException();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri.AbsolutePath;
            Requests.Enqueue(path);
            if (BeforeResponse != null) await BeforeResponse(path, cancellationToken);
            string body = request.RequestUri.Segments[^1] switch
            {
                "skills" => """
                    {"total_sp":256000,"unallocated_sp":1000,"skills":[
                        {"skill_id":3300,"trained_skill_level":5,"active_skill_level":4,"skillpoints_in_skill":256000}
                    ]}
                    """,
                "skillqueue" => QueueResponse ?? """
                    [
                        {"skill_id":3301,"queue_position":1,"finished_level":3},
                        {"skill_id":3301,"queue_position":0,"finished_level":2,
                         "start_date":"2026-11-19T11:00:00Z","finish_date":"2026-11-19T12:00:00Z",
                         "training_start_sp":300,"level_start_sp":250,"level_end_sp":1415}
                    ]
                    """,
                _ => throw new InvalidOperationException()
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
        }
    }
}
