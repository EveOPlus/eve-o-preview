using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using EveOPreview.Configuration;
using EveOPreview.Configuration.Implementation;
using EveOPreview.Configuration.Interface;
using EveOPreview.Configuration.Model;
using EveOPreview.Mediator.Handlers.Thumbnails;
using EveOPreview.Mediator.Messages;
using EveOPreview.Services.Interface;
using EveOPreview.Tests.Infrastructure;
using EveOPreview.View;
using MediatR;
using Newtonsoft.Json.Linq;
using Serilog;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed class ProfileWorkflowTests
{
    private static readonly Assembly App = typeof(ThumbnailView).Assembly;

    [Fact]
    public async Task HotkeyMethodAndTriggerSwitchSaveAndCloneWithEachProfile()
    {
        using var fixture = new Fixture();
        var native = fixture.WriteProfile("Native", """{"ConfigVersion":3,"UseWindowsHotkeys":true,"GlobalHotkeysOnRelease":true}""");
        var global = fixture.WriteProfile("Global", """{"ConfigVersion":3}""");
        await fixture.Switch(native);
        Assert.True(fixture.Config.UseWindowsHotkeys);
        Assert.True(fixture.Config.GlobalHotkeysOnRelease);
        await fixture.Switch(global);
        Assert.False(fixture.Config.UseWindowsHotkeys);
        Assert.False(fixture.Config.GlobalHotkeysOnRelease);
        fixture.Config.GlobalHotkeysOnRelease = true;
        fixture.Storage.Save();
        var saved = JObject.Parse(File.ReadAllText(global.FullPath));
        Assert.False((bool)saved["UseWindowsHotkeys"]);
        Assert.True((bool)saved["GlobalHotkeysOnRelease"]);
        await fixture.Switch(native);
        Assert.True(fixture.Config.UseWindowsHotkeys);
        await fixture.Switch(global);
        Assert.False(fixture.Config.UseWindowsHotkeys);
        Assert.True(fixture.Config.GlobalHotkeysOnRelease);
        fixture.Profiles.CloneCurrentProfile();
        var clone = fixture.Profiles.ProfileLocations.Single(p => p.FriendlyName == "Global (2)");
        await fixture.Switch(clone);
        Assert.False(fixture.Config.UseWindowsHotkeys);
        Assert.True(fixture.Config.GlobalHotkeysOnRelease);
        fixture.Config.GlobalHotkeysOnRelease = false;
        fixture.Storage.Save();
        await fixture.Switch(global);
        Assert.True(fixture.Config.GlobalHotkeysOnRelease);
    }

    [Fact]
    public async Task OldGlobalHotkeyChoicesSeedOnlyMissingProfileFields()
    {
        using var fixture = new Fixture("""{"UseWindowsHotkeys":true,"GlobalHotkeysOnRelease":true}""");
        var old = fixture.WriteProfile("Old", """{"ConfigVersion":3}""");
        var explicitGlobal = fixture.WriteProfile("Explicit", """{"ConfigVersion":3,"UseWindowsHotkeys":false,"GlobalHotkeysOnRelease":false}""");
        await fixture.Switch(old);
        Assert.True(fixture.Config.UseWindowsHotkeys);
        Assert.True(fixture.Config.GlobalHotkeysOnRelease);
        fixture.Storage.Save();
        var migrated = JObject.Parse(File.ReadAllText(old.FullPath));
        Assert.True((bool)migrated["UseWindowsHotkeys"]);
        Assert.True((bool)migrated["GlobalHotkeysOnRelease"]);
        await fixture.Switch(explicitGlobal);
        Assert.False(fixture.Config.UseWindowsHotkeys);
        Assert.False(fixture.Config.GlobalHotkeysOnRelease);
        fixture.Storage.Save();
        await fixture.Switch(old);
        Assert.True(fixture.Config.UseWindowsHotkeys);
        await fixture.Switch(explicitGlobal);
        Assert.False(fixture.Config.UseWindowsHotkeys);
        Assert.False(fixture.Config.GlobalHotkeysOnRelease);
    }

    [Fact]
    public async Task CycleSkipsArePerProfileAndSessionOnlyWhileMarkerSettingsAreSaved()
    {
        using var fixture = new Fixture();
        var first = fixture.WriteProfile("Combat", """{"ConfigVersion":3}""");
        var second = fixture.WriteProfile("Other", """{"ConfigVersion":3}""");
        await fixture.Switch(first);
        fixture.Config.SetClientCycleSkipped("EVE - Alice", true);
        fixture.Config.CycleSkipIndicatorStyle = "Pause";
        fixture.Config.CycleSkipIndicatorColor = System.Drawing.Color.Cyan;
        fixture.Storage.Save();
        var saved = JObject.Parse(File.ReadAllText(first.FullPath));
        Assert.Equal("Pause", (string)saved["CycleSkipIndicatorStyle"]);
        Assert.DoesNotContain("EVE - Alice", saved.ToString());
        await fixture.Switch(second);
        Assert.False(fixture.Config.IsClientCycleSkipped("EVE - Alice"));
        Assert.Equal("Circle with slash", fixture.Config.CycleSkipIndicatorStyle);
        Assert.Equal(System.Drawing.Color.Red.ToArgb(), fixture.Config.CycleSkipIndicatorColor.ToArgb());
        await fixture.Switch(first);
        Assert.True(fixture.Config.IsClientCycleSkipped("EVE - Alice"));
        Assert.Equal("Pause", fixture.Config.CycleSkipIndicatorStyle);
        var reloaded = Newtonsoft.Json.JsonConvert.DeserializeObject(File.ReadAllText(first.FullPath), fixture.Config.GetType()) as IThumbnailConfiguration;
        Assert.False(reloaded.IsClientCycleSkipped("EVE - Alice"));
    }

    [Fact]
    public async Task ColdStartWithInvalidDefaultProtectsOriginalAndCanSaveARecoveryCopy()
    {
        using var fixture = new Fixture();
        var original = fixture.Profiles.GetDefaultProfileLocation();
        byte[] damaged = System.Text.Encoding.UTF8.GetBytes("""{"ThumbnailSize":"invalid","RecoverableUserData":true}""");
        File.WriteAllBytes(original.FullPath, damaged);
        await fixture.Switch(original);
        Assert.False(fixture.Storage.Load());
        Assert.True(fixture.Storage.CurrentProfile.LoadFailed);
        fixture.Config.ShowThumbnailFrames = true;
        Assert.Throws<InvalidOperationException>(() => fixture.Storage.Save());
        fixture.Profiles.CloneCurrentProfile();
        Assert.Equal(damaged, File.ReadAllBytes(original.FullPath));
        var copy = fixture.Profiles.ProfileLocations.Single(p => p.FriendlyName == "Default (2)");
        await fixture.Switch(copy);
        Assert.False(fixture.Storage.CurrentProfile.LoadFailed);
        Assert.True(fixture.Config.ShowThumbnailFrames);
        fixture.Storage.Save();
        Assert.Equal(damaged, File.ReadAllBytes(original.FullPath));

        File.WriteAllText(original.FullPath, "{}");
        await fixture.Switch(original);
        Assert.False(fixture.Storage.CurrentProfile.LoadFailed);
        Assert.False(fixture.Config.ShowThumbnailFrames);
        fixture.Storage.Save();
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"ToggleHideActiveClientsHotkey\":null,\"MinimizeAllClientsHotkey\":null}")]
    public async Task MissingGlobalShortcutsReleaseBothPriorBindings(string json)
    {
        using var fixture = new Fixture();
        var bound = fixture.WriteProfile("Bound", """{"ToggleHideActiveClientsHotkey":"F8","MinimizeAllClientsHotkey":"F9"}""");
        var unbound = fixture.WriteProfile("Unbound", json);
        await fixture.Switch(bound);
        Assert.Equal(Input.ShortcutKeys.F8, fixture.Config.ToggleHideActiveClientsHotkeyParsed);
        Assert.Equal(Input.ShortcutKeys.F9, fixture.Config.MinimizeAllClientsHotkeyParsed);
        await fixture.Switch(unbound);
        Assert.Equal(Input.ShortcutKeys.None, fixture.Config.ToggleHideActiveClientsHotkeyParsed);
        Assert.Equal(Input.ShortcutKeys.None, fixture.Config.MinimizeAllClientsHotkeyParsed);
        fixture.Storage.Save();
        var saved = JObject.Parse(File.ReadAllText(unbound.FullPath));
        Assert.Equal("", (string)saved["ToggleHideActiveClientsHotkey"]);
        Assert.Equal("", (string)saved["MinimizeAllClientsHotkey"]);
    }

    [Fact]
    public async Task ProfileAccentRoundTripsInTheExistingProfileFileAndResetsBetweenProfiles()
    {
        using var fixture = new Fixture();
        var colored = fixture.WriteProfile("Colored", """{"ConfigVersion":3,"UiAccentColor":"#6D9FFF","MinimizeToTray":true}""");
        var original = fixture.WriteProfile("Original", """{"ConfigVersion":3}""");
        var invalid = fixture.WriteProfile("Invalid color", """{"ConfigVersion":3,"UiAccentColor":"#GGGGGG"}""");

        await fixture.Switch(colored);
        Assert.Equal("#6D9FFF", fixture.Config.UiAccentColor);
        fixture.Config.UiAccentColor = "#AABBCC";
        fixture.Storage.Save();
        var saved = JObject.Parse(File.ReadAllText(colored.FullPath));
        Assert.Equal("#AABBCC", (string)saved["UiAccentColor"]);
        Assert.True((bool)saved["MinimizeToTray"]);

        await fixture.Switch(original);
        Assert.Equal("", fixture.Config.UiAccentColor);
        await fixture.Switch(invalid);
        Assert.Equal("", fixture.Config.UiAccentColor);
        await fixture.Switch(colored);
        Assert.Equal("#AABBCC", fixture.Config.UiAccentColor);
    }

    [Fact]
    public async Task SwitchingProfilesResetsOmittedFieldsAndRejectsPartialLoads()
    {
        using var fixture = new Fixture();
        var first = fixture.WriteProfile("First", """
            {"ConfigVersion":3,"MinimizeToTray":true,"ShowThumbnailFrames":true,
             "FpsLimiterSettings":{"IsEnabled":true,"FpsFocused":88},
             "TitleFontSettings":{"Name":"Arial","Size":26},
             "FlatLayout":{"EVE - A":"111, 222"},"DisableThumbnail":{"EVE - A":true}}
            """);
        var second = fixture.WriteProfile("Second", """
            {"ConfigVersion":3,"AudioMuteSettings":null,"CycleGroups":[null],
             "FpsLimiterSettings":{"FpsBackground":-3,"FpsFocused":9999}}
            """);
        await fixture.Switch(first);
        Assert.True(fixture.Config.MinimizeToTray);
        Assert.Equal(255, fixture.Config.TitleFontSettings.ForeColor.A);
        Assert.Equal(3, fixture.Config.TitleFontSettings.OutlineWidth);
        Assert.True(fixture.Config.IsThumbnailDisabled("EVE - A"));
        await fixture.Switch(second);
        Assert.True(fixture.Config.MinimizeToTray);
        Assert.False(fixture.Config.ShowThumbnailFrames);
        Assert.False(fixture.Config.IsThumbnailDisabled("EVE - A"));
        Assert.False(fixture.Config.FpsLimiterSettings.IsEnabled);
        Assert.Equal(1000, fixture.Config.FpsLimiterSettings.FpsFocused);
        Assert.Equal(0, fixture.Config.FpsLimiterSettings.FpsBackground);
        Assert.Equal(14.25f, fixture.Config.TitleFontSettings.Size);
        Assert.Empty(fixture.Config.CycleGroups);
        var broken = fixture.WriteProfile("Broken", """{"MinimizeToTray":true,"ThumbnailSize":"invalid"}""");
        await fixture.Switch(broken);
        Assert.Same(second, fixture.Storage.CurrentProfile);
        Assert.True(fixture.Config.MinimizeToTray);
        fixture.Storage.Save();
        Assert.True((bool)JObject.Parse(File.ReadAllText(second.FullPath))["MinimizeToTray"]);
        Assert.Contains("invalid", File.ReadAllText(broken.FullPath));
        var explicitOff = fixture.WriteProfile("Tray disabled", """{"MinimizeToTray":false}""");
        await fixture.Switch(explicitOff);
        Assert.False(fixture.Config.MinimizeToTray);
        fixture.Storage.Save();
        Assert.False((bool)JObject.Parse(File.ReadAllText(explicitOff.FullPath))["MinimizeToTray"]);
        await fixture.Switch(fixture.Profiles.GetDefaultProfileLocation());
        Assert.Equal(144, fixture.Config.FpsLimiterSettings.FpsFocused);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task LegacyCycleMigrationPreservesClientsAcrossSaveAndReload(int version)
    {
        using var fixture = new Fixture();
        string json = version == 1 ? """
            {"ConfigVersion":1,"CycleGroup1ForwardHotkeys":["F1"],
             "CycleGroup1ClientsOrder":{"EVE - A":2,"EVE - B":1,"EVE - C":1},
             "ClientHotkey":{"EVE - D":"F2","EVE - E":"F2"}}
            """ : """
            {"ConfigVersion":2,"ClientHotkey":{"EVE - D":"F2","EVE - E":"F2"}}
            """;
        await fixture.Switch(fixture.WriteProfile("Legacy", json));
        Assert.Equal(3, fixture.Config.ConfigVersion);
        var hotkeyGroup = Assert.Single(fixture.Config.CycleGroups, g => g.ForwardHotkeys.Contains("F2"));
        Assert.Equal(new[] { "EVE - D", "EVE - E" }, hotkeyGroup.ClientsOrder.Values);
        if (version == 1) Assert.Equal(new[] { "EVE - B", "EVE - C", "EVE - A" }, fixture.Config.CycleGroups[0].ClientsOrder.Values);
        fixture.Storage.Save();
        string saved = File.ReadAllText(fixture.Storage.CurrentProfile.FullPath);
        fixture.Storage.Load();
        fixture.Storage.Save();
        Assert.Equal(saved, File.ReadAllText(fixture.Storage.CurrentProfile.FullPath));
    }

    [Fact]
    public async Task MissingDefaultAndRenamedProfilesRemainUsableAfterRestart()
    {
        using var fixture = new Fixture();
        Assert.NotNull(fixture.Profiles.GetDefaultProfileLocation());
        Assert.Contains(fixture.Profiles.ProfileLocations, p => p.FriendlyName == "Existing");
        fixture.Profiles.RenameCurrentProfile(new RenameCurrentProfile("No longer default"));
        Assert.True(Directory.Exists(Path.Combine(fixture.Root, "Default")));
        fixture.Profiles.CloneCurrentProfile();
        Assert.Contains(fixture.Profiles.ProfileLocations, p => p.FriendlyName == "Default (2)");
        await fixture.Switch(fixture.WriteProfile("Named", "{\"MinimizeToTray\":true}"));
        foreach (string invalid in new[] { "", "..", "CON", "AUX.txt", "COM1", "../escape" })
            fixture.Profiles.RenameCurrentProfile(new RenameCurrentProfile(invalid));
        Assert.Equal("Named", fixture.Storage.CurrentProfile.FriendlyName);
        fixture.Profiles.RenameCurrentProfile(new RenameCurrentProfile("Renamed"));
        fixture.Config.HideActiveClientThumbnail = true;
        fixture.Storage.Save();
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "Named")));
        Assert.Contains(fixture.Profiles.ProfileLocations, p => p.FriendlyName == "Renamed");
        fixture.Profiles.RefreshProfileLocations();
        await fixture.Switch(fixture.Profiles.ProfileLocations.Single(p => p.FriendlyName == "Renamed"));
        Assert.True(fixture.Config.HideActiveClientThumbnail);
        Assert.True(fixture.Config.MinimizeToTray);
    }

    internal sealed class Fixture : IDisposable
    {
        public readonly string Root = Path.Combine(Path.GetTempPath(), "eveo-profile-" + Guid.NewGuid());
        public readonly IThumbnailConfiguration Config;
        public readonly ProfileManager Profiles;
        public readonly IConfigurationStorage Storage;
        private readonly Serilog.Core.Logger _logger = new LoggerConfiguration().CreateLogger();
        private readonly ChangeSelectedProfileHandler _switch;

        public Fixture(string legacyPreferences = "{}") : this(
            (IThumbnailConfiguration)Activator.CreateInstance(App.GetType("EveOPreview.Configuration.Implementation.ThumbnailConfiguration")), legacyPreferences) { }

        public Fixture(IThumbnailConfiguration config, string legacyPreferences = "{}")
        {
            Config = config;
            WriteProfile("Existing", "{}");
            string preferencesPath = Path.Combine(Root, "global-settings.json");
            File.WriteAllText(preferencesPath, legacyPreferences);
            var preferences = new ApplicationPreferences(preferencesPath, _logger);
            var refresh = (IRequestHandler<RefreshHotkeys>)Activator.CreateInstance(App.GetType("EveOPreview.Mediator.Handlers.Configuration.RefreshHotkeysHandler"), Config, _logger, Stub.Create<IGlobalEvents>());
            var mediator = Stub.Create<IMediator>((method, args) =>
            {
                if (args.Length > 0 && args[0] is GetCurrentProfileLocation) return Task.FromResult(Storage?.CurrentProfile ?? Profiles.GetDefaultProfileLocation());
                if (args.Length > 0 && args[0] is RefreshHotkeys request) return refresh.Handle(request, CancellationToken.None);
                if (args.Length > 0 && args[0] is SaveConfiguration save)
                    return new EveOPreview.Mediator.Handlers.Configuration.SaveConfigurationHandler(Storage, Config, _logger).Handle(save, CancellationToken.None);
                return Stub.Default(method.ReturnType);
            });
            Profiles = (ProfileManager)Activator.CreateInstance(typeof(ProfileManager), BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { _logger, mediator, Root }, null);
            Storage = (IConfigurationStorage)Activator.CreateInstance(App.GetType("EveOPreview.Configuration.Implementation.ConfigurationStorage"), Stub.Create<IAppConfig>(), Config, mediator, Profiles, _logger, Stub.Create<IGlobalEvents>(), preferences);
            _switch = new ChangeSelectedProfileHandler(Storage, mediator, _logger);
        }

        public ProfileLocation WriteProfile(string name, string json)
        {
            string dir = Path.Combine(Root, name);
            Directory.CreateDirectory(dir);
            var location = new ProfileLocation { FriendlyName = name, FolderPath = dir, FullPath = Path.Combine(dir, "EVE-O Preview.json") };
            File.WriteAllText(location.FullPath, json);
            return location;
        }

        public Task Switch(ProfileLocation location) => _switch.Handle(new ChangeSelectedProfile(location), CancellationToken.None);
        public void Dispose() { Directory.Delete(Root, true); _logger.Dispose(); }
    }
}
