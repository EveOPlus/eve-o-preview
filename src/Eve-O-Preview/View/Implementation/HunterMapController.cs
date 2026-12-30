#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using EveOPreview.Configuration.Implementation;
using EveOPreview.Services.Esi;
using EveOPreview.Services.StaticData;
using EveOPreview.UI;
using Serilog;

namespace EveOPreview.View;

/// <summary>One opt-in instrument, independent of discovery, cycles and DWM preview lifetime.</summary>
internal sealed class HunterMapController : IHunterMap, IDisposable
{
    private readonly ApplicationPreferences _preferences;
    private readonly EsiPreviewLookup _locations;
    private readonly StaticDataService _data;
    private readonly EsiClient _client;
    private readonly EsiSessions _sessions;
    private readonly HuntHistory _history;
    private readonly EveRefHistory _archive;
    private readonly ILogger _log;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private Window? _window;
    private ApplicationPreferences.MapPlacement? _expanded;
    private CancellationTokenSource? _session;
    private DateTimeOffset _nextRead, _nextAge;
    private DateTimeOffset? _checkedHour;
    private bool _reading, _disposed, _sendingWaypoints;
    private int _generation;
    private string? _theme, _language;
    private IReadOnlyList<MapPilot> _pilots = [];
    // Never merge a no-store response into a subsequent partial disk snapshot.
    private MapActivity _activityBaseline = MapActivity.Empty;
    public event Action? Changed;
    public HunterSettings Settings => _preferences.HunterMap;
    public int? InstalledBuild => _data.Build;
    public bool IsOpen => _window != null;
    public bool IsCollapsed => _expanded != null;
    public (bool Right, bool Bottom) IconCorner { get; private set; }
    public IReadOnlyList<MapPilot> Pilots => IsOpen ? _pilots : _locations.ReadMapPilots();
    public StarMap? Map { get; private set; }
    public MapActivity Activity { get; private set; } = MapActivity.Empty;
    public bool LoadingDelta => Activity.KillsAsOf != _checkedHour && !Activity.HasDelta();
    public string? MapError { get; private set; }
    internal IntPtr Handle { get; private set; }

    public HunterMapController(ApplicationPreferences preferences, EsiPreviewLookup locations,
        StaticDataService data, EsiClient client, EsiSessions sessions, EveRefHistory archive, ILogger log)
    {
        (_preferences, _locations, _data, _client, _sessions, _log) = (preferences, locations, data, client, sessions, log);
        _history = new(Path.Combine(Path.GetDirectoryName(preferences.FilePath)!, "SystemActivity.json"));
        _archive = archive;
        _timer.Tick += Tick;
        _preferences.Changed += ApplyAppearance;
        _data.DataReplaced += Reload;
    }

