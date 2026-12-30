#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using EveOPreview.UI;

namespace EveOPreview.Services.Esi;

internal sealed partial class EsiPreviewLookup
{
    private bool _mapVisible;

    internal void SetMapVisible(bool visible)
    {
        lock (_gate)
        {
            if (_disposed || visible == _mapVisible) return;
            _mapVisible = visible;
            Refresh();
        }
    }

    // Named EVE windows define the roster. Logs and ESI supply observations for
    // these pilots only. Reading this snapshot never starts a network request.
    internal IReadOnlyList<MapPilot> ReadMapPilots()
    {
        lock (_gate)
        {
            if (_disposed || _targets.Count == 0) return [];
            var comparer = StringComparer.OrdinalIgnoreCase;
            var connections = _sessions.Read().Characters.ToLookup(c => c.Name, comparer);
            var pilots = new List<MapPilot>(_targets.Count);
            foreach (string name in _targets.Keys.Order(comparer))
            {
                // A renamed character or duplicate connection cannot authorize work by name.
                var known = _identities?.GetCachedCharacterId(name);
                var matches = connections[name];
                var linked = matches.Count() == 1 ? matches.First().CharacterId : (long?)null;
                if (known.HasValue && linked != known) linked = null;
                var waypoint = linked.HasValue && _sessions.CanAccess(linked.Value, EsiScopes.WriteWaypoint);
                var location = linked.HasValue && _sessions.CanAccess(linked.Value, EsiScopes.ReadLocation);
                var system = _logs.CurrentSystems.ReadPosition(name);
                var esi = location && linked is long id && _locations.TryGetValue(name, out var lookup)
                    && lookup.CharacterId == id && lookup.Authorization == _sessions.AuthorizationFor(id)
                    ? system?.Esi : null;
                bool fromEsi = esi != null && (system?.Log == null || esi.ObservedAt > system.Log.ObservedAt);
                var position = fromEsi ? esi : system?.Log;
                pilots.Add(new(name, known ?? linked, position?.Id, position?.Name, position?.ObservedAt,
                    fromEsi, true, waypoint, location));
            }
            return pilots;
        }
    }
}
