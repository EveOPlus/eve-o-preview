#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EveOPreview.Configuration.Implementation;
using EveOPreview.Configuration.Interface;
using EveOPreview.Services.StaticData;
using EveOPreview.UI;

namespace EveOPreview.Services.Esi;

/// <summary>The browser session belongs to the application, independent of page and profile lifetimes.</summary>
internal sealed partial class EsiWorkspace : IWorkspaceEsi, IDisposable
{
    private readonly EsiSessions _sessions;
    private readonly EsiClient _client;
    private readonly IEveSso _sso;
    private readonly ApplicationPreferences? _preferences;
    private readonly IProfileManager? _profiles;
    private readonly StaticDataService? _staticData;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private readonly SemaphoreSlim _queueReads = new(3);
    private EsiSignIn? _login;
    private string _message = "";
    public event Action? Changed;

    public EsiWorkspace(EsiSessions sessions, EsiClient client, IEveSso sso, ApplicationPreferences? preferences = null,
        IProfileManager? profiles = null, StaticDataService? staticData = null)
    {
        (_sessions, _client, _sso) = (sessions, client, sso);
        _preferences = preferences;
        _profiles = profiles;
        _staticData = staticData;
        if (_staticData != null) _staticData.DataReplaced += Notify;
        sessions.Changed += Notify;
    }

    private void Notify() => Changed?.Invoke();

    public EsiSnapshot Read()
    {
        var snapshot = _sessions.Read();
        lock (_gate) return snapshot with
        {
            Characters = snapshot.Characters.Select(c => c with
            {
                CanReadSkills = _sessions.CanAccess(c.CharacterId, EsiScopes.ReadSkills),
                CanReadQueue = _sessions.CanAccess(c.CharacterId, EsiScopes.ReadSkillQueue)
            }).ToArray(),
            WarnOnTrainingImplants = _preferences?.WarnOnTrainingImplants == true,
            StaticDataBuild = _staticData?.Build,
            Connecting = _login != null, Message = snapshot.Message.Length == 0 ? _message : snapshot.Message
        };
    }

    public async Task<IReadOnlyList<EsiSkillDefinition>> GetSkillCatalogAsync(CancellationToken cancellation) =>
        _staticData == null ? [] : (await _staticData.ReadEsiCatalogAsync(cancellation).ConfigureAwait(false)).Skills;