    public void Open()
    {
        if (_disposed || _preferences.Theme == "Legacy" || !InstalledBuild.HasValue) return;
        if (_window != null) { SetCollapsed(false); _window.Activate(); return; }
        var window = new Window
        {
            Title = "EVE-O Preview - Hunter map", Width = 820, Height = 510, MinWidth = 320, MinHeight = 230,
            Topmost = Settings.Topmost, WindowDecorations = WindowDecorations.None, ShowActivated = false,
            ShowInTaskbar = false, CanResize = true, CanMinimize = false, CanMaximize = false,
            WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        IconCorner = default;
        if (_preferences.HunterMapPlacement is { } saved &&
            window.Screens.ScreenFromPoint(new PixelPoint(saved.X + 40, saved.Y + 16)) != null)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            IconCorner = (saved.IconRight, saved.IconBottom);
            Place(window, saved);
        }

        _window = window;
        _session = new();
        _locations.SetMapVisible(true);
        _pilots = _locations.ReadMapPilots();
        _nextAge = DateTimeOffset.UtcNow.AddSeconds(30);
        window.Closing += (_, _) =>
        {
            if (_expanded != null) _expanded = RestorePlacement(window, _expanded);
        };
        window.Closed += (_, _) =>
        {
            _timer.Stop();
            var placement = _expanded ?? Placement(window);
            _expanded = null;
            Handle = IntPtr.Zero;
            _window = null;
            ((HunterMapView?)window.Content)?.Dispose();
            _session?.Cancel();
            _session?.Dispose();
            _session = null;
            _locations.SetMapVisible(false);
            _pilots = [];
            Map = null;
            MapError = null;
            try
            {
                _preferences.SetHunterMapPlacement(placement);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { _log.Warning("Could not save hunter map position"); }
            Changed?.Invoke();
        };
        ApplyAppearance();
        window.Show();
        Handle = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        _timer.Start();
        Changed?.Invoke();
        _ = LoadAsync(_session.Token);
        Tick(null, EventArgs.Empty);
    }

    private ApplicationPreferences.MapPlacement Placement(Window window) =>
        new(window.Position.X, window.Position.Y, window.ClientSize.Width, window.ClientSize.Height,
            IconCorner.Right, IconCorner.Bottom);

    private static void Place(Window window, ApplicationPreferences.MapPlacement target)
    {
        var screen = window.Screens.ScreenFromPoint(new(target.X + 16, target.Y + 16)) ?? window.Screens.Primary;
        if (screen == null)
        {
            window.Width = target.Width;
            window.Height = target.Height;
            window.Position = new(target.X, target.Y);
            return;
        }
        var area = screen.WorkingArea;
        window.Width = Math.Min(target.Width, area.Width / screen.Scaling);
        window.Height = Math.Min(target.Height, area.Height / screen.Scaling);
        window.Position = new(
            Math.Clamp(target.X, area.X, Math.Max(area.X, area.Right - (int)Math.Round(window.Width * screen.Scaling))),
            Math.Clamp(target.Y, area.Y, Math.Max(area.Y, area.Bottom - (int)Math.Round(window.Height * screen.Scaling))));
    }

    private static ApplicationPreferences.MapPlacement RestorePlacement(Window window, ApplicationPreferences.MapPlacement previous)
    {
        var icon = window.Position;
        var screen = window.Screens.ScreenFromPoint(new(icon.X + 16, icon.Y + 16)) ?? window.Screens.Primary;
        return screen == null ? previous : ExpandAt(icon, screen.WorkingArea, screen.Scaling, previous);
    }

    internal static PixelPoint IconPosition(ApplicationPreferences.MapPlacement placement, double scale)
    {
        int side = (int)Math.Round(HunterMapView.IconSize * scale);
        return new(placement.X + (placement.IconRight ? (int)Math.Round(placement.Width * scale) - side : 0),
            placement.Y + (placement.IconBottom ? (int)Math.Round(placement.Height * scale) - side : 0));
    }

    // Place the map on the side of the icon that has room. Keep the previous
    // corner if it fits, even when both directions are possible.
    internal static ApplicationPreferences.MapPlacement ExpandAt(PixelPoint icon, PixelRect area,
        double scale, ApplicationPreferences.MapPlacement previous)
    {
        int side = (int)Math.Round(HunterMapView.IconSize * scale);
        (int Position, double Length, bool End) Axis(int start, int min, int max, double length, double minimum, bool end)
        {
            int before = start + side - min, after = max - start;
            if ((end ? before : after) < Math.Round(length * scale)) end = before > after;
            int available = end ? before : after;
            if (Math.Round(length * scale) > available) length = Math.Max(minimum, Math.Floor(available / scale));
            return (end ? start + side - (int)Math.Round(length * scale) : start, length, end);
        }
        var x = Axis(icon.X, area.X, area.Right, previous.Width, 320, previous.IconRight);
        var y = Axis(icon.Y, area.Y, area.Bottom, previous.Height, 230, previous.IconBottom);
        return new(x.Position, y.Position, x.Length, y.Length, x.End, y.End);
    }

    public void SetCollapsed(bool collapsed)
    {
        if (_window is not { } window || collapsed == IsCollapsed) return;
        if (collapsed)
        {
            var current = Placement(window);
            var position = IconPosition(current, window.RenderScaling);
            _expanded = current;
            // Hide the chart before resizing. A compact layout would otherwise dismiss its open panel.
            Changed?.Invoke();
            const double side = HunterMapView.IconSize;
            window.MinWidth = window.MinHeight = side;
            window.CanResize = false;
            Place(window, new(position.X, position.Y, side, side));
        }
        else if (_expanded is { } expanded)
        {
            expanded = RestorePlacement(window, expanded);
            IconCorner = (expanded.IconRight, expanded.IconBottom);
            window.CanResize = true;
            window.MinWidth = 320;
            window.MinHeight = 230;
            Place(window, expanded);
            _expanded = null;
            Changed?.Invoke();
        }
    }

    private void ApplyAppearance()
    {
        if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(ApplyAppearance); return; }
        if (_window == null) return;
        if (_preferences.Theme == "Legacy") { Close(); return; }
        if (_window.Content != null && _theme == _preferences.Theme && _language == _preferences.UiLanguage) return;
        _theme = _preferences.Theme;
        _language = _preferences.UiLanguage;
        ((HunterMapView?)_window.Content)?.Dispose();
        _window.Content = new HunterMapView(this, WorkspaceTheme.Get(_theme), new(_language));
    }

