using EveOPreview.Configuration.Implementation;
using EveOPreview.Preview;
using EveOPreview.UI;
using EveOPreview.View;
using EveOPreview.View.Rendering;

namespace EveOPreview.RenderingSmoke;

internal static partial class Program
{
    // Drive the real renderer from deterministic presentation fixtures only. No
    // combat service, history, timers, input or source-window operations.
    private sealed class SoakAugments
    {
        private const uint Title = 0xFFFFD6C0, Tint = 0x0CFF8060;
        private readonly List<ThumbnailView> _views;
        private readonly OverlayScene[] _original;
        private readonly IReadOnlyList<OverlayStat>[] _frames;
        private readonly int[] _shown;
        private readonly bool[] _covered, _heavy;
        private string _phase = "";
        private double _started;
        private int _active, _peak;
        private long _changes, _damage, _repairs, _clears, _expires, _checks, _normalUpdates, _burstUpdates;

        public SoakAugments(List<ThumbnailView> views, ApplicationPreferences? preferences)
        {
            if (views.Count == 0) throw new ArgumentException("No previews for Augments.");
            _views = views;
            _original = views.Select(v => v.OverlayHost.Scene).ToArray();
            if (_original.Any(s => s.Stats.Count != 0 || s.DamageTint != null || s.TitleColor != null))
                throw new InvalidOperationException("Synthetic Augments requires an empty initial overlay.");
            _shown = Enumerable.Repeat(-1, views.Count).ToArray();
            _covered = new bool[views.Count];
            _heavy = new bool[views.Count];
            // Bound the fixture set independently of run time. Preserve each
            // preview's existing stat typography/placement and use all icon lanes.
            int seconds = preferences?.CombatLogs.WindowSeconds ?? 10;
            _frames = Enumerable.Range(0, 16).Select(i => Frame(i, seconds)).ToArray();
        }

        private static IReadOnlyList<OverlayStat> Frame(int index, int seconds)
        {
            var events = new List<CombatOverlayEvent>(8);
            foreach (var direction in new[] { DamageDirection.Incoming, DamageDirection.Outgoing })
            {
                bool incoming = direction == DamageDirection.Incoming;
                var hit = new ParsedLogEntry(DateTimeOffset.UnixEpoch, "Synthetic", "Combat", "", direction,
                    2100 + 117 * index + (incoming ? 0 : 450), Kind: incoming ? CombatantKind.Npc : CombatantKind.Player,
                    Platform: incoming ? WeaponPlatform.Autocannon : WeaponPlatform.HeavyMissile, DamageType: CombatDamageType.Mixed)
                {
                    DamageTypes = incoming ? DamageTypes.All : index % 2 == 0
                        ? DamageTypes.EM | DamageTypes.Thermal : DamageTypes.Kinetic | DamageTypes.Explosive
                };
                events.Add(new(hit, Simulated: true));
                foreach (var effect in new[] { CombatEffect.ShieldRepair, CombatEffect.ArmorRepair, CombatEffect.HullRepair })
                    events.Add(new(new ParsedLogEntry(DateTimeOffset.UnixEpoch, "Synthetic", "Combat", "", direction,
                        300 + 27 * index + 80 * (int)effect + (incoming ? 0 : 60), Effect: effect), Simulated: true));
            }
            var rows = CombatOverlayFormatter.SimulationEvents(events, new LogOverlayOptions { Repairs = true }, seconds);
            if (rows.Count != 4 || rows.Any(row => !row.Visible) || rows[0].Label != "In DPS" || rows[1].Label != "Out DPS" ||
                rows[0].Suffix?.Icons().Count() != 5 || rows[1].Suffix?.Icons().Count() != 3 ||
                rows[2].Label != "IN" || rows[3].Label != "OUT" || rows.Skip(2).Any(row =>
                    row.Suffix?.Segments().Select(p => p.Icon).SequenceEqual([OverlaySymbol.Shield, OverlaySymbol.Armor, OverlaySymbol.Hull]) != true))
                throw new InvalidOperationException("Synthetic damage or repair rows are incomplete.");
            return rows;
        }