    public async Task<EsiSkills> GetSkillsAsync(long characterId, CancellationToken cancellation)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation, _stop.Token);
        var result = await _client.GetSkillsAsync(characterId, stop.Token).ConfigureAwait(false);
        return new(result.TotalSp, result.UnallocatedSp, result.Skills.Select(s =>
            new EsiSkill(s.SkillId, s.TrainedSkillLevel, s.ActiveSkillLevel, s.SkillpointsInSkill)).ToArray());
    }

    public async Task<IReadOnlyList<EsiQueueEntry>> GetSkillQueueAsync(long characterId, CancellationToken cancellation)
    {
        // The Auth overview can have dozens of characters. Bound fan-out independently of preview lookups.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation, _stop.Token);
        await _queueReads.WaitAsync(stop.Token).ConfigureAwait(false);
        try
        {
            var entries = await _client.GetSkillQueueAsync(characterId, stop.Token).ConfigureAwait(false);
            return entries.OrderBy(e => e.QueuePosition).Select(e => new EsiQueueEntry(e.SkillId, e.QueuePosition,
                e.FinishedLevel, e.StartDate, e.FinishDate, e.TrainingStartSp, e.LevelStartSp, e.LevelEndSp)).ToArray();
        }
        finally { _queueReads.Release(); }
    }

    public Task<CommandResult> SetTrainingWarningAsync(bool enabled)
    {
        try
        {
            if (_preferences == null) return Task.FromResult(CommandResult.Error("Settings unavailable."));
            _preferences.SetTrainingWarning(enabled);
            Notify();
            return Task.FromResult(CommandResult.Ok());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Task.FromResult(CommandResult.Error("Could not save settings."));
        }
    }

    public async Task<CommandResult> ConnectAsync(IReadOnlyList<string> scopes, long? characterId = null,
        bool privateWindow = false)
    {
        var selection = scopes.Distinct(StringComparer.Ordinal).ToArray();
        if (selection.Length == 0) return CommandResult.Error("Choose at least one permission.");
        if (selection.Except(EsiScopes.All).Any()) return CommandResult.Error("Unknown ESI permission.");
        await _sessions.Ready.ConfigureAwait(false);
        var snapshot = _sessions.Read();
        if (snapshot.Message.Length > 0) return CommandResult.Error(snapshot.Message);
        var generation = characterId.HasValue ? _sessions.AuthorizationFor(characterId.Value) : null;
        if (characterId != null && generation == null)
            return CommandResult.Error("This character is disconnected.");
        lock (_gate)
        {
            if (_stop.IsCancellationRequested) return CommandResult.Error("Sign-in cancelled.");
            if (_login != null) return CommandResult.Error("A sign-in is already in progress.");
            var login = _login = new EsiSignIn(_stop.Token, privateWindow);
            _message = "Continue in your browser.";
            _ = Task.Run(() => RunAsync(login, selection, characterId, generation));
        }
        Notify();
        return CommandResult.Ok("Continue in your browser.");
    }

    private async Task RunAsync(EsiSignIn login, string[] selection, long? target, Guid? generation)
    {
        int connected = 0;
        string outcome;
        try
        {
            await _sso.RunAsync(selection, grant =>
            {
                if (target.HasValue && target != grant.CharacterId)
                    throw new EsiException("You chose a different character. Sign in again with the selected character.");
                return _sessions.ConnectAsync(grant, target.HasValue ? null : selection, login.Token, generation, () =>
                {
                    // Count both direct sign-ins and replacements confirmed on the browser receipt.
                    target = null;
                    generation = null;
                    connected++;
                });
            }, Report, login).ConfigureAwait(false);
            outcome = connected > 0 ? "Sign-in complete." : "No character was connected.";
        }
        catch (OperationCanceledException) when (login.Token.IsCancellationRequested) { outcome = "Sign-in cancelled."; }
        catch (EsiException ex) { outcome = ex.Message; }
        catch { outcome = "EVE sign-in failed. Try again."; }
        lock (_gate)
        {
            _login = null;
            _message = outcome;
            login.Dispose();
        }
        Notify();
    }

    private void Report(string message)
    {
        lock (_gate) _message = message;
        Notify();
    }

    public void RestartSignIn()
    {
        lock (_gate) _login?.Restart();
    }

    public void Cancel()
    {
        lock (_gate) _login?.Cancel();
    }

    public async Task<CommandResult> DisconnectAsync(long characterId)
    {
        try
        {
            await _sessions.DisconnectAsync(characterId, _stop.Token).ConfigureAwait(false);
            Report("Disconnected");
            return CommandResult.Ok("Disconnected");
        }
        catch (EsiException ex) { return CommandResult.Error(ex.Message); }
        catch (OperationCanceledException) { return CommandResult.Cancelled(); }
    }

    public async Task<CommandResult> CheckOnlineAsync(long characterId)
    {
        try
        {
            bool online = await _client.GetOnlineAsync(characterId, _stop.Token).ConfigureAwait(false);
            return CommandResult.Ok(online ? "Online" : "Offline");
        }
        catch (EsiException ex) { return CommandResult.Error(ex.Message); }
        catch (OperationCanceledException) { return CommandResult.Cancelled(); }
    }

    public void Dispose()
    {
        _sessions.Changed -= Notify;
        if (_staticData != null) _staticData.DataReplaced -= Notify;
        _stop.Cancel();
    }
}
