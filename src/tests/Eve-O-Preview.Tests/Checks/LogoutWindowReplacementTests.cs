using System;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using EveOPreview.Configuration.Implementation;
using EveOPreview.Input;
using EveOPreview.Services;
using EveOPreview.Services.Implementation;
using EveOPreview.Services.Interface;
using EveOPreview.Tests.Infrastructure;
using EveOPreview.View;
using MediatR;
using Serilog;
using Xunit;

namespace EveOPreview.Tests.Checks;

internal static class LogoutWindowReplacementTests
{
    internal static void CheckDiscovery()
    {
        using var logger = new LoggerConfiguration().CreateLogger();
        bool enumerate = true;
        using var monitor = new ProcessMonitor(logger, () => enumerate ? [Process.GetCurrentProcess()] : []);
        using var first = new Form { Text = "First source window" };
        using var second = new Form { Text = "Replacement source window" };
        first.Show();
        Application.DoEvents();
        monitor.GetUpdatedProcesses(out var added, out _, out _);
        var firstRecord = Assert.IsType<ProcessInfo>(Assert.Single(added));
        Assert.Equal(first.Handle, firstRecord.MainWindowHandle);
        Assert.NotEqual(IntPtr.Zero, firstRecord.ProcessHandle);

        first.Close();
        Application.DoEvents();
        monitor.GetUpdatedProcesses(out added, out _, out var removed);
        Assert.Empty(added);
        Assert.Same(firstRecord, Assert.Single(removed));
        Assert.Empty(monitor.GetAllProcesses());
        Assert.True(firstRecord.OwnedHandle.IsClosed);
        Assert.Equal(IntPtr.Zero, firstRecord.ProcessHandle);

        second.Show();
        Application.DoEvents();
        monitor.GetUpdatedProcesses(out added, out _, out _);
        var replacement = Assert.IsType<ProcessInfo>(Assert.Single(added));
        // WinForms can recreate an HWND when the top-level is first shown.
        Assert.Equal(second.Text, replacement.Title);
        Assert.Equal(second.Handle, replacement.MainWindowHandle);
        Assert.NotEqual(firstRecord.MainWindowHandle, replacement.MainWindowHandle);
        Assert.Equal(firstRecord.ProcessId, replacement.ProcessId);
        Assert.Same(firstRecord.WindowSession, replacement.WindowSession);
        Assert.NotEqual(IntPtr.Zero, replacement.ProcessHandle);

        enumerate = false;
        monitor.GetUpdatedProcesses(out _, out _, out removed);
        Assert.Same(replacement, Assert.Single(removed));
        Assert.True(replacement.OwnedHandle.IsClosed);
        enumerate = true;
        monitor.GetUpdatedProcesses(out added, out _, out _);
        var rediscovered = Assert.IsType<ProcessInfo>(Assert.Single(added));
        Assert.Equal(replacement.MainWindowHandle, rediscovered.MainWindowHandle);
        Assert.NotSame(replacement.WindowSession, rediscovered.WindowSession);
    }

    internal static void CheckPreviewTransfer()
    {
        using var logger = new LoggerConfiguration().CreateLogger();
        var config = new ThumbnailConfiguration { LoginThumbnailLocation = new Point(21, 35) };
        var loginLayout = new Point(78, 94);
        var characterLocation = new Point(390, 260);
        var region = new ThumbnailRegion { Id = "login-region", Name = "Login", X = -300, Y = 170 };
        config.ThumbnailRegions.Add(region);
        config.SetThumbnailLocation("EVE", "EVE", loginLayout);

        IProcessInfo current = null;
        IProcessInfo previous = null;
        var monitor = Stub.Create<IProcessMonitor>((method, args) =>
        {
            if (method.Name == "GetAllProcesses") return current == null ? Array.Empty<IProcessInfo>() : new[] { current };
            if (method.Name == "LookupCachedProcessByWindowHandle") return current?.MainWindowHandle == (IntPtr)args[0] ? current : null;
            if (method.Name == "GetMainProcess") return new TestProcessInfo(799, "Host", "host");
            if (method.Name == "GetUpdatedProcesses")
            {
                args[0] = current == null ? Array.Empty<IProcessInfo>() : new[] { current };
                args[1] = Array.Empty<IProcessInfo>();
                args[2] = previous == null ? Array.Empty<IProcessInfo>() : new[] { previous };
            }
            return Stub.Default(method.ReturnType);
        });
        var windows = Stub.Create<IWindowManager>((method, args) => method.Name == "GetForegroundWindowHandle"
            ? current?.MainWindowHandle ?? IntPtr.Zero : Stub.Default(method.ReturnType));
        var mediator = Stub.Create<IMediator>();
        ThumbnailManager manager = null;
        var factory = Stub.Create<IThumbnailViewFactory>((method, args) =>
            new Preview(config, windows, Stub.Create<IGlobalPointerInput>(), mediator, manager)
            { Id = (IntPtr)args[0], Title = (string)args[1], ThumbnailSize = (Size)args[2] });
        using (manager = new ThumbnailManager(mediator, config, monitor, windows, factory,
            Stub.Create<IHotkeyService>(), Stub.Create<IHookService>(), Stub.Create<IGlobalEvents>(), logger))
        {
            void Replace(IProcessInfo next)
            {
                previous = current;
                current = next;
                const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
                typeof(ThumbnailManager).GetMethod("UpdateThumbnailsList", flags).Invoke(manager, null);
                typeof(ThumbnailManager).GetMethod("RefreshThumbnails", flags).Invoke(manager, null);
            }

            foreach (bool preserve in new[] { false, true })
            foreach (bool dock in new[] { false, true })
            foreach (bool interveningPoll in new[] { false, true })
            {
                config.PreserveThumbnailPositionOnLogout = preserve;
                if (dock) config.ClientRegionAssignments["EVE"] = region.Id;
                using var character = new ProcessInfo((IntPtr)701, IntPtr.Zero, 71, "EVE - Pilot", "ExeFile");
                Replace(character);
                var characterView = manager.GetClientByPointer(character.MainWindowHandle);
                characterView.ThumbnailLocation = characterLocation;
                if (interveningPoll) Replace(null);
                using var login = new ProcessInfo((IntPtr)702, IntPtr.Zero, character.ProcessId, "EVE", "ExeFile", character.WindowSession);
                Replace(login);
                Assert.True(login.HasEnteredCharacterSession);
                Assert.Null(manager.GetClientByPointer(character.MainWindowHandle));
                var loginView = manager.GetClientByPointer(login.MainWindowHandle);
                Assert.NotSame(characterView, loginView);
                var expected = dock ? new Point(region.X, region.Y) : preserve ? characterLocation : loginLayout;
                Assert.Equal(expected, loginView.ThumbnailLocation);

                config.ClientRegionAssignments.Remove("EVE");
                // A new process can reuse the departed window handle.
                using var fresh = new ProcessInfo(login.MainWindowHandle, IntPtr.Zero, 72, "EVE", "ExeFile");
                Replace(fresh);
                Assert.False(fresh.HasEnteredCharacterSession);
                Assert.NotSame(login.WindowSession, fresh.WindowSession);
                Assert.Equal(config.LoginThumbnailLocation, manager.GetClientByPointer(fresh.MainWindowHandle).ThumbnailLocation);
                Assert.Equal(loginLayout, config.GetThumbnailLocation("EVE", "EVE", Point.Empty));
                Replace(null);
            }
        }
    }
}
