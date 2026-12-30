using System.Diagnostics;
using System.Text.Json;
using EveOPreview.Configuration;
using EveOPreview.Configuration.Implementation;
using EveOPreview.Configuration.Interface;
using EveOPreview.Configuration.Model;
using EveOPreview.Input;
using EveOPreview.Services;
using EveOPreview.Services.Implementation;
using EveOPreview.Services.Interface;
using EveOPreview.View;
using EveOPreview.View.Rendering;
using MediatR;
using Serilog;

namespace EveOPreview.RenderingSmoke;

internal static partial class Program
{
    private sealed record SoakStage(string Phase, double StartSeconds);

    private static List<SoakStage> SoakPlan(bool augments, double seconds)
    {
        var plan = new List<SoakStage> { new("baseline", 0) };
        if (!augments) return plan;
        // Short rehearsals retain every transition. Long runs reserve the
        // final two hours for uninterrupted recovery and divide the remaining
        // time into complete activity/recovery pairs of roughly 30 minutes.
        double hour = Math.Min(3600, seconds / 8);
        plan.Add(new("normal", hour / 2));
        plan.Add(new("heavy", 2 * hour));
        double remaining = seconds - 5 * hour;
        int blocks = Math.Max(1, (int)Math.Round(remaining / 1800));
        double block = remaining / blocks;
        for (int i = 0; i < blocks; i++)
        {
            plan.Add(new("intermittent", 3 * hour + i * block));
            plan.Add(new("recovery", 3 * hour + (i + 2d / 3) * block));
        }
        plan.Add(new("final-idle", seconds - 2 * hour));
        return plan;
    }

