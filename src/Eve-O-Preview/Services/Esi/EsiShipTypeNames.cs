#nullable enable
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EveOPreview.Services.StaticData;

namespace EveOPreview.Services.Esi;

/// <summary>Share installed hull names across pilots. Lookups run on the preview worker.</summary>
internal sealed class EsiShipTypeNames
{
    private readonly StaticDataService _data;
    private readonly Dictionary<long, string> _names = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int? _build;

    public EsiShipTypeNames(StaticDataService data) => _data = data;

    public async Task<string?> GetNameAsync(long typeId, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (typeId <= 0) return null;
        await _gate.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            var build = _data.Build;
            if (build != _build)
            {
                _names.Clear();
                _build = build;
            }
            if (build is null) return null;
            if (_names.TryGetValue(typeId, out var cached)) return cached;
            var name = _data.FindEnglishName("types", typeId);
            if (name is null) return null;
            if (_names.Count >= 512) _names.Clear();
            return _names[typeId] = name;
        }
        finally { _gate.Release(); }
    }
}