    public void Close() => _window?.Close();

    public CommandResult Save(HunterSettings settings)
    {
        if (_disposed || _preferences.Theme == "Legacy") return CommandResult.Error("Choose Light or Dark to use the map.");
        try { _preferences.SetHunterMap(settings); }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
        { return CommandResult.Error("Could not save hunter map settings."); }
        if (_window != null) _window.Topmost = Settings.Topmost;
        Changed?.Invoke();
        return CommandResult.Ok();
    }

    private void Reload() => Dispatcher.UIThread.Post(() =>
    {
        if (_disposed) return;
        if (_session != null) _ = LoadAsync(_session.Token);
        Changed?.Invoke();
    });

    private async Task LoadAsync(CancellationToken cancellation)
    {
        int generation = ++_generation;
        Map = null;
        MapError = null;
        try
        {
            var map = await _data.ReadStarMapAsync(cancellation);
            if (cancellation.IsCancellationRequested || generation != _generation) return;
            Map = map;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return; }
        catch (Exception e) { _log.Warning(e, "Could not read hunter map"); }
        if (cancellation.IsCancellationRequested || generation != _generation) return;
        if (Map == null) MapError = "Map unavailable. Check FC static data on Overview, then reopen the map.";
        Changed?.Invoke();
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (_session == null) return;
        var now = DateTimeOffset.UtcNow;
        var pilots = _locations.ReadMapPilots();
        // ESI timestamps advance even for stationary pilots. Coalesce age-only
        // changes so staggered polls do not rebuild a focused list every second.
        bool redraw = now >= _nextAge || _pilots.Count != pilots.Count;
        for (int i = 0; !redraw && i < pilots.Count; i++)
            redraw = _pilots[i] != pilots[i] && _pilots[i] with { ObservedAt = pilots[i].ObservedAt } != pilots[i];
        _pilots = pilots;
        if (redraw)
        {
            _nextAge = now.AddSeconds(30);
            Changed?.Invoke();
        }
        if (!_reading && (now >= _nextRead || Activity.KillsAsOf != _checkedHour) && _session != null)
            _ = RefreshActivityAsync(now, _session.Token);
    }

    private async Task RefreshActivityAsync(DateTimeOffset now, CancellationToken cancellation)
    {
        _reading = true;
        try
        {
            if (now >= _nextRead) await ReadActivityAsync(now, cancellation);
            if (cancellation.IsCancellationRequested || Activity.KillsAsOf == _checkedHour) return;

            // Publish totals first. One lookup per kills refresh, including a fresh
            // totals-only cache on restart. Closing mid-request allows a new attempt.
            var current = Activity;
            if (current.HasDelta())
            {
                _checkedHour = current.KillsAsOf;
                return;
            }
            bool persist = ReferenceEquals(current, _activityBaseline);
            var freshUntil = _nextRead;
            var updated = await Task.Run(async () =>
            {
                var result = await _archive.BackfillAsync(current, DateTimeOffset.UtcNow, cancellation).ConfigureAwait(false);
                cancellation.ThrowIfCancellationRequested();
                if (persist && result != current) SaveActivity(new(result, freshUntil));
                return result;
            }, cancellation);
            if (cancellation.IsCancellationRequested) return;
            Activity = updated;
            if (persist) _activityBaseline = updated;
            _checkedHour = current.KillsAsOf;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            if (cancellation.IsCancellationRequested) return;
            _checkedHour = Activity.KillsAsOf;
            _log.Warning(ex, "Could not load previous NPC kills");
        }
        finally { _reading = false; }
        Changed?.Invoke();
    }

