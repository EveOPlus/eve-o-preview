using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace EveOPreview.Services.Logs;

/// <summary>Shared current-system knowledge, independent of combat totals and the visible client list.
/// The latest observation wins. A log wins ties and survives removal of the ESI source.</summary>
public sealed class CharacterSystemCache
{
    internal sealed record Observation(string Name, DateTimeOffset ObservedAt, long? Id);
    internal sealed record KnownSystem(Observation Log, Observation Esi)
    {
        public Observation Current => Esi ?? Log;
    }
    private readonly ConcurrentDictionary<string, KnownSystem> _systems = new(StringComparer.OrdinalIgnoreCase);
    public event Action Changed;

    public string GetSystem(string character) => ReadPosition(character)?.Current.Name;

    // Read both sources together. A log can supersede the ESI sample between map refreshes.
    internal KnownSystem ReadPosition(string character) => _systems.GetValueOrDefault(character);

    // The caller timestamps the start of the request. A jump logged during the round trip must win.
    internal bool ObserveEsi(string character, long id, string system, DateTimeOffset observedAt)
    {
        if (id <= 0 || string.IsNullOrWhiteSpace(character) || string.IsNullOrWhiteSpace(system)) return false;
        var observation = new Observation(system, observedAt, id);
        while (true)
        {
            _systems.TryGetValue(character, out var previous);
            if (previous?.Log?.ObservedAt >= observedAt || previous?.Esi?.ObservedAt > observedAt
                || previous?.Esi == observation) return false;
            // Advance freshness even for an unchanged response to guard against delayed log replays.
            var next = new KnownSystem(previous?.Log, observation);
            if (previous == null ? _systems.TryAdd(character, next) : _systems.TryUpdate(character, next, previous))
                return NotifyChange(previous?.Current, observation);
        }
    }

    internal bool ForgetFallback(string character)
    {
        while (_systems.TryGetValue(character, out var current) && current.Esi != null)
        {
            bool removed = current.Log == null
                ? _systems.TryRemove(new KeyValuePair<string, KnownSystem>(character, current))
                : _systems.TryUpdate(character, new(current.Log, null), current);
            if (removed) return NotifyChange(current.Esi, current.Log);
        }
        return false;
    }

    internal (string Name, long Id, DateTimeOffset ObservedAt)? GetFallback(string character) =>
        ReadPosition(character)?.Esi is { Id: long id } esi
            ? (esi.Name, id, esi.ObservedAt) : null;

    public void Observe(string character, string system, DateTimeOffset observedAt) =>
        Observe(character, system, observedAt, null);

    internal void Observe(string character, string system, DateTimeOffset observedAt, long? id)
    {
        if (string.IsNullOrWhiteSpace(character) || string.IsNullOrWhiteSpace(system)) return;
        while (true)
        {
            _systems.TryGetValue(character, out var previous);
            var log = previous?.Log;
            if (log != null && (log.ObservedAt > observedAt ||
                (log.ObservedAt == observedAt && log.Name == system && log.Id == id))) return;
            var next = new KnownSystem(new(system, observedAt, id),
                previous?.Esi?.ObservedAt > observedAt ? previous.Esi : null);
            if (previous == null ? !_systems.TryAdd(character, next) : !_systems.TryUpdate(character, next, previous)) continue;
            NotifyChange(previous?.Current, next.Current);
            return;
        }
    }

    private bool NotifyChange(Observation previous, Observation current)
    {
        if (previous != null && current != null && previous.Name == current.Name
            && (previous.Id == null || current.Id == null || previous.Id == current.Id))
            return false;
        Changed?.Invoke();
        return true;
    }
}
