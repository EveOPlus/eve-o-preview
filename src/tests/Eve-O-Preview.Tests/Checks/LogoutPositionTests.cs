using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using EveOPreview.Configuration;
using EveOPreview.Configuration.Implementation;
using EveOPreview.Input;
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

public sealed class LogoutPositionTests
{
    [Fact]
    public void DefaultsAndExplicitChoicesSurviveSerialization()
    {
        var defaults = JsonConvert.DeserializeObject<ThumbnailConfiguration>("{}");
        Assert.True(defaults.PreserveClientPositionOnLogout);
        Assert.True(defaults.PreserveThumbnailPositionOnLogout);
        defaults.PreserveClientPositionOnLogout = false;
        defaults.PreserveThumbnailPositionOnLogout = false;
        var copy = JsonConvert.DeserializeObject<ThumbnailConfiguration>(JsonConvert.SerializeObject(defaults));
        Assert.False(copy.PreserveClientPositionOnLogout);
        Assert.False(copy.PreserveThumbnailPositionOnLogout);
    }

    [Fact]
    public void CharacterHistoryFollowsRenamesButNotAReplacementProcess()
    {
        using var initial = new ProcessInfo((IntPtr)101, IntPtr.Zero, 10, "", "ExeFile");
        var login = initial.WithTitle("EVE");
        Assert.False(login.HasEnteredCharacterSession);
        var named = login.WithTitle("EVE - Pilot");
        var logout = named.WithTitle("eve");
        Assert.True(logout.HasEnteredCharacterSession);
        Assert.True(logout.WithTitle("EVE - Other Pilot").WithTitle("EVE").HasEnteredCharacterSession);
        Assert.Same(initial.OwnedHandle, logout.OwnedHandle);
        using var replacement = new ProcessInfo(initial.MainWindowHandle, IntPtr.Zero, 11, "EVE", "ExeFile");
        Assert.False(replacement.HasEnteredCharacterSession);
        using var attached = new ProcessInfo((IntPtr)102, IntPtr.Zero, 12, "EVE - Already logged in", "ExeFile");
        Assert.True(attached.WithTitle("EVE").HasEnteredCharacterSession);
        using var external = new ProcessInfo((IntPtr)103, IntPtr.Zero, 13, "EVE - Document", "notepad");
        Assert.False(external.WithTitle("EVE").HasEnteredCharacterSession);
    }

    internal static void CheckLifecycle()
    {
        TestAvalonia.Initialize();
        CheckNativeLayout();
        foreach (bool clientEnabled in new[] { false, true })
        foreach (bool thumbnailEnabled in new[] { false, true })
        foreach (bool maximized in new[] { false, true })
            CheckLifecycle(clientEnabled, thumbnailEnabled, maximized);
        LogoutThumbnailInteractionTests.CheckInteractions();
    }

