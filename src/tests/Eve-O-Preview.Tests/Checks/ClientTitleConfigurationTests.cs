using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using EveOPreview.Configuration;
using EveOPreview.Configuration.Implementation;
using EveOPreview.UI;
using Serilog;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed class ClientTitleConfigurationTests
{
    [Fact]
    public void LocalizedProfileTitlesShareLayoutsAndSettingsAcrossReloads()
    {
        using var fixture = new ProfileWorkflowTests.Fixture();
        const string saved = "EVE \u2014 Pilot-One";
        const string pilot = "EVE - Pilot-One";
        const string other = "EVE \u2013 Other";
        const string application = "Editor \u2014 Notes (123)";
        var config = fixture.Config;
        config.SetThumbnailLocation(saved, "", new(11, 22));
        config.SetThumbnailLocation(application, "", new(33, 44));
        config.EnablePerClientThumbnailLayouts = true;
        config.SetThumbnailLocation(saved, other, new(55, 66));
        config.EnableClientLayoutTracking = true;
        config.SetClientLayout(saved, new ClientLayout(-1920, 0, 1920, 1080, true));
        config.ToggleThumbnail(saved, true);
        config.SetPriorityClient(saved, true);
        config.PerClientThumbnailSizes[saved] = new(432, 234);
        config.PerClientActiveClientHighlightColor[saved] = Color.Red;
        config.ThumbnailRegions.Add(new() { Id = "r", Name = "Left" });
        config.ClientRegionAssignments[other] = "r";
        config.CycleGroups.Add(new() { Description = saved, ClientsOrder = { [4] = saved, [9] = other } });
        fixture.Storage.Save();
        string path = fixture.Storage.CurrentProfile.FullPath;
        string original = File.ReadAllText(path);
        Assert.True(fixture.Storage.Load());
        Assert.Equal(original, File.ReadAllText(path));
        Assert.Equal(new Point(11, 22), config.GetThumbnailLocation(pilot, "", default));
        Assert.Equal(new Point(33, 44), config.GetThumbnailLocation(application, "", default));
        Assert.Equal(new Point(55, 66), config.GetThumbnailLocation(pilot, "EVE - Other", default));
        Assert.Equal(-1920, config.GetClientLayout(pilot).X);
        Assert.True(config.IsThumbnailIndividuallyDisabled(pilot));
        Assert.True(config.IsPriorityClient(pilot));
        Assert.Equal(new Size(432, 234), config.GetThumbnailSize(pilot));
        Assert.Equal(Color.Red, config.PerClientActiveClientHighlightColor[pilot]);
        Assert.Equal("r", config.GetThumbnailRegion("EVE - Other").Id);
        var group = Assert.Single(config.CycleGroups);
        Assert.Equal(saved, group.Description);
        Assert.Equal(pilot, group.ClientsOrder[4]);
        Assert.Equal("EVE - Other", group.ClientsOrder[9]);
        Assert.DoesNotContain(saved, config.GetKnownClientTitles());
        fixture.Storage.Save();
        string canonical = File.ReadAllText(path);
        Assert.True(fixture.Storage.Load());
        fixture.Storage.Save();
        Assert.Equal(canonical, File.ReadAllText(path));
    }

    [Fact]
    public void DuplicateTitlesPreferCanonicalSettingsAndMergeDifferentPositions()
    {
        using var fixture = new ProfileWorkflowTests.Fixture();
        var config = fixture.Config;
        const string alias = "EVE \u2014 Pilot";
        const string pilot = "EVE - Pilot";
        config.PerClientThumbnailSizes[alias] = new(500, 250);
        config.PerClientThumbnailSizes[pilot] = new(300, 200);
        config.EnablePerClientThumbnailLayouts = true;
        config.SetThumbnailLocation("EVE - One", pilot, new(10, 10));
        config.SetThumbnailLocation("EVE \u2014 One", alias, new(20, 20));
        config.SetThumbnailLocation("EVE \u2014 Two", alias, new(30, 30));
        config.CycleGroups.Add(new() { Description = "Group", ClientsOrder = { [2] = alias, [8] = pilot } });
        config.ApplyRestrictions();
        Assert.Equal(new Size(300, 200), Assert.Single(config.PerClientThumbnailSizes).Value);
        Assert.Equal(new Point(10, 10), config.GetThumbnailLocation("EVE - One", pilot, default));
        Assert.Equal(new Point(30, 30), config.GetThumbnailLocation("EVE - Two", pilot, default));
        Assert.Equal(new KeyValuePair<int, string>(8, pilot), Assert.Single(config.CycleGroups[0].ClientsOrder));
    }

    [Fact]
    public async Task LegacyHotkeysKeepTheCharacterNameWhenMigrated()
    {
        using var fixture = new ProfileWorkflowTests.Fixture();
        await fixture.Switch(fixture.WriteProfile("Legacy", """
            {"ConfigVersion":2,"ClientHotkey":{"EVE \u2014 Pilot-One":"F2"}}
            """));
        var group = Assert.Single(fixture.Config.CycleGroups);
        Assert.Equal("ClientHk - Pilot-One", group.Description);
        Assert.Equal("EVE - Pilot-One", Assert.Single(group.ClientsOrder.Values));
    }

    [Fact]
    public void GlobalOverlayOverridesAcceptAlternateDashesAndRejectNonCharacterTitles()
    {
        using var fixture = new ProfileWorkflowTests.Fixture("""
            {"CombatLogs":{"Enabled":true,"Overlays":{
                "EVE \u2014 Pilot":{"SolarSystem":false,"FontSize":15},
                "EVE - Other":{"FontSize":17},
                "EVE \u2013 Other":{"FontSize":20}}}}
            """);
        var preferences = fixture.Preferences;
        Assert.True(preferences.CombatLogs.Enabled);
        preferences.SetCombatLogs(preferences.CombatLogs);
        using var logger = new LoggerConfiguration().CreateLogger();
        var overrides = new ApplicationPreferences(preferences.FilePath, logger).CombatLogs.Overlays;
        Assert.Equal(2, overrides.Count);
        Assert.False(overrides["EVE - Pilot"].SolarSystem);
        Assert.Equal(15, overrides["EVE - Pilot"].FontSize);
        Assert.Equal(17, overrides["EVE - Other"].FontSize);
        foreach (string invalid in new[] { "EVE", "EVE \u2014 ", "App \u2014 Pilot" })
            Assert.Throws<ArgumentException>(() => preferences.SetCombatLogs(new()
                { Overlays = new Dictionary<string, LogOverlayOptions> { [invalid] = new() } }));
    }
}