    // No input injection, log monitoring, session hooks, settings writes or
    // foreground repair. Source cycling requires an explicit separate opt-in.
    private static int RunSoak(Options options)
    {
        Directory.CreateDirectory(options.Output);
        string stop = Path.Combine(options.Output, "stop");
        string summary = Path.Combine(options.Output, "soak-summary.json");
        using var log = new StreamWriter(new FileStream(Path.Combine(options.Output, "soak.jsonl"),
            FileMode.CreateNew, FileAccess.Write, FileShare.Read)) { AutoFlush = true };
        using var rounds = options.SoakCycle ? new StreamWriter(new FileStream(Path.Combine(options.Output, "rounds.jsonl"),
            FileMode.CreateNew, FileAccess.Write, FileShare.Read)) { AutoFlush = true } : null;
        using var process = Process.GetCurrentProcess();
        using var logger = new LoggerConfiguration().MinimumLevel.Warning().CreateLogger();
        IThumbnailConfiguration config = new ThumbnailConfiguration { EnableThumbnailSnap = false, ShowThumbnailFrames = false, ShowThumbnailOverlays = true };
        var sources = new List<Client>();
        using var windowManager = options.FocusRates == null
            ? new WindowManager(NoOp.Create<IHookService>(), logger)
            : new WindowManager(NoOp.Create<IHookService>(), logger, new FrozenClients(sources), config);
        var windows = new CountingWindowManager(windowManager);
        SoakAugments? augments = null;
        SoakCycling? cycling = null;
        List<SoakStage> plan = [];
        int stage = 0;
        DateTimeOffset? started = null, finish = options.SoakUntil;
        double duration = options.Seconds;
        double maximumAugmentsMs = 0;
        object? lastAugments = null, lastCycling = null;
        var views = new List<ThumbnailView>();
        var mocks = new List<MockClient>();
        ApplicationPreferences? preferences = null;
        OverlayRendererKind renderer = OverlayRendererKind.NativeComposition;
        var size = new Size(options.Width, options.Height);
        var order = new List<ThumbnailView>();
        var expected = new List<(Point Location, Size Size)>();
        string activeTitle = "EVE";
        nint active = 0;
        int matchedPositions = 0, geometryMatches = 0, topmostMatches = 0, cycleMatches = 0;
        object? layout = null;
        double interval = .5;
        var clock = new Stopwatch();
        int batches = 0, slowDwm = 0, focusCaptures = 0, samples = 0;
        double maximumBatchMs = 0;
        string? failure = null;

        void SelectForeground(nint foreground, bool initial)
        {
            if (preferences == null) return;
            var selected = views.FirstOrDefault(view => view.Id == foreground);
            if (!initial && (selected == null || active == foreground)) return;
            if (selected != null)
            {
                active = foreground;
                activeTitle = selected.Title;
                order.Remove(selected);
                order.Add(selected);
            }
            foreach (var view in views)
            {
                view.SetHighlight(config.EnableActiveClientHighlight && view.Id == active, config.ActiveClientHighlightThickness);
                if (!initial && config.EnablePerClientThumbnailLayouts)
                    view.ThumbnailLocation = config.GetThumbnailLocation(view.Title, activeTitle, view.ThumbnailLocation);
                if (initial) view.Show();
                else view.RefreshAppearance();
            }
            if (config.ShowThumbnailsAlwaysOnTop && !views.Any(v => v.IsContextMenuOpen))
                foreach (var view in order)
                    if (!view.RestoreAndBringToFront()) throw new InvalidOperationException("Failed to restore a configured preview pair.");
        }

        void Sample()
        {
            VerifyWindows(views);
            if (preferences != null)
            {
                geometryMatches = topmostMatches = 0;
                for (int i = 0; i < views.Count; i++)
                {
                    var view = views[i];
                    var popup = Overlay(view).Handle;
                    var location = config.EnablePerClientThumbnailLayouts
                        ? config.GetThumbnailLocation(view.Title, activeTitle, expected[i].Location) : expected[i].Location;
                    if (view.Location == location && view.ClientSize == expected[i].Size &&
                        MixedDpiNative.GetWindowRect(popup, out var bounds) && bounds.Size == view.ClientSize &&
                        bounds.Location == view.PointToScreen(Point.Empty)) geometryMatches++;
                    if (IsTopmost(view.Handle) == config.ShowThumbnailsAlwaysOnTop &&
                        IsTopmost(popup) == config.ShowThumbnailsAlwaysOnTop) topmostMatches++;
                }
                if (geometryMatches != views.Count || topmostMatches != views.Count)
                    throw new InvalidOperationException("Image or popup geometry or topmost state differs from the supplied layout.");
                static bool IsTopmost(nint window) => (Native.GetWindowLongPtr(window, -20).ToInt64() & 8) != 0;
            }
            lastAugments = augments?.Snapshot();
            lastCycling = cycling?.Snapshot();
            log.WriteLine(JsonSerializer.Serialize(new
            {
                Utc = DateTime.UtcNow, ElapsedSeconds = clock.Elapsed.TotalSeconds, Sample = ++samples, options.Live,
                StartedUtc = started, FinishUtc = finish, RequestedSeconds = duration, Stage = stage + 1,
                Stages = plan.Count, Phase = plan[stage].Phase, MaximumAugmentsMs = maximumAugmentsMs,
                Augments = lastAugments, Cycling = lastCycling, InRound = cycling?.InRound ?? false,
                Pid = Environment.ProcessId, Metrics = Metrics.Read(process), Batches = batches, MaximumBatchMs = maximumBatchMs,
                windows.Registrations, windows.Updates, windows.FailedUpdates, windows.Unregistrations, SlowDwmUpdates = slowDwm,
                Foreground = Native.GetForegroundWindow().ToInt64(), FocusCaptures = focusCaptures,
                VisiblePairs = views.Count, MinimizedSources = sources.Count(c => Native.IsIconic((nint)c.Handle)),
                CopiedSettings = preferences != null, MatchedPositions = matchedPositions, GeometryMatches = geometryMatches,
                TopmostMatches = topmostMatches, Renderer = renderer.ToString(), Layout = layout,
                Graphics = ReadGraphics(views, new())
            }));
        }

        try
        {
            if (File.Exists(stop)) throw new OperationCanceledException("Stop file present.");
            if (options.SoakProfile != null)
            {
                // Explicit files only. No storage probing, application graph, hotkeys, hooks or saves.
                preferences = new ApplicationPreferences(options.SoakPreferences!, logger);
                var storage = new ConfigurationStorage(NoOp.Create<IAppConfig>(), config, NoOp.Create<IMediator>(),
                    NoOp.Create<IProfileManager>(), logger, NoOp.Create<IGlobalEvents>(), preferences)
                {
                    CurrentProfile = new ProfileLocation { FullPath = options.SoakProfile, FriendlyName = "Copied soak profile" }
                };
                if (!storage.Load()) throw new InvalidOperationException("Could not load the copied profile.");
                if (config.EnableCompatibilityMode || config.HideActiveClientThumbnail || config.HideThumbnailsOnLostFocus)
                    throw new InvalidOperationException("This profile selects static capture or conditional hiding, incompatible with a continuously visible DWM soak.");
                renderer = preferences.PreviewOverlayRenderer == "Legacy" ? OverlayRendererKind.Legacy : OverlayRendererKind.NativeComposition;
                interval = config.ThumbnailRefreshPeriod / 1000d;
                size = config.ThumbnailSize;
            }
            if (options.Live)
            {
                sources.AddRange(Native.FindClients());
                if (options.Count != 12 || sources.Count != 12 ||
                    sources.Any(c => c.Minimized || !c.Title.StartsWith("EVE - ", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(c.Title[6..])) ||
                    sources.Select(c => c.Handle).Distinct().Count() != 12 ||
                    sources.Select(c => c.ProcessId).Distinct().Count() != 12 ||
                    sources.Select(c => c.Title).Distinct(StringComparer.OrdinalIgnoreCase).Count() != 12)
                    throw new InvalidOperationException("Live soak requires exactly 12 distinct unminimized EVE windows, processes and character titles.");
                if (Native.GetForegroundWindow() == 0) throw new InvalidOperationException("Interactive desktop required.");
            }
            else
            {
                for (int i = 0; i < options.Count; i++)
                {
                    var mock = new MockClient(i);
                    mocks.Add(mock);
                    mock.Show();
                    sources.Add(new(mock.Handle.ToInt64(), Environment.ProcessId, mock.Text, false));
                }
            }
            if (sources.Any(c => config.IsThumbnailDisabled(c.Title)))
                throw new InvalidOperationException("The copied profile disables one or more required previews.");
            var grouped = config.CycleGroups.SelectMany(group => group.ClientsOrder.Values).ToHashSet(StringComparer.Ordinal);
            cycleMatches = sources.Count(c => grouped.Contains(c.Title));
            nint startingForeground = Native.GetForegroundWindow();
            activeTitle = sources.FirstOrDefault(c => c.Handle == startingForeground.ToInt64())?.Title ?? "EVE";
            var work = Screen.PrimaryScreen!.WorkingArea;
            int columns = Math.Max(1, work.Width / (size.Width + 8));
            foreach (var source in sources)
            {
                int index = views.Count;
                var view = new LiveThumbnailView(windows, config, NoOp.Create<IThumbnailManager>(), NoOp.Create<IMediator>(),
                    NoOp.Create<IGlobalPointerInput>(), logger);
                views.Add(view);
                view.SetOverlayRenderer(renderer);
                view.Id = (nint)source.Handle;
                view.Title = source.Title;
                view.TitleFontSettings = config.TitleFontSettings;
                view.IsOverlayEnabled = config.ShowThumbnailOverlays;
                view.SetOpacity(preferences == null ? 1 : config.ThumbnailOpacity);
                view.SetFrames(config.ShowThumbnailFrames && config.GetThumbnailRegion(view.Title) == null);
                var location = new Point(work.Left + 8 + index % columns * (size.Width + 8), work.Top + 8 + index / columns * (size.Height + 8));
                var clientSize = size;
                if (preferences != null)
                {
                    view.SetSizeLimitations(config.ThumbnailMinimumSize, config.ThumbnailMaximumSize);
                    clientSize = config.GetThumbnailSize(view.Title);
                    var missing = new Point(int.MinValue, int.MinValue);
                    var saved = config.GetThumbnailLocation(view.Title, activeTitle, missing);
                    if (saved != missing) { location = saved; matchedPositions++; }
                    else if (options.Live) throw new InvalidOperationException("A required client has no saved position in the supplied layout.");
                    view.SetTopMost(config.ShowThumbnailsAlwaysOnTop);
                    var logs = preferences.CombatLogs;
                    var appearance = logs.Overlays.GetValueOrDefault(view.Title) ?? logs.DefaultOverlay;
                    if (preferences.Theme != "Legacy") view.SetTitlePosition(appearance.TitlePosition);
                    view.SetOverlayStats([], appearance.GetStatsStyle());
                }
                view.ThumbnailSize = clientSize;
                view.ThumbnailLocation = location;
                expected.Add((location, clientSize));
                order.Insert(0, view);
                if (preferences == null) view.Show();
            }
            SelectForeground(startingForeground, initial: true);
            if (preferences != null)
            {
                layout = new
                {
                    Regions = config.ThumbnailRegions.Count,
                    Docked = views.Count(v => config.GetThumbnailRegion(v.Title) != null),
                    Sizes = expected.GroupBy(item => item.Size).Select(g => new { g.Key.Width, g.Key.Height, Count = g.Count() }).ToArray(),
                    Groups = config.CycleGroups.Select(group => new
                    {
                        Configured = group.ClientsOrder.Count,
                        Matched = sources.Count(source => group.ClientsOrder.ContainsValue(source.Title))
                    }).ToArray()
                };
                Pump(TimeSpan.FromMilliseconds(150));
            }
            var handles = views.Select(v => (v.Handle, Popup: Overlay(v).Handle)).ToArray();
            if (options.SoakAugments) augments = new SoakAugments(views, preferences);
            if (options.SoakCycle)
                cycling = new SoakCycling(views, config, windowManager, options.Live, options.SoakMinimize, windows, logger,
                    delayMockMinimize: !options.Live && options.SoakAugments && options.SoakMinimize);
            started = DateTimeOffset.UtcNow;
            finish ??= started.Value.AddSeconds(options.Seconds);
            duration = (finish.Value - started.Value).TotalSeconds;
            if (duration < (options.SoakAugments ? 40 : 1) || duration > 86400)
                throw new ArgumentException("The requested soak deadline is past or outside the supported duration.");
            plan = SoakPlan(options.SoakAugments, duration);
            File.WriteAllText(Path.Combine(options.Output, "plan.json"), JsonSerializer.Serialize(new
                { StartedUtc = started, FinishUtc = finish, RequestedSeconds = duration, Stages = plan }, JsonOptions));
            var last = DateTime.UtcNow;
            clock.Start();
            double nextMaintenance = interval, nextSample = 0, nextAugments = 0;
            void Selected(nint hwnd) => SelectForeground(hwnd, initial: false);
            if (options.FocusRates != null)
            {
                Sample();
                cycling!.RunFocusSweep(options, views, logger);
                Sample();
            }
            else while (true)
            {
                PumpEvents();
                var now = DateTime.UtcNow;
                if ((now - last).TotalSeconds > 60) throw new InvalidOperationException("Interrupted for more than 60 seconds.");
                last = now;
                nint foreground = Native.GetForegroundWindow();
                if (handles.Any(pair => pair.Handle == foreground || pair.Popup == foreground))
                {
                    focusCaptures++;
                    throw new InvalidOperationException("A preview captured focus.");
                }
                double elapsed = clock.Elapsed.TotalSeconds;
                if (Math.Abs((now - started.Value.UtcDateTime).TotalSeconds - elapsed) > 60)
                    throw new InvalidOperationException("Wall clock and monotonic runtime diverged.");
                bool ending = options.SoakUntil.HasValue ? now >= finish.Value.UtcDateTime : elapsed >= duration;
                bool changed = stage + 1 < plan.Count && elapsed >= plan[stage + 1].StartSeconds;
                if (changed) stage++;
                if (augments != null && (elapsed >= nextAugments || changed || ending))
                {
                    long tick = Stopwatch.GetTimestamp();
                    augments.Tick(plan[stage].Phase, elapsed);
                    maximumAugmentsMs = Math.Max(maximumAugmentsMs, Stopwatch.GetElapsedTime(tick).TotalMilliseconds);
                    nextAugments = elapsed + .1;
                }
                if (cycling != null && !ending)
                {
                    bool wasCycling = cycling.InRound;
                    cycling.Tick(plan[stage].Phase, elapsed, Selected);
                    if (wasCycling && !cycling.InRound)
                        rounds!.WriteLine(JsonSerializer.Serialize(new
                        {
                            Utc = DateTime.UtcNow, ElapsedSeconds = elapsed, Phase = plan[stage].Phase,
                            Cycling = cycling.Snapshot(), MinimizedSources = sources.Count(c => Native.IsIconic((nint)c.Handle))
                        }));
                }
                if (elapsed >= nextMaintenance || ending || samples == 0 || changed)
                {
                    if (File.Exists(stop)) throw new OperationCanceledException("Stop file detected.");
                    if (options.Live)
                    {
                        var observed = Native.FindClients();
                        if (observed.Count != sources.Count || observed.Where((c, i) =>
                            c with { Minimized = false } != sources[i] ||
                            c.Minimized && cycling?.AllowsMinimized((nint)c.Handle) != true).Any())
                            throw new InvalidOperationException("Live source identity or unexpected minimized state changed.");
                    }
                    if (elapsed >= nextMaintenance)
                    {
                        long start = Stopwatch.GetTimestamp();
                        windows.MaintenanceBatch = ++batches;
                        SelectForeground(Native.GetForegroundWindow(), initial: false);
                        foreach (var view in views) view.Refresh(preferences == null || batches % 2 == 0);
                        maximumBatchMs = Math.Max(maximumBatchMs, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                        slowDwm += windows.SlowUpdates.Count;
                        windows.SlowUpdates.Clear();
                        nextMaintenance = elapsed + interval;
                    }
                    if (windows.Registrations != views.Count || windows.Unregistrations != 0 || windows.FailedUpdates != 0 ||
                        views.Where((v, i) => v.OverlayRenderer != renderer ||
                            v.Handle != handles[i].Handle || Overlay(v).Handle != handles[i].Popup ||
                            !Native.IsWindowVisible(v.Handle) || !Native.IsWindowVisible(Overlay(v).Handle) ||
                            Native.IsIconic(v.Handle) || Native.IsIconic(Overlay(v).Handle) || Native.GetWindow(Overlay(v).Handle, 4) != v.Handle).Any())
                        throw new InvalidOperationException("Preview visibility, graphics or DWM relationship changed.");
                    if (elapsed >= nextSample || ending || changed)
                    {
                        Sample();
                        nextSample = elapsed + 30;
                    }
                    if ((DateTime.UtcNow - now).TotalSeconds > 60) throw new InvalidOperationException("Maintenance interrupted for more than 60 seconds.");
                    if (ending)
                    {
                        if (stage != plan.Count - 1) throw new InvalidOperationException("Incomplete phase schedule.");
                        augments?.VerifyComplete();
                        cycling?.VerifyComplete();
                        break;
                    }
                }
                Native.WaitForMessages(cycling?.InRound == true ? 3u : 20u);
            }
        }
        catch (Exception error) { failure = error.Message; }
        finally
        {
            clock.Stop();
            if (cycling != null)
            {
                try { cycling.RestoreAll(); lastCycling = cycling.Snapshot(); }
                catch (Exception error) { failure = (failure ?? "") + " Client restoration failed: " + error.Message; }
                try { cycling.Dispose(); }
                catch (Exception error) { failure ??= "Cycle teardown failed: " + error.Message; }
            }
            foreach (var owned in views.Cast<IDisposable>().Concat(mocks))
            {
                try { owned.Dispose(); }
                catch (Exception error) { failure ??= "Teardown failed: " + error.Message; }
            }
        }
        if (windows.Registrations != windows.Unregistrations) failure ??= "Unbalanced DWM teardown.";
        var result = new
        {
            Completed = failure == null, Failure = failure, options.Live, options.Count, size.Width, size.Height,
            Renderer = renderer == OverlayRendererKind.Legacy ? "legacy" : "native", CopiedSettings = preferences != null,
            MatchedPositions = matchedPositions, GeometryMatches = geometryMatches, TopmostMatches = topmostMatches,
            CycleGroups = config.CycleGroups.Count, CycleClientsMatched = cycleMatches, Layout = layout,
            Settings = preferences == null ? null : new
            {
                config.ThumbnailRefreshPeriod, config.ShowThumbnailFrames, config.ShowThumbnailOverlays, config.ShowThumbnailsAlwaysOnTop,
                config.ThumbnailOpacity, config.EnablePerClientThumbnailLayouts, config.EnableActiveClientHighlight, config.ActiveClientHighlightThickness,
                config.ThumbnailZoomEnabled, config.ThumbnailZoomFactor, ZoomAnchor = config.ThumbnailZoomAnchor.ToString()
            },
            StartedUtc = started, FinishUtc = finish, RequestedSeconds = duration, ElapsedSeconds = clock.Elapsed.TotalSeconds, Samples = samples,
            Stage = stage + 1, Stages = plan.Count, Phase = plan.ElementAtOrDefault(stage)?.Phase,
            Augments = lastAugments, Cycling = lastCycling, MaximumAugmentsMs = maximumAugmentsMs,
            Batches = batches, MaximumBatchMs = maximumBatchMs, FocusCaptures = focusCaptures, SlowDwmUpdates = slowDwm,
            windows.Registrations, windows.Updates, windows.FailedUpdates, windows.Unregistrations
        };
        File.WriteAllText(summary, JsonSerializer.Serialize(result, JsonOptions));
        Console.WriteLine(JsonSerializer.Serialize(result));
        return failure == null ? 0 : 1;
    }
}