    private static void CheckLifecycle(bool clientEnabled, bool thumbnailEnabled, bool maximized)
    {
        using var logger = new LoggerConfiguration().CreateLogger();
        var config = new ThumbnailConfiguration
        {
            EnableClientLayoutTracking = true,
            PreserveClientPositionOnLogout = clientEnabled,
            PreserveThumbnailPositionOnLogout = thumbnailEnabled,
            LoginThumbnailLocation = new Point(25, 35),
            EnableThumbnailSnap = false
        };
        var savedLogin = new ClientLayout(100, 120, 900, 600, maximized);
        var savedCharacter = new ClientLayout(400, 420, 1000, 700, false);
        config.SetClientLayout("EVE", savedLogin);
        config.SetClientLayout("EVE - Pilot", savedCharacter);
        config.SetThumbnailLocation("EVE", "EVE", new Point(65, 75));
        config.SetThumbnailLocation("EVE - Pilot", "EVE", new Point(300, 230));
        ProcessInfo current = new((IntPtr)101, IntPtr.Zero, 10, "EVE", "ExeFile");
        using var otherLogin = new ProcessInfo((IntPtr)102, IntPtr.Zero, 12, "EVE", "ExeFile");
        var added = new List<IProcessInfo> { current };
        var updated = new List<IProcessInfo>();
        var removed = new List<IProcessInfo>();
        var monitor = Stub.Create<IProcessMonitor>((method, args) =>
        {
            if (method.Name == "GetAllProcesses") return new List<IProcessInfo> { current };
            if (method.Name == "LookupCachedProcessByWindowHandle")
                return (IntPtr)args[0] == otherLogin.MainWindowHandle ? otherLogin : current;
            if (method.Name == "GetMainProcess") return new TestProcessInfo(999, "Host", "host");
            if (method.Name == "GetUpdatedProcesses")
            {
                args[0] = added.ToList(); args[1] = updated.ToList(); args[2] = removed.ToList();
                added.Clear(); updated.Clear(); removed.Clear();
            }
            return Stub.Default(method.ReturnType);
        });
        var clientPosition = (Left: 600, Top: 620, Right: 1400, Bottom: 1220);
        var nativeOperations = new List<ClientLayout>();
        var windows = Stub.Create<IWindowManager>((method, args) =>
        {
            if (method.Name == "GetForegroundWindowHandle") return current.MainWindowHandle;
            if (method.Name == "GetWindowPosition") return (IntPtr)args[0] == otherLogin.MainWindowHandle
                ? (50, 60, 1250, 760) : clientPosition;
            if (method.Name == "ApplyClientLayout")
            {
                var layout = (ClientLayout)args[1];
                nativeOperations.Add(layout);
                if ((IntPtr)args[0] == current.MainWindowHandle)
                    clientPosition = (layout.X, layout.Y, layout.X + layout.Width, layout.Y + layout.Height);
            }
            return Stub.Default(method.ReturnType);
        });
        string savedProfile = null;
        var mediator = Stub.Create<IMediator>((method, args) =>
        {
            if (args.FirstOrDefault() is EveOPreview.Mediator.Messages.SaveConfiguration)
                savedProfile = JsonConvert.SerializeObject(config);
            return Stub.Default(method.ReturnType);
        });
        ThumbnailManager manager = null;
        var factory = Stub.Create<IThumbnailViewFactory>((method, args) => new Preview(config, windows,
            Stub.Create<IGlobalPointerInput>(), mediator, manager)
        { Id = (IntPtr)args[0], Title = (string)args[1], ThumbnailSize = (Size)args[2] });
        using (manager = new ThumbnailManager(mediator, config, monitor, windows, factory,
            Stub.Create<IHotkeyService>(), Stub.Create<IHookService>(), Stub.Create<IGlobalEvents>(), logger))
        {
            void Call(string method) => typeof(ThumbnailManager).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(manager, null);
            void Rename(string title, IProcessInfo simultaneous = null)
            {
                current = current.WithTitle(title);
                updated.Add(current);
                if (simultaneous != null) updated.Add(simultaneous);
                Call("UpdateThumbnailsList");
                Call("RefreshThumbnails");
            }
            void Move(Preview view, Point location) { view.ThumbnailLocation = location; view.ThumbnailMoved?.Invoke(view.Id); }
            Call("UpdateThumbnailsList");
            var preview = (Preview)manager.GetClientByPointer(current.MainWindowHandle);
            Assert.Equal(config.LoginThumbnailLocation, preview.ThumbnailLocation);
            Assert.Equal(clientEnabled ? new[] { savedLogin } : Array.Empty<ClientLayout>(), nativeOperations);

            // Move the initial login window and enter the character directly.
            // No preview activation or manual layout capture intervenes.
            clientPosition = (600, 620, 1400, 1220);
            Rename("EVE - Pilot");
            Assert.Same(savedCharacter, nativeOperations.Last());
            var startupLayout = config.GetClientLayout("EVE");
            Assert.Equal(clientEnabled ? 600 : 100, startupLayout.X);
            if (clientEnabled)
                Assert.Equal(600, JsonConvert.DeserializeObject<ThumbnailConfiguration>(savedProfile).GetClientLayout("EVE").X);
            Assert.Equal(new Point(300, 230), preview.ThumbnailLocation);
            var beforeLogout = new Point(470, 350);
            Move(preview, beforeLogout);
            int operations = nativeOperations.Count;
            Rename("eVe");
            Assert.Same(preview, manager.GetClientByPointer(current.MainWindowHandle));
            manager.ApplyRuntimeSettings();
            Assert.Equal(thumbnailEnabled ? beforeLogout : new Point(65, 75), preview.ThumbnailLocation);
            clientPosition = (800, 820, 1800, 1520);
            Call("UpdateClientLayouts");
            Assert.Equal(operations, nativeOperations.Count);
            Assert.Same(startupLayout, config.GetClientLayout("EVE"));

            var afterLogout = new Point(520, 380);
            manager.BeginThumbnailEdit(preview.Id, ThumbnailEditKind.Geometry);
            Move(preview, afterLogout);
            manager.CompleteThumbnailEdit(preview.Id);
            Assert.Equal(thumbnailEnabled ? new Point(65, 75) : afterLogout,
                config.GetThumbnailLocation("EVE", "EVE", Point.Empty));
            manager.UndoThumbnailEdit().GetAwaiter().GetResult();
            Assert.Equal(thumbnailEnabled ? beforeLogout : new Point(65, 75), preview.ThumbnailLocation);
            Assert.Equal(new Point(65, 75), config.GetThumbnailLocation("EVE", "EVE", Point.Empty));
            Assert.Equal(new Point(25, 35), config.LoginThumbnailLocation);

            config.EnableCompatibilityMode = true;
            manager.ApplyRuntimeSettings();
            var recreated = (Preview)manager.GetClientByPointer(current.MainWindowHandle);
            Assert.NotSame(preview, recreated);
            Assert.Equal(thumbnailEnabled ? beforeLogout : new Point(65, 75), recreated.ThumbnailLocation);
            Assert.Equal(operations, nativeOperations.Count);
            Rename("EVE - Pilot");
            Assert.Equal(operations + 1, nativeOperations.Count);
            Assert.Equal(beforeLogout, recreated.ThumbnailLocation);
            Rename("EVE");
            Call("UpdateClientLayouts");
            Assert.Same(startupLayout, config.GetClientLayout("EVE"));

            removed.Add(current);
            current = new ProcessInfo(current.MainWindowHandle, IntPtr.Zero, 11, "EVE", "ExeFile");
            added.Add(current);
            added.Add(otherLogin);
            operations = nativeOperations.Count;
            Call("UpdateThumbnailsList");
            Assert.Equal(operations + (clientEnabled ? 2 : 0), nativeOperations.Count);
            Assert.Equal(config.LoginThumbnailLocation, manager.GetClientByPointer(current.MainWindowHandle).ThumbnailLocation);
            clientPosition = (700, 720, 1500, 1320);
            var selected = manager.GetClientByPointer(current.MainWindowHandle);
            selected.ThumbnailActivated.Invoke(selected.Id);
            Assert.Equal(clientEnabled ? 700 : 100, config.GetClientLayout("EVE").X);
            if (clientEnabled)
                Assert.Equal(700, JsonConvert.DeserializeObject<ThumbnailConfiguration>(savedProfile).GetClientLayout("EVE").X);
            config.ThumbnailRegions.Add(new() { Id = "character", Name = "Character", X = -350, Y = 180, Width = 384, Height = 216 });
            config.ClientRegionAssignments["EVE - Pilot"] = "character";
            clientPosition = (725, 720, 1525, 1320);
            Rename("EVE - Pilot", otherLogin.WithTitle("EVE - Second Pilot"));
            Assert.Equal(clientEnabled ? 725 : 100, config.GetClientLayout("EVE").X);
            Assert.Equal(new Point(-350, 180), manager.GetClientByPointer(current.MainWindowHandle).ThumbnailLocation);
            Rename("EVE");
            if (thumbnailEnabled)
                Assert.Equal(new Point(-350, 180), manager.GetClientByPointer(current.MainWindowHandle).ThumbnailLocation);
            manager.ApplyRegionLayout();
            Assert.Equal(thumbnailEnabled ? new Point(-350, 180) : new Point(65, 75),
                manager.GetClientByPointer(current.MainWindowHandle).ThumbnailLocation);
            config.EnableClientLayoutTracking = false;
            Call("UpdateClientLayouts");
            Assert.Null(config.GetClientLayout("EVE"));
        }
        current.Dispose();
    }

