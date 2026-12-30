using Avalonia.Controls;
using Avalonia.Threading;

namespace EveOPreview.UI;

public sealed partial class EsiView
{
    // Cached view data lives only as long as this page. EsiClient owns HTTP freshness and retries.
    private sealed class PilotTraining
    {
        public EsiSkills? Skills;
        public IReadOnlyList<EsiQueueEntry>? Queue;
        public bool ReadingSkills, ReadingQueue, SkillsFailed, QueueFailed;
        public DateTimeOffset SkillsRead, QueueRead;
    }

    private readonly Dictionary<long, PilotTraining> _training = new();
    private readonly DispatcherTimer _trainingTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly CancellationTokenSource _trainingStop = new();
    private EsiCharacter[] _pilots = [];
    private bool _settingPilot;
    private long? _renderedPilot;
    private DateTimeOffset _nextQueueTick;

    private void UpdateSkillCharacters(EsiCharacter[] characters)
    {
        foreach (var id in _training.Keys.Except(_rows.Keys).ToArray()) _training.Remove(id);
        foreach (var pilot in characters)
        {
            if (!pilot.CanReadQueue) _rows[pilot.CharacterId].SetTrainingTime(null);
            if (_pilots.FirstOrDefault(p => p.CharacterId == pilot.CharacterId) is not { } previous ||
                (previous.CanReadSkills == pilot.CanReadSkills && previous.CanReadQueue == pilot.CanReadQueue)) continue;
            _training.Remove(pilot.CharacterId);
            if (_renderedPilot == pilot.CharacterId) _renderedPilot = null;
        }

        bool changed = !_pilots.Select(p => (p.CharacterId, p.Name)).SequenceEqual(characters.Select(p => (p.CharacterId, p.Name)));
        _pilots = characters;
        if (!changed) return;
        int index = Array.FindIndex(_pilots, p => p.CharacterId == _choices.SkillCharacter);
        if (index < 0 && characters.Length > 0)
        {
            index = Array.FindIndex(_pilots, p => p.CanReadSkills);
            if (index < 0) index = 0;
        }
        _settingPilot = true;
        _skillCharacter.ItemsSource = _pilots.Select(p => p.Name).ToArray();
        _skillCharacter.SelectedIndex = index;
        _settingPilot = false;
        _choices.SkillCharacter = index < 0 ? null : _pilots[index].CharacterId;
        _renderedPilot = null;
    }

    private void ShowSkills(long characterId)
    {
        int index = Array.FindIndex(_pilots, p => p.CharacterId == characterId);
        if (index < 0) return;
        _choices.SkillGroup = null;
        _choices.SkillSearch = "";
        _skillSearch.Text = "";
        _skillFilter.SelectedIndex = 0;
        _cataloguePilot = _renderedPilot = null;
        _skillCharacter.SelectedIndex = index;
        _tabs.SelectedIndex = (int)Section.Skills;
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || _choices.Tab != Section.Skills) return;
            _skillCharacter.Focus();
            _tabs.BringIntoView();
        }, DispatcherPriority.Loaded);
    }

    private void UpdateTraining(bool refresh = false)
    {
        if (_disposed || _choices.Tab == Section.Alerts || TopLevel.GetTopLevel(this) is not Window window ||
            !window.IsVisible || window.WindowState == WindowState.Minimized) return;
        var now = DateTimeOffset.UtcNow;
        bool skillsPage = _choices.Tab == Section.Skills;
        if (skillsPage)
        {
            _skillsEmpty.IsVisible = _snapshot.Loading || _pilots.Length == 0;
            _skillsEmpty.Text = L(_snapshot.Loading ? "Loading…" : "No characters connected yet.");
            _skillsBody.IsVisible = !_skillsEmpty.IsVisible;
            if (_skillsEmpty.IsVisible) return;
        }
        if (_snapshot.Loading) return;

        foreach (var pilot in _pilots)
        {
            if (skillsPage && pilot.CharacterId != _choices.SkillCharacter) continue;
            if (!_training.TryGetValue(pilot.CharacterId, out var data))
                _training[pilot.CharacterId] = data = new();
            if (skillsPage && (pilot.CanReadSkills || pilot.CanReadQueue)) UpdateCatalog(refresh);

            // The Auth cards need only a finish date. Count down locally between less frequent reads.
            var queueInterval = TimeSpan.FromMinutes(skillsPage ? 1 : 5);
            if (pilot.CanReadQueue && !data.ReadingQueue && (refresh || now - data.QueueRead >= queueInterval))
                _ = ReadTrainingAsync(pilot, data, false);
            if (skillsPage && pilot.CanReadSkills && !data.ReadingSkills && (refresh || now - data.SkillsRead >= TimeSpan.FromMinutes(1)))
                _ = ReadTrainingAsync(pilot, data, true);

            if (skillsPage)
            {
                if (_renderedPilot != pilot.CharacterId || now >= _nextQueueTick || refresh) RenderSkills();
                break;
            }
            if (data.Queue != null && pilot.CanReadQueue)
                _rows[pilot.CharacterId].SetTrainingTime(new EsiTrainingQueue(data.Queue, now).Remaining);
        }
    }

    private async Task ReadTrainingAsync(EsiCharacter pilot, PilotTraining data, bool skills)
    {
        long id = pilot.CharacterId;
        if (skills) data.ReadingSkills = true;
        else data.ReadingQueue = true;
        try
        {
            if (skills)
            {
                data.Skills = await _esi.GetSkillsAsync(id, _trainingStop.Token);
                data.SkillsFailed = false;
            }
            else
            {
                data.Queue = await _esi.GetSkillQueueAsync(id, _trainingStop.Token);
                data.QueueFailed = false;
            }
        }
        catch (OperationCanceledException) when (_disposed) { return; }
        catch (Exception)
        {
            if (skills) { data.Skills = null; data.SkillsFailed = true; }
            else { data.Queue = null; data.QueueFailed = true; }
        }
        finally
        {
            if (skills) { data.ReadingSkills = false; data.SkillsRead = DateTimeOffset.UtcNow; }
            else { data.ReadingQueue = false; data.QueueRead = DateTimeOffset.UtcNow; }
        }
        if (_disposed || _training.GetValueOrDefault(id) != data || !_rows.TryGetValue(id, out var row)) return;
        if (!skills) row.SetTrainingTime(data.Queue == null ? null : new EsiTrainingQueue(data.Queue, DateTimeOffset.UtcNow).Remaining);
        if (id != _choices.SkillCharacter) return;
        _renderedPilot = null;
        if (_choices.Tab == Section.Skills) RenderSkills();
    }
}