    private void SaveActivity(HuntHistory.Sample sample)
    {
        try { _history.Write(sample); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { _log.Warning("Could not save public system totals"); }
    }

    private async Task ReadActivityAsync(DateTimeOffset now, CancellationToken cancellation)
    {
        try
        {
            if (_nextRead == default && await Task.Run(() => _history.Read(now), cancellation) is { } saved)
            {
                if (cancellation.IsCancellationRequested) return;
                Activity = _activityBaseline = saved.Activity;
                _nextRead = saved.FreshUntil;
                Changed?.Invoke();
                if (now < _nextRead) return;
            }
            var previous = _activityBaseline;
            var (sample, canPersist) = await Task.Run(async () =>
            {
                var feed = await _client.GetSystemActivityAsync(cancellation).ConfigureAwait(false);
                var next = new HuntHistory.Sample(HuntHistory.Merge(previous, feed), feed.FreshUntil);
                if (feed.CanPersist) SaveActivity(next);
                return (next, feed.CanPersist);
            }, cancellation);
            if (cancellation.IsCancellationRequested) return;
            Activity = sample.Activity;
            if (canPersist) _activityBaseline = sample.Activity;
            var received = DateTimeOffset.UtcNow;
            _nextRead = sample.FreshUntil > received ? sample.FreshUntil : received.AddMinutes(1);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            if (cancellation.IsCancellationRequested) return;
            var failure = ex as EsiException;
            _nextRead = now + (failure?.RetryAfter is { TotalMinutes: > 1 } wait ? wait : TimeSpan.FromMinutes(1));
            Activity = Activity with { Error = failure?.Message ?? "Activity unavailable. Retrying automatically." };
        }
        Changed?.Invoke();
    }

    public async Task<CommandResult> SendWaypointsAsync(int system, IReadOnlyList<MapPilot> pilots, WaypointAction action)
    {
        var map = Map;
        if (_session == null || map?.Build != InstalledBuild || map?.Systems.FirstOrDefault(x => x.Id == system)
            is not { Schematic: true } destination || !map.Gates.Any(g => g.From == system || g.To == system))
            return CommandResult.Error("Choose a system with stargates.");
        bool group = action == WaypointAction.SetDestinationForAll;
        if (!Enum.IsDefined(action) || pilots.Count == 0 || !group && pilots.Count != 1)
            return CommandResult.Error("Choose a pilot with waypoint access.");
        if (_sendingWaypoints) return CommandResult.Error("A waypoint request is already in progress.");

        // Only dispatch to the confirmed snapshot. New logins never join a pending group.
        var recipients = pilots.DistinctBy(p => p.CharacterId).ToArray();
        var cancellation = _session.Token;
        using var slots = new SemaphoreSlim(4);
        _sendingWaypoints = true;
        try
        {
            var results = await Task.WhenAll(recipients.Select(SendAsync));
            if (cancellation.IsCancellationRequested) return CommandResult.Cancelled();
            if (!group) return results[0];
            var failed = recipients.Where((_, i) => !results[i].Success).Select(p => p.Name).ToArray();
            if (failed.Length == 0)
                return CommandResult.OkFormat($"{destination.Name} · {recipients.Length}/{recipients.Length} sent");
            return CommandResult.ErrorFormat($"{destination.Name} · {recipients.Length - failed.Length}/{recipients.Length} sent. Check {string.Join(", ", failed)} in EVE.");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return CommandResult.Cancelled(); }
        finally { _sendingWaypoints = false; }

        async Task<CommandResult> SendAsync(MapPilot pilot)
        {
            await slots.WaitAsync(cancellation);
            try
            {
                var role = Settings.RoleOf(pilot.Name);
                if (role == MapPilotRole.Unassigned || (!group && role != MapPilotRole.Hunter))
                    return CommandResult.Error("Check the pilot’s map role.");
                if (Map != map || map.Build != InstalledBuild || !pilot.IsRunning || !pilot.CanWaypoint ||
                    pilot.CharacterId is not long id ||
                    !_locations.ReadMapPilots().Any(p => p.IsRunning && p.CanWaypoint && p.CharacterId == id && p.Name == pilot.Name) ||
                    _sessions.FindAuthorizedCharacter(pilot.Name, id, EsiScopes.WriteWaypoint) != id ||
                    _sessions.AuthorizationFor(id) is not Guid authorization)
                    return CommandResult.Error("Check the running pilot and waypoint permission in EVE ESI.");
                await _client.PostWaypointAsync(id, system, authorization, action != WaypointAction.Append, cancellation);
                return action == WaypointAction.Append
                    ? CommandResult.OkFormat($"Waypoint sent to {pilot.Name} for {destination.Name}.")
                    : CommandResult.OkFormat($"Destination sent to {pilot.Name} for {destination.Name}.");
            }
            catch (EsiException ex) { return CommandResult.Error(ex.Message); }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
            catch (Exception) { return CommandResult.Error("Waypoint status unknown. Check your route in EVE."); }
            finally { slots.Release(); }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _preferences.Changed -= ApplyAppearance;
        _data.DataReplaced -= Reload;
        Close();
    }
}
