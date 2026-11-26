using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using EveOPreview.Configuration;
using EveOPreview.Configuration.Implementation;
using EveOPreview.Input;
using EveOPreview.Mediator.Messages;
using EveOPreview.Services;
using EveOPreview.Services.Implementation;
using EveOPreview.Services.Interface;
using EveOPreview.Tests.Infrastructure;
using EveOPreview.View;
using MediatR;
using Newtonsoft.Json;
using Serilog;
using Xunit;

namespace EveOPreview.Tests.Checks;

// Runs within the logout-positions private desktop worker.
internal static class LogoutThumbnailInteractionTests
{
    internal static void CheckInteractions()
    {
        using var logger = new LoggerConfiguration().CreateLogger();
        var config = new ThumbnailConfiguration
        {
            EnablePerClientThumbnailLayouts = true,
            PreserveThumbnailPositionOnLogout = false,
            LoginThumbnailLocation = new Point(20, 30)
        };
        using var pilot = new ProcessInfo((IntPtr)601, IntPtr.Zero, 61, "EVE - Pilot", "ExeFile");
        using var wing = new ProcessInfo((IntPtr)602, IntPtr.Zero, 62, "EVE - Wing", "ExeFile");
        ProcessInfo current = pilot;
        var processes = new List<IProcessInfo> { current, wing };
        var added = new List<IProcessInfo>(processes);
        var updated = new List<IProcessInfo>();
        var monitor = Stub.Create<IProcessMonitor>((method, args) =>
        {
            if (method.Name == "GetAllProcesses") return processes;
            if (method.Name == "LookupCachedProcessByWindowHandle")
                return processes.FirstOrDefault(p => p.MainWindowHandle == (IntPtr)args[0]);
            if (method.Name == "GetMainProcess") return new TestProcessInfo(699, "Host", "host");
            if (method.Name == "GetUpdatedProcesses")
            {
                args[0] = added.ToArray(); args[1] = updated.ToArray(); args[2] = Array.Empty<IProcessInfo>();
                added.Clear(); updated.Clear();
            }
            return Stub.Default(method.ReturnType);
        });
        IntPtr foreground = pilot.MainWindowHandle;
        var windows = Stub.Create<IWindowManager>((method, args) => method.Name == "GetForegroundWindowHandle"
            ? foreground : Stub.Default(method.ReturnType));
        var saves = new List<ThumbnailConfiguration>();
        var mediator = Stub.Create<IMediator>((method, args) =>
        {
            if (args.FirstOrDefault() is SaveConfiguration)
                saves.Add(JsonConvert.DeserializeObject<ThumbnailConfiguration>(JsonConvert.SerializeObject(config)));
            return Stub.Default(method.ReturnType);
        });
        ThumbnailManager manager = null;
        var factory = Stub.Create<IThumbnailViewFactory>((method, args) =>
            new Preview(config, windows, Stub.Create<IGlobalPointerInput>(), mediator, manager)
            { Id = (IntPtr)args[0], Title = (string)args[1], ThumbnailSize = (Size)args[2] });
        using (manager = new ThumbnailManager(mediator, config, monitor, windows, factory,
            Stub.Create<IHotkeyService>(), Stub.Create<IHookService>(), Stub.Create<IGlobalEvents>(), logger))
        {
            void Call(string method) => typeof(ThumbnailManager).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(manager, null);
            void Discover() { Call("UpdateThumbnailsList"); Call("RefreshThumbnails"); }
            void Rename(string title)
            {
                processes[0] = current = current.WithTitle(title);
                updated.Add(current);
                Discover();
            }

            var loginLayout = new Point(60, 80);
            config.SetThumbnailLocation("EVE", "EVE", loginLayout);
            config.SetThumbnailLocation("EVE", pilot.Title, new Point(90, 100));
            Discover();
            var preview = (Preview)manager.GetClientByPointer(pilot.MainWindowHandle);
            var wingPreview = (Preview)manager.GetClientByPointer(wing.MainWindowHandle);
            var lastPosition = new Point(400, 320);
            preview.ThumbnailLocation = lastPosition;
            Rename("EVE");
            Assert.Equal(loginLayout, preview.ThumbnailLocation); // No settings apply between discovery and this check.
            config.PreserveThumbnailPositionOnLogout = true;
            Rename(pilot.Title);
            preview.ThumbnailLocation = lastPosition;
            Rename("EVE");
            Assert.Equal(lastPosition, preview.ThumbnailLocation);

            manager.BeginThumbnailEdit(preview.Id, ThumbnailEditKind.Geometry);
            preview.ThumbnailLocation = new Point(550, 380);
            preview.ThumbnailMoved(preview.Id);
            manager.CompleteThumbnailEdit(preview.Id);
            foreground = wing.MainWindowHandle;
            Call("RefreshThumbnails");
            Assert.Equal(wing.MainWindowHandle, manager.GetActiveClient().Id);
            Assert.True(manager.CanUndoThumbnailEdit);
            manager.UndoThumbnailEdit().GetAwaiter().GetResult();
            Assert.Equal(lastPosition, preview.ThumbnailLocation);
            Assert.Equal(loginLayout, config.GetThumbnailLocation("EVE", "EVE", Point.Empty));
            Assert.Equal(Point.Empty, config.GetThumbnailLocation("EVE", wing.Title, Point.Empty));

            manager.ToggleThumbnailSelection(preview.Id);
            manager.ToggleThumbnailSelection(wingPreview.Id);
            Assert.True(manager.BeginSelectionTransform(preview.Id, resize: false));
            var delta = new Size(35, 45);
            var movedWing = wingPreview.ThumbnailLocation + delta;
            int savesBeforeGroup = saves.Count;
            preview.ThumbnailLocation += delta;
            preview.ThumbnailMoved(preview.Id);
            manager.EndSelectionTransform(preview.Id);
            Assert.Equal(savesBeforeGroup + 1, saves.Count);
            Assert.Equal(movedWing, saves[^1].GetThumbnailLocation(wing.Title, wing.Title, Point.Empty));
            Assert.Equal(Point.Empty, saves[^1].GetThumbnailLocation("EVE", wing.Title, Point.Empty));
            manager.ClearThumbnailSelection();

            var region = new ThumbnailRegion { Id = "shared", Name = "Shared", X = 430, Y = 120, Width = 440, Height = 250 };
            config.ThumbnailRegions.Add(region);
            Assert.True(manager.DockThumbnail(preview.Id, region.Id).GetAwaiter().GetResult());
            Assert.Equal(new Point(region.X, region.Y), preview.ThumbnailLocation);
            Assert.Equal(new Size(region.Width, region.Height), preview.ThumbnailSize);
            region.X = 510;
            manager.ApplyRegionLayout();
            Assert.Equal(new Point(region.X, region.Y), preview.ThumbnailLocation);
            manager.UndockThumbnail(preview.Id).GetAwaiter().GetResult();
            manager.ApplyRuntimeSettings();
            Assert.Equal(new Point(region.X, region.Y), preview.ThumbnailLocation);
            Assert.Equal(loginLayout, config.GetThumbnailLocation("EVE", "EVE", Point.Empty));
            Assert.Equal(Point.Empty, config.GetThumbnailLocation("EVE", wing.Title, Point.Empty));

            manager.BeginThumbnailEdit(preview.Id, ThumbnailEditKind.Geometry);
            preview.ThumbnailLocation += delta;
            preview.ThumbnailMoved(preview.Id);
            manager.CompleteThumbnailEdit(preview.Id);
            Assert.True(manager.CanUndoThumbnailEdit);
            config.PreserveThumbnailPositionOnLogout = false;
            manager.ApplyLogoutThumbnailPositionSetting();
            Assert.Equal(config.LoginThumbnailLocation, preview.ThumbnailLocation);
            Assert.False(manager.CanUndoThumbnailEdit);
        }
    }
}
