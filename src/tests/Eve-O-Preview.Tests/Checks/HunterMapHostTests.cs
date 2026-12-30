using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Autofac;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using EveOPreview.Configuration.Implementation;
using EveOPreview.Services.Esi;
using EveOPreview.Services.Logs;
using EveOPreview.Services.StaticData;
using EveOPreview.Tests.Infrastructure;
using EveOPreview.UI;
using EveOPreview.View;
using Newtonsoft.Json.Linq;
using Serilog;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed class HunterMapHostTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    [InlineData(2)]
    public void IconStaysUnderPointerAtEveryScreenEdge(double scale)
    {
        var area = new PixelRect(-1920, -90, 1920, 1040);
        int side = (int)Math.Round(HunterMapView.IconSize * scale);
        foreach (int x in new[] { area.X, -960, area.Right - side })
        foreach (int y in new[] { area.Y, 430, area.Bottom - side })
        {
            var icon = new PixelPoint(x, y);
            var map = HunterMapController.ExpandAt(icon, area, scale, new(0, 0, 820, 510));
            Assert.Equal(icon, HunterMapController.IconPosition(map, scale));
            Assert.Equal(map, HunterMapController.ExpandAt(icon, area, scale, map));
            Assert.InRange(map.X, area.X, area.Right - (int)Math.Round(map.Width * scale));
            Assert.InRange(map.Y, area.Y, area.Bottom - (int)Math.Round(map.Height * scale));
        }
    }

    [Fact]
    public void MapPreferencesMigrateIndependentlyAndRetainMultipleHuntersAcrossRestarts()
    {
        using var logger = new LoggerConfiguration().CreateLogger();
        string path = Path.GetTempFileName();
        try
        {
            const string original = """{"Theme":"Legacy","FutureSetting":42}""";
            File.WriteAllText(path, original);
            var preferences = new ApplicationPreferences(path, logger);
            Assert.Equal("Dark", preferences.Theme);
            Assert.Empty(preferences.HunterMap.Hunters);
            Assert.Empty(preferences.HunterMap.Followers);
            Assert.True(preferences.HunterMap.ShowSystemNames);
            Assert.True(preferences.HunterMap.HeatMap);
            Assert.Null(preferences.HunterMapPlacement);
            Assert.Equal(original, File.ReadAllText(path));
            int changes = 0;
            preferences.Changed += () => changes++;
            var names = new[] { "Scout One", "Scout Two", "SCOUT ONE" };
            var followers = new[] { "Wing One", "WING ONE", "scout TWO" };
            preferences.SetHunterMap(new()
            {
                Hunters = names, Followers = followers, Mode = HuntMode.Fights, Range = 12, IncludeHighSec = true, Topmost = false,
                Metric = MapMetric.Jumps, Labels = MapLabels.LeadsAndPilots, ShowSystemNames = false,
                HeatMap = false, PositiveDeltaOnly = true, Parallax = false
            });
            names[0] = "Another";
            followers[0] = "Another";
            Assert.True(preferences.HunterMap.IsHunter("scout one"));
            Assert.Equal(MapPilotRole.Follower, preferences.HunterMap.RoleOf("wing ONE"));
            var placement = new ApplicationPreferences.MapPlacement(-1000, 42, 700, 400, true, true);
            preferences.SetHunterMapPlacement(placement);
            Assert.Equal(0, changes);

            var reloaded = new ApplicationPreferences(path, logger);
            Assert.Equal("Dark", reloaded.Theme);
            Assert.Equal(42, (int)JObject.Parse(File.ReadAllText(path))["FutureSetting"]);
            Assert.Equal(placement, reloaded.HunterMapPlacement);
            Assert.Equal(new[] { "Scout One", "Scout Two" }, reloaded.HunterMap.Hunters);
            Assert.Equal("Wing One", Assert.Single(reloaded.HunterMap.Followers));
            Assert.Equal(HuntMode.Fights, reloaded.HunterMap.Mode);
            Assert.Equal(MapMetric.Jumps, reloaded.HunterMap.Metric);
            Assert.Equal(MapLabels.LeadsAndPilots, reloaded.HunterMap.Labels);
            Assert.False(reloaded.HunterMap.ShowSystemNames);
            Assert.False(reloaded.HunterMap.HeatMap);
            Assert.True(reloaded.HunterMap.PositiveDeltaOnly);
            Assert.False(reloaded.HunterMap.Parallax);
            Assert.Equal(12, reloaded.HunterMap.Range);
            Assert.True(reloaded.HunterMap.IncludeHighSec);
            Assert.False(reloaded.HunterMap.Topmost);
            reloaded.SetTheme("Legacy");
            reloaded.SetHunterMap(reloaded.HunterMap.WithRole("scout ONE", MapPilotRole.Unassigned));
            var legacy = new ApplicationPreferences(path, logger);
            Assert.Equal("Legacy", legacy.Theme);
            Assert.Equal("Scout Two", Assert.Single(legacy.HunterMap.Hunters));
            Assert.Equal(MapPilotRole.Unassigned, legacy.HunterMap.RoleOf("Scout One"));
            Assert.Equal("Wing One", Assert.Single(legacy.HunterMap.Followers));
            Assert.False(legacy.HunterMap.ShowSystemNames);
            Assert.Equal(placement, legacy.HunterMapPlacement);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ExistingHunterListsLoadWithoutFollowersAndRoleChangesStayExclusive()
    {
        using var logger = new LoggerConfiguration().CreateLogger();
        string path = Path.GetTempFileName();
        try
        {
            const string original = """{"HunterMap":{"Hunters":["Scout One","SCOUT ONE","Scout Two"],"Range":7,"Mode":1}}""";
            File.WriteAllText(path, original);
            var preferences = new ApplicationPreferences(path, logger);
            Assert.Equal(new[] { "Scout One", "Scout Two" }, preferences.HunterMap.Hunters);
            Assert.Empty(preferences.HunterMap.Followers);
            Assert.True(preferences.HunterMap.ShowSystemNames);
            Assert.True(preferences.HunterMap.HeatMap);
            Assert.Equal(original, File.ReadAllText(path));

            var saved = JObject.Parse(original);
            saved["HunterMap"]["Followers"] = new JArray("Scout ONE", "Wing", "wing");
            File.WriteAllText(path, saved.ToString());
            preferences = new ApplicationPreferences(path, logger);
            var settings = preferences.HunterMap;
            Assert.Equal(MapPilotRole.Hunter, settings.RoleOf("scout one"));
            Assert.Equal("Wing", Assert.Single(settings.Followers));
            Assert.Throws<ArgumentOutOfRangeException>(() => settings.WithRole("Wing", (MapPilotRole)99));
            preferences.SetHunterMap(settings.WithRole("Scout One", MapPilotRole.Follower)
                .WithRole("Scout Two", MapPilotRole.Unassigned).WithRole("Wing", MapPilotRole.Hunter));
            var switched = new ApplicationPreferences(path, logger).HunterMap;
            Assert.Equal("Wing", Assert.Single(switched.Hunters));
            Assert.Equal("Scout One", Assert.Single(switched.Followers));
            Assert.Equal(MapPilotRole.Unassigned, switched.RoleOf("Scout Two"));
            Assert.Equal(7, switched.Range);
            Assert.Equal(HuntMode.Fights, switched.Mode);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("[42]")]
    [InlineData("[false]")]
    [InlineData("[null]")]
    [InlineData("null")]
    [InlineData("\"Scout\"")]
    public void MalformedFollowerListsNeverBecomePilotNames(string followers)
    {
        using var logger = new LoggerConfiguration().CreateLogger();
        string path = Path.GetTempFileName();
        try
        {
            var original = $$$"""{"ConfigVersion":1,"Theme":"Light","HunterMap":{"Followers":{{{followers}}}}}""";
            File.WriteAllText(path, original);
            var preferences = new ApplicationPreferences(path, logger);
            Assert.Equal("Light", preferences.Theme);
            Assert.Empty(preferences.HunterMap.Followers);
            Assert.Equal(original, File.ReadAllText(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void InvalidMapSettingsDoNotReplaceOtherPreferencesOrOverwriteSavedChoices()
    {
        using var logger = new LoggerConfiguration().CreateLogger();
        string path = Path.GetTempFileName();
        try
        {
            const string original = """
                {"Theme":"Light","ConfigVersion":2,"HunterMap":{"Range":99,"Hunters":["A"]},
                 "HunterMapPlacement":{"X":10,"Y":20,"Width":-1,"Height":200}}
                """;
            File.WriteAllText(path, original);
            var preferences = new ApplicationPreferences(path, logger);
            Assert.Equal("Light", preferences.Theme);
            Assert.Empty(preferences.HunterMap.Hunters);
            Assert.Null(preferences.HunterMapPlacement);
            foreach (var invalid in new HunterSettings[]
            {
                new() { Range = 0 }, new() { Range = 13 }, new() { Mode = (HuntMode)123 },
                new() { Metric = (MapMetric)999 }, new() { Labels = (MapLabels)999 },
                new() { Hunters = null }, new() { Hunters = [""] }, new() { Hunters = ["bad\nname"] },
                new() { Hunters = [new string('X', 101)] }, new() { Followers = null }, new() { Followers = [null] },
                new() { Followers = ["   "] }, new() { Followers = ["bad\nname"] }, new() { Followers = [new string('X', 101)] },
                new() { Followers = Enumerable.Repeat("Wing", 1001).ToArray() }
            }) Assert.Throws<ArgumentException>(() => preferences.SetHunterMap(invalid));
            Assert.Equal(original, File.ReadAllText(path));
            preferences.SetHunterMap(new() { Range = 1 });
            var restored = new ApplicationPreferences(path, logger);
            Assert.Equal(1, restored.HunterMap.Range);
            Assert.Null(restored.HunterMapPlacement);
            Assert.Equal(2, (int)JObject.Parse(File.ReadAllText(path))["ConfigVersion"]);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public Task WorkspaceManagesOneMapAndRechecksPilotBeforeSendingAnyWaypoint() =>
        PrivateDesktopRunner.RunAsync("workspace-hunter-map", output);

    internal static void CheckHost()
    {
        using var logger = new LoggerConfiguration().CreateLogger();
        using var lifetime = new ClassicDesktopStyleApplicationLifetime();
        var root = Directory.CreateTempSubdirectory("EveOPreview-HunterMap-").FullName;
        try
        {
            var builder = WorkspaceCompositionTests.CreateBuilder(logger, lifetime, root);
            var transport = new MapTransport();
            var archive = new HistoryTransport(transport.Refresh.AddMinutes(-4));
            builder.Register(_ => new EveRefHistory(EsiHttp.CreateClient(archive))).SingleInstance();
            builder.Register(_ => new StaticDataService(Path.Combine(root, "StaticData"), logger, StaticDataTests.CreateMapExport()))
                .AsSelf().As<IWorkspaceStaticData>().SingleInstance();
            builder.Register(ctx => new EsiSessions(ctx.Resolve<EsiStore>(), Stub.Create<IEveSso>(), TimeProvider.System, automatic: false))
                .AsSelf().As<IEsiAccessProvider>().SingleInstance();
            builder.Register(ctx => new EsiClient(ctx.Resolve<IEsiAccessProvider>(), EsiHttp.CreateClient(transport),
                new EsiRateLimits(), () => DateTimeOffset.UtcNow)).SingleInstance();
            using var container = builder.Build();
            var preferences = container.Resolve<ApplicationPreferences>();
            preferences.SetLanguage("en");
            using var view = container.Resolve<WorkspaceWindow>();
            var host = container.Resolve<HunterMapController>();
            Assert.Same(host, container.Resolve<IHunterMap>());
            var sessions = container.Resolve<EsiSessions>();
            var locations = container.Resolve<EsiPreviewLookup>();
            const string pilot = "Scout One";
            Connect(sessions, 42, pilot);
            locations.SetTargets([new(pilot, 42, false, false)]);
            container.Resolve<CharacterSystemCache>().Observe(pilot, "North", DateTimeOffset.UtcNow, 30000001);
            view.ShowActivated = false;
            view.Show();
            var workspace = view.Workspace;
            workspace.Navigate("HunterMap");
            TestAvalonia.Pump();
            Button Find(string name) => Assert.Single(workspace.GetVisualDescendants().OfType<Button>(), b => b.Name == name);
            void Click(string name)
            {
                var button = Find(name);
                Assert.True(button.IsEnabled && button.IsEffectivelyVisible, name);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                TestAvalonia.Pump();
            }
            void Theme(string theme)
            {
                var result = Finish(view.Backend.ExecuteAsync(new WorkspaceCommand("theme", Value: theme)));
                Assert.True(result.Success, result.Message);
                TestAvalonia.Pump();
            }
            Click("cancel-confirmation");
            Assert.False(Find("hunter-open").IsEnabled);
            host.Open();
            Assert.False(host.IsOpen);
            Assert.True(Finish(container.Resolve<StaticDataService>().UpdateStaticDataAsync()).Success);
            TestAvalonia.PumpUntil(() => Find("hunter-open").IsEnabled);
            ComboBox Role() => Assert.Single(workspace.GetVisualDescendants().OfType<ComboBox>(), c => c.Name == "hunter-role-" + pilot);
            Assert.Equal(new[] { "Hunter", "Follower", "None" }, Role().Items.Cast<string>());
            Assert.Equal("None", Role().SelectedItem);
            Role().SelectedItem = "Follower";
            TestAvalonia.Pump();
            Assert.Equal(MapPilotRole.Follower, host.Settings.RoleOf(pilot));
            Role().SelectedItem = "None";
            TestAvalonia.Pump();
            Assert.Equal(MapPilotRole.Unassigned, host.Settings.RoleOf(pilot));
            Role().SelectedItem = "Hunter";
            TestAvalonia.Pump();
            Assert.True(host.Settings.IsHunter(pilot));
            Assert.Equal(0, transport.Requests);
            Assert.Equal(0, archive.Requests);
            Window mapWindow = null;
            using var opened = Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) =>
            {
                if (window.Content is HunterMapView) mapWindow = window;
            });
            Click("hunter-open");
            TestAvalonia.PumpUntil(() => host.Map != null && archive.Requests > 0);
            Assert.True(host.LoadingDelta);
            Assert.Equal(37, host.Activity.Systems[30000002].Npc);
            Assert.Null(host.Activity.Systems[30000002].Delta);
            Click("hunter-close");
            TestAvalonia.PumpUntil(() => archive.Cancelled);
            Click("hunter-open");
            TestAvalonia.PumpUntil(() => host.Map != null && !host.LoadingDelta);
            Assert.Equal(21, host.Activity.Systems[30000002].Delta);
            int downloads = archive.Requests;
            var history = new HuntHistory(Path.Combine(Path.GetDirectoryName(preferences.FilePath), "SystemActivity.json"));
            var saved = history.Read(DateTimeOffset.UtcNow);
            Assert.NotNull(saved);
            Assert.NotNull(saved.Activity.ArchiveCapturedAt);
            Assert.Equal(21, saved.Activity.Systems[30000002].Delta);
            var handle = host.Handle;
            Assert.NotEqual(IntPtr.Zero, handle);
            Assert.True(Native.IsWindowVisible(handle));
            Assert.Equal(2, transport.Requests);
            Assert.Equal(37, host.Activity.Systems[30000002].Npc);
            var hunter = Assert.Single(host.Pilots);
            Assert.True(hunter.IsRunning && hunter.CanWaypoint && !hunter.FromEsi);
            Assert.Equal(30000001, hunter.SystemId);
            CheckWaypointActions(host, locations, sessions, transport, hunter);
            locations.SetTargets([]);
            Assert.False(Finish(host.SendWaypointsAsync(30000002, [hunter], WaypointAction.Append)).Success);
            TestAvalonia.PumpUntil(() => host.Pilots.Count == 0);
            Assert.True(host.Settings.IsHunter(pilot));
            Assert.DoesNotContain(workspace.GetVisualDescendants().OfType<ComboBox>(), x => x.Name == "hunter-role-" + pilot);
            Assert.Empty(transport.Posts);

            Click("hunter-open");
            Assert.Equal(handle, host.Handle);
            Assert.NotNull(mapWindow);
            var expandedSize = mapWindow.ClientSize;
            var expandedPosition = mapWindow.Position;
            host.SetCollapsed(true);
            TestAvalonia.PumpUntil(() => mapWindow.ClientSize.Width <= HunterMapView.IconSize + 1);
            Assert.True(host.IsCollapsed);
            Assert.Equal(handle, host.Handle);
            Assert.False(mapWindow.CanResize);
            Theme("Light");
            Assert.Equal(handle, host.Handle);
            Assert.True(host.IsCollapsed);
            host.Open();
            TestAvalonia.PumpUntil(() => mapWindow.ClientSize == expandedSize);
            Assert.Equal(expandedPosition, mapWindow.Position);
            Assert.False(host.IsCollapsed);
            Assert.True(mapWindow.CanResize);
            host.SetCollapsed(true);
            TestAvalonia.PumpUntil(() => mapWindow.ClientSize.Height <= HunterMapView.IconSize + 1);
            var area = mapWindow.Screens.ScreenFromWindow(mapWindow).WorkingArea;
            var parked = new PixelPoint(area.Right - 110, area.Bottom - 110);
            mapWindow.Position = parked;
            TestAvalonia.Pump();
            PixelPoint IconCenter()
            {
                var button = Assert.Single(mapWindow.GetVisualDescendants().OfType<Button>(), b => b.Name == "hunter-icon");
                return button.PointToScreen(new Rect(button.Bounds.Size).Center);
            }
            var stationary = IconCenter();
            host.SetCollapsed(false);
            TestAvalonia.PumpUntil(() => mapWindow.ClientSize == expandedSize);
            Assert.Equal((true, true), host.IconCorner);
            Assert.InRange(Math.Abs(IconCenter().X - stationary.X), 0, 1);
            Assert.InRange(Math.Abs(IconCenter().Y - stationary.Y), 0, 1);
            host.SetCollapsed(true);
            TestAvalonia.PumpUntil(() => mapWindow.ClientSize.Height <= HunterMapView.IconSize + 1);
            Assert.Equal(parked, mapWindow.Position);
            workspace.Navigate("HunterMap");
            TestAvalonia.Pump();
            Click("hunter-close");
            Assert.False(host.IsOpen);
            Assert.False(Native.IsWindowVisible(handle));
            Assert.NotNull(container.Resolve<ApplicationPreferences>().HunterMapPlacement);
            Assert.Equal(expandedSize.Width, preferences.HunterMapPlacement.Width, 1);
            Click("hunter-open");
            Assert.True(host.IsOpen);
            Assert.False(host.IsCollapsed);
            Theme("Legacy");
            Assert.False(host.IsOpen);
            workspace.Navigate("HunterMap");
            TestAvalonia.Pump();
            Assert.DoesNotContain(workspace.GetVisualDescendants(), x => x is HunterMapPage);
            host.Open();
            Assert.False(host.IsOpen);
            Assert.False(host.Save(new()).Success);
            Theme("Dark");
            workspace.Navigate("HunterMap");
            TestAvalonia.Pump();
            Click("hunter-open");
            Assert.True(host.IsOpen);
            view.Dispose();
            Assert.False(host.IsOpen);
            Assert.Equal(IntPtr.Zero, host.Handle);
            Assert.Equal(9, transport.Requests); // Two public GETs and seven explicit POSTs. Reopen uses the cached hour.
            Assert.Empty(transport.Posts);
            Assert.Equal(downloads, archive.Requests);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static void Connect(EsiSessions sessions, int id, string name, bool waypoint = true) =>
        sessions.ConnectAsync(new(id, name, "owner", [.. (waypoint ? EsiScopes.WriteWaypoint : EsiScopes.ReadOnline)],
            DateTimeOffset.UtcNow.AddMinutes(20), $"fake-access-{id}", $"fake-refresh-{id}"),
            null, CancellationToken.None, sessions.AuthorizationFor(id)).GetAwaiter().GetResult();

    private static void CheckWaypointActions(HunterMapController host, EsiPreviewLookup locations,
        EsiSessions sessions, MapTransport transport, MapPilot hunter)
    {
        const int south = 30000002, rim = 30000003;
        CommandResult Send(int system, WaypointAction action, params MapPilot[] pilots) =>
            Finish(host.SendWaypointsAsync(system, pilots, action));

        // The selected character may still be visible in a menu after discovery or consent changes.
        Assert.False(Send(31000001, WaypointAction.Append, hunter).Success); // No gate.
        Assert.False(Send(south, WaypointAction.Append, hunter with { CharacterId = 43 }).Success);
        Assert.False(Send(south, WaypointAction.SetDestinationForAll).Success);
        Assert.False(Send(south, (WaypointAction)999, hunter).Success);
        Assert.Empty(transport.Posts);

        // Hold an append in the transport while attempting to replace the same pilot's route.
        var reply = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        transport.Pending = reply.Task;
        var pending = host.SendWaypointsAsync(south, [hunter], WaypointAction.Append);
        try
        {
            TestAvalonia.PumpUntil(() => !transport.Posts.IsEmpty);
            Assert.False(Send(rim, WaypointAction.SetDestination, hunter).Success);
        }
        finally
        {
            transport.Pending = null;
            reply.SetResult(new(HttpStatusCode.NoContent));
        }
        Assert.True(Finish(pending).Success);
        transport.CheckPosts(south, false, 42);
        Assert.True(Send(rim, WaypointAction.SetDestination, hunter).Success);
        transport.CheckPosts(rim, true, 42);

        const string wing = "Wing Two", reader = "Observer", late = "Late Arrival";
        Connect(sessions, 43, wing);
        Connect(sessions, 44, reader, waypoint: false);
        Connect(sessions, 45, late);
        var scoutTarget = new EsiPreviewLookup.Target(hunter.Name, 42, false, false);
        var wingTarget = new EsiPreviewLookup.Target(wing, 43, false, false);
        var observerTarget = new EsiPreviewLookup.Target(reader, 44, false, false);
        var lateTarget = new EsiPreviewLookup.Target(late, 45, false, false);
        locations.SetTargets([scoutTarget, wingTarget, observerTarget]);
        TestAvalonia.PumpUntil(() => host.Pilots.Count == 3);
        var second = Assert.Single(host.Pilots, p => p.Name == wing);
        var observer = Assert.Single(host.Pilots, p => p.Name == reader);
        Assert.True(second.CanWaypoint);
        Assert.Equal(MapPilotRole.Unassigned, host.Settings.RoleOf(wing));
        Assert.False(Send(south, WaypointAction.SetDestinationForAll, second).Success);
        Assert.False(observer.CanWaypoint);
        Assert.True(host.Save(host.Settings.WithRole(wing, MapPilotRole.Follower)
            .WithRole(reader, MapPilotRole.Hunter).WithRole(late, MapPilotRole.Follower)).Success);
        Assert.False(Send(south, WaypointAction.SetDestinationForAll, observer with { CanWaypoint = true }).Success);
        Assert.False(Send(south, WaypointAction.SetDestinationForAll, second with { IsRunning = false }).Success);
        foreach (var action in new[] { WaypointAction.Append, WaypointAction.SetDestination })
        {
            Assert.False(Send(south, action, second).Success);
            Assert.False(Send(south, action, hunter, second).Success);
            Assert.False(Send(south, action, observer with { CanWaypoint = true }).Success);
        }
        Assert.Empty(transport.Posts);

        // A new eligible pilot appears after the menu records its recipients. Only those
        // present in the approved snapshot may be sent a destination, once each.
        locations.SetTargets([scoutTarget, wingTarget, observerTarget, lateTarget]);
        Assert.True(Assert.Single(locations.ReadMapPilots(), p => p.Name == late).CanWaypoint);
        var all = Send(south, WaypointAction.SetDestinationForAll, hunter, second, second with { SystemName = "South" });
        Assert.True(all.Success, all.Message);
        Assert.Contains("2/2", all.Message);
        transport.CheckPosts(south, true, 42, 43);

        transport.Reject = "fake-access-43";
        var partial = Send(rim, WaypointAction.SetDestinationForAll, second, hunter);
        Assert.False(partial.Success);
        Assert.Contains("1/2", partial.Message);
        Assert.Contains(wing, partial.Message);
        Assert.DoesNotContain("fake-access", partial.Message);
        transport.CheckPosts(rim, true, 42, 43);
        transport.Reject = null;

        // A stale confirmation cannot include a pilot whose assignment was cleared.
        Assert.True(host.Save(host.Settings.WithRole(wing, MapPilotRole.Unassigned)).Success);
        Assert.False(Send(south, WaypointAction.SetDestinationForAll, second).Success);
        Assert.Empty(transport.Posts);
        Assert.True(host.Save(host.Settings.WithRole(wing, MapPilotRole.Follower)).Success);

        // One pilot lost the grant and another logged out. The remaining pilot still gets
        // exactly one POST. Both skipped names must be visible to the user.
        var latePilot = Assert.Single(locations.ReadMapPilots(), p => p.Name == late);
        Connect(sessions, 43, wing, waypoint: false);
        locations.SetTargets([scoutTarget, wingTarget, observerTarget]);
        var stale = Send(south, WaypointAction.SetDestinationForAll, second, latePilot, hunter);
        Assert.False(stale.Success);
        Assert.Contains("1/3", stale.Message);
        Assert.Contains(wing, stale.Message);
        Assert.Contains(late, stale.Message);
        transport.CheckPosts(south, true, 42);
    }

    private static T Finish<T>(Task<T> task)
    {
        TestAvalonia.PumpUntil(() => task.IsCompleted);
        return task.GetAwaiter().GetResult();
    }

    private sealed class HistoryTransport(DateTimeOffset capture) : HttpMessageHandler
    {
        internal int Requests;
        internal volatile bool Cancelled;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref Requests) == 1)
            {
                try { await Task.Delay(Timeout.Infinite, cancellationToken); }
                finally { Cancelled = cancellationToken.IsCancellationRequested; }
            }
            string name = FormattableString.Invariant($"system-kills-{capture:yyyy-MM-dd_HH-mm-ss}.json.bz2");
            if (request.RequestUri.AbsolutePath.EndsWith("index.json"))
            {
                var entry = new { name, file_time = capture, type = "system-kills" };
                return new() { Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(new { files = new[] { entry } })) };
            }
            return new() { Content = new ByteArrayContent(EveRefHistoryTests.Compress(
                """[{"system_id":30000002,"npc_kills":16,"ship_kills":0,"pod_kills":0}]""")) };
        }
    }

    private sealed class MapTransport : HttpMessageHandler
    {
        internal readonly DateTimeOffset Refresh = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddMinutes(-15).ToUnixTimeSeconds());
        internal int Requests;
        internal readonly ConcurrentQueue<string> Posts = new();
        internal Task<HttpResponseMessage> Pending;
        internal string Reject;

        internal void CheckPosts(int system, bool clear, params int[] pilots)
        {
            string path = $"/ui/autopilot/waypoint?add_to_beginning=false&clear_other_waypoints={(clear ? "true" : "false")}&destination_id={system}";
            Assert.Equal(pilots.Select(id => $"Bearer fake-access-{id} {path}").Order(), Posts.Order());
            Posts.Clear();
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Requests);
            if (request.Method == HttpMethod.Post)
            {
                Posts.Enqueue($"{request.Headers.Authorization} {request.RequestUri.PathAndQuery}");
                if (Pending is { } held) return held.WaitAsync(cancellationToken);
                var status = request.Headers.Authorization?.Parameter == Reject ? HttpStatusCode.Forbidden : HttpStatusCode.NoContent;
                return Task.FromResult(new HttpResponseMessage(status));
            }
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Null(request.Headers.Authorization);
            var body = request.RequestUri.AbsolutePath switch
            {
                "/universe/system_kills" => """[{"system_id":30000002,"npc_kills":37,"ship_kills":1,"pod_kills":0}]""",
                "/universe/system_jumps" => """[{"system_id":30000002,"ship_jumps":13}]""",
                _ => throw new InvalidOperationException("Unexpected request.")
            };
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
            response.Content.Headers.LastModified = Refresh;
            return Task.FromResult(response);
        }
    }
}