        public void Tick(string phase, double elapsedSeconds)
        {
            bool transition = phase != _phase;
            if (transition) { _phase = phase; _started = elapsedSeconds; }
            double age = Math.Max(0, elapsedSeconds - _started);
            int subset = Math.Max(1, _views.Count / 4);
            int rotation = (int)(age / (phase == "intermittent" ? 12 : 4));
            int active = 0;
            for (int i = 0; i < _views.Count; i++)
            {
                bool enabled = phase switch
                {
                    "baseline" or "recovery" or "final-idle" => false,
                    "normal" => (i + rotation * subset) % _views.Count < subset,
                    "heavy" => true,
                    "intermittent" => age % 12 < 3 && (i + rotation * subset) % _views.Count < subset,
                    _ => throw new ArgumentException("Unknown Augments phase.")
                };
                int frame = enabled ? ((int)(age * (phase == "heavy" ? 2 : 1)) + i * 3) % _frames.Length : -1;
                var view = _views[i];
                var original = _original[i];
                var rows = enabled ? _frames[frame] : original.Stats;
                var overlay = view.OverlayHost;
                long before = Submissions(overlay);
                bool changed = frame != _shown[i];
                if (changed)
                {
                    view.SetOverlayStats(rows, original.StatsStyle);
                    _shown[i] = frame;
                    if (enabled)
                    {
                        _damage += 2;
                        _repairs += 6;
                        if (phase == "normal") _normalUpdates++;
                        if (phase == "intermittent") _burstUpdates++;
                    }
                    else _clears++;
                }
                // One gentle two-second decay per activation, independent of
                // stat changes. No repeated compositor pulse or movement.
                double sinceStart = phase == "normal" ? age % 4 : phase == "intermittent" ? age % 12 : age;
                bool tint = enabled && sinceStart < 2;
                double strength = tint ? 1 - sinceStart / 2 : original.DamageFlashIntensity;
                uint? title = tint ? Title : original.TitleColor;
                uint? wash = tint ? Tint : original.DamageTint;
                var scene = overlay.Scene;
                if (scene.TitleColor != title || scene.DamageTint != wash || scene.DamageFlashIntensity != strength)
                {
                    if (!tint && scene.DamageTint != null) _expires++;
                    view.SetDamageFlash(title, wash, strength);
                    changed = true;
                }
                if (changed || transition)
                {
                    scene = overlay.Scene;
                    if (!scene.Stats.SequenceEqual(rows) || scene.StatsStyle != original.StatsStyle ||
                        scene.TitleColor != title || scene.DamageTint != wash || scene.DamageFlashIntensity != strength ||
                        (changed && Submissions(overlay) <= before))
                        throw new InvalidOperationException($"Augments scene or renderer submission mismatch on preview {i + 1}.");
                    _checks++;
                    if (changed) _changes++;
                }
                if (!enabled) continue;
                active++;
                _covered[i] = true;
                if (phase == "heavy") _heavy[i] = true;
            }
            _active = active;
            _peak = Math.Max(_peak, active);
        }

        private static long Submissions(ThumbnailOverlay overlay) => overlay.Renderer switch
        {
            NativeCompositionOverlayRenderer native => native.CommitCount,
            CompatibilityOverlayRenderer software => software.PresentCount,
            _ => throw new InvalidOperationException("Augments preview renderer is unavailable.")
        };

        private bool Clean => _active == 0 && _views.All(v => v.OverlayHost.Scene is { Stats.Count: 0, TitleColor: null, DamageTint: null });

        public object Snapshot() => new
        {
            Changes = _changes, Damage = _damage, Repairs = _repairs, Clears = _clears, Active = _active,
            Covered = _covered.Count(x => x), PeakActive = _peak, Clean, HeavyCovered = _heavy.Count(x => x),
            NormalUpdates = _normalUpdates, BurstUpdates = _burstUpdates, Expirations = _expires, SceneChecks = _checks
        };

        public void VerifyComplete()
        {
            if (_phase != "final-idle" || !Clean || _peak != _views.Count || !_covered.All(x => x) || !_heavy.All(x => x) ||
                _damage < 2 * _views.Count || _repairs < 6 * _views.Count || _clears < _views.Count ||
                _normalUpdates == 0 || _burstUpdates == 0 || _expires == 0)
                throw new InvalidOperationException("Incomplete Augments coverage, event expiry or final cleanup.");
        }
    }
}
