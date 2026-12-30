using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia.Controls.ApplicationLifetimes;
using Autofac;
using Avalonia;
using Avalonia.VisualTree;
using EveOPreview.Configuration.Implementation;
using EveOPreview.Configuration.Interface;
using EveOPreview.Tests.Infrastructure;
using EveOPreview.UI;
using EveOPreview.View;
using EveOPreview.Input;
using MediatR;
using Serilog;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed class WorkspaceCompositionTests(ITestOutputHelper output)
{
    [Fact]
    public Task ProductionContainerConstructsWorkspaceWithRealConfiguration() =>
        PrivateDesktopRunner.RunAsync("workspace-composition", output);

    internal static void CheckComposition()
    {
        TestAvalonia.Initialize();
        using var logger = new LoggerConfiguration().CreateLogger();
        using var context = new ClassicDesktopStyleApplicationLifetime();
        var root = Path.Combine(Path.GetTempPath(), "EveOPreviewComposition-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var program = typeof(WorkspaceWindow).Assembly.GetType("EveOPreview.Program");
            var factory = program.GetMethod("CreateApplicationContainerBuilder", BindingFlags.NonPublic | BindingFlags.Static);
            var builder = (ContainerBuilder)factory.Invoke(null, [logger, Stub.Create<IGlobalPointerInput>(), context]);
            builder.Register(ctx => (IProfileManager)Activator.CreateInstance(typeof(ProfileManager),
                BindingFlags.Instance | BindingFlags.NonPublic, null,
                [logger, ctx.Resolve<IMediator>(), Path.Combine(root, "Profiles")], null))
                .As<IProfileManager>().SingleInstance();
            builder.RegisterInstance(Stub.Create<IWorkspacePortraitProvider>((_, _) => Task.FromResult<byte[]>(null)))
                .As<IWorkspacePortraitProvider>();
            using var container = builder.Build();
            Assert.IsType<WindowsWorkspacePreviewCapture>(container.Resolve<IWorkspacePreviewCapture>());
            Assert.IsType<EveOPreview.Services.Implementation.CharacterPortraitCache>(container.Resolve<EveOPreview.Services.Implementation.CharacterPortraitCache>());
            Assert.Same(container.Resolve<EveOPreview.Services.Implementation.CharacterIdentityCache>(), container.Resolve<IWorkspaceCharacterProvider>());
            var esi = container.Resolve<IWorkspaceEsi>();
            Assert.Same(esi, container.Resolve<IWorkspaceEsi>());
            var permissions = esi.Read();
            Assert.Empty(permissions.Characters);
            Assert.Null(permissions.PreferredScopes);
            Assert.Equal(75, permissions.AvailableScopes.Count);
            Assert.Equal(30, permissions.RecommendedScopes.Count);
            Assert.False(File.Exists(Path.Combine(root, "Esi.sqlite")));
            Assert.NotNull(container.Resolve<EveOPreview.Services.IProcessMonitor>());
            using var view = Assert.IsType<WorkspaceWindow>(container.Resolve<IMainFormView>());
            Assert.Equal("Default", view.Backend.Read().ProfileName);
            Assert.NotNull(view.Backend.Read().Settings);
            view.ShowActivated = false;
            view.Show();
            view.Workspace.Navigate("Characters");
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Contains(view.Workspace.GetVisualDescendants(), control => control is EsiView);
            Assert.False(esi.Read().Connecting);
            Console.WriteLine("PASS: production Autofac registrations resolve the real workspace and configuration without running native services.");
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
