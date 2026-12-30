#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using EveOPreview.UI;

namespace EveOPreview.Services.StaticData;

public sealed partial class StaticDataDatabase
{
    internal StarMap ReadStarMap(CancellationToken cancellation)
    {
        var regions = new Dictionary<int, string>();
        foreach (var record in ReadDataset(_db, "mapRegions")) using (record)
        {
            cancellation.ThrowIfCancellationRequested();
            var row = record.RootElement;
            regions[row.GetProperty("_key").GetInt32()] = EnglishName(row);
        }

        var systems = new List<MapSystem>();
        var ids = new HashSet<int>();
        var detached = new List<MapSystem>();
        foreach (var record in ReadDataset(_db, "mapSolarSystems")) using (record)
        {
            cancellation.ThrowIfCancellationRequested();
            var row = record.RootElement;
            int id = row.GetProperty("_key").GetInt32();
            string name = EnglishName(row);
            string region = regions[row.GetProperty("regionID").GetInt32()];
            double security = row.GetProperty("securityStatus").GetDouble();
            if (id <= 0 || !ids.Add(id) || string.IsNullOrWhiteSpace(name) || security is < -1 or > 1)
                throw new InvalidDataException("Invalid solar system.");

            // Even the smallest positive security status is low-sec, displayed as at least 0.1.
            security = security switch
            {
                > 0 and < 0.05 => 0.1,
                > -0.05 and <= 0 => 0,
                _ => Math.Round(security, 1, MidpointRounding.AwayFromZero)
            };
            if (row.TryGetProperty("position2D", out var position))
            {
                // In the game's schematic, +Y points north. Scale to keep a typical gate about 6 units.
                double x = position.GetProperty("x").GetDouble() / 1e15;
                double y = -position.GetProperty("y").GetDouble() / 1e15;
                if (!double.IsFinite(x) || !double.IsFinite(y)) throw new InvalidDataException("Invalid map position.");
                systems.Add(new(id, name, region, security, x, y));
            }
            else detached.Add(new(id, name, region, security, 0, 0, Schematic: false));
        }

        var gates = new HashSet<MapGate>();
        foreach (var record in ReadDataset(_db, "mapStargates")) using (record)
        {
            cancellation.ThrowIfCancellationRequested();
            var row = record.RootElement;
            int from = row.GetProperty("solarSystemID").GetInt32();
            int to = row.GetProperty("destination").GetProperty("solarSystemID").GetInt32();
            if (from == to || !ids.Contains(from) || !ids.Contains(to))
                throw new InvalidDataException("Invalid stargate endpoint.");
            gates.Add(new(Math.Min(from, to), Math.Max(from, to)));
        }
        if (systems.Count == 0 || gates.Count == 0) throw new InvalidDataException("Incomplete static map.");

        // J-space, Abyssal and other systems without FC schematic coordinates have no
        // meaningful distance to New Eden. Keep them searchable in a detached region index.
        const int columns = 28, spacing = 6;
        double left = systems.Max(s => s.X) + 12 * spacing;
        double top = systems.Min(s => s.Y);
        foreach (var region in detached.OrderBy(s => s.Id).GroupBy(s => s.Region))
        {
            int i = 0;
            foreach (var system in region)
            {
                systems.Add(system with { X = left + i % columns * spacing, Y = top + i / columns * spacing });
                i++;
            }
            top += ((i + columns - 1) / columns + 1) * spacing;
        }
        return new(Build, systems.AsReadOnly(), Array.AsReadOnly(gates.OrderBy(g => g.From).ThenBy(g => g.To).ToArray()));
    }
}