    private static void CheckNativeLayout()
    {
        using var logger = new LoggerConfiguration().CreateLogger();
        var windows = new WindowManager(Stub.Create<IHookService>(), logger);
        using var source = new System.Windows.Forms.Form { Size = new Size(430, 270) };
        source.Show();
        var original = windows.GetWindowPosition(source.Handle);
        var screens = System.Windows.Forms.Screen.AllScreens;
        var initial = System.Windows.Forms.Screen.FromHandle(source.Handle);
        var target = screens.FirstOrDefault(screen => screen.DeviceName != initial.DeviceName) ?? initial;
        Console.WriteLine($"Native layout check used {screens.Length} available display(s), from {initial.DeviceName} to {target.DeviceName}.");
        var maximize = new ClientLayout(target.WorkingArea.Left, target.WorkingArea.Top,
            target.WorkingArea.Width, target.WorkingArea.Height, true);
        source.WindowState = System.Windows.Forms.FormWindowState.Maximized;
        windows.ApplyClientLayout(source.Handle, maximize);
        System.Windows.Forms.Application.DoEvents();
        Assert.True(windows.IsWindowMaximized(source.Handle));
        Assert.Equal(target.DeviceName, System.Windows.Forms.Screen.FromHandle(source.Handle).DeviceName);

        // Restore Down from a historical full-screen-sized layout must recover
        // the ordinary window and keep it on the requested display.
        source.WindowState = System.Windows.Forms.FormWindowState.Normal;
        System.Windows.Forms.Application.DoEvents();
        var restored = windows.GetWindowPosition(source.Handle);
        Assert.Equal((original.Right - original.Left, original.Bottom - original.Top),
            (restored.Right - restored.Left, restored.Bottom - restored.Top));
        Assert.Equal(target.DeviceName, System.Windows.Forms.Screen.FromHandle(source.Handle).DeviceName);
        if (initial.DeviceName == target.DeviceName) Assert.Equal(original, restored);

        source.WindowState = System.Windows.Forms.FormWindowState.Maximized;
        var position = new ClientLayout(target.WorkingArea.Left + 24, target.WorkingArea.Top + 28, 360, 240, false);
        windows.ApplyClientLayout(source.Handle, position);
        System.Windows.Forms.Application.DoEvents();
        Assert.False(windows.IsWindowMaximized(source.Handle));
        Assert.Equal((position.X, position.Y, position.X + position.Width, position.Y + position.Height),
            windows.GetWindowPosition(source.Handle));
    }
}
