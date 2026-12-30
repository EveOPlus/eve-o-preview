using System;
using EveOPreview.UI;
using EveOPreview.View;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed class ImplantNotificationTests
{
    [Fact]
    public void CombinesBothWarningsOnTheExistingTrayIconInEveryLanguage()
    {
        foreach (var language in WorkspaceLocalization.Languages)
        {
            var text = new WorkspaceLocalization(language.Code);
            var data = ImplantNotification.Create(456, language.Code, "Pilot One", true, ["Amulet", "Snake"]);
            Assert.Equal(IntPtr.Size == 8 ? 976u : 956u, data.Size);
            Assert.Equal((nint)456, data.Window);
            Assert.Equal(1u, data.Id);
            Assert.Equal(0x10u, data.Flags); // NIF_INFO alone permits queueing and leaves the icon intact.
            Assert.Equal(0x82u, data.InfoFlags); // NIIF_WARNING | NIIF_RESPECT_QUIET_TIME
            Assert.Contains("Pilot One", data.Title);
            Assert.Equal(text.Get("Training implants detected on undock") + Environment.NewLine +
                text.Get("Special implants detected on undock") + " (Amulet, Snake)", data.Info);
        }
    }

    [Fact]
    public void OnlyRequestedWarningsAppearAndInvalidRequestsNeverReachTheShell()
    {
        Assert.False(ImplantNotification.Show(0, "en", "Pilot", true, []));
        Assert.False(ImplantNotification.Show(456, "en", "Pilot", false, []));
        Assert.Equal("Training implants detected on undock",
            ImplantNotification.Create(456, "en", "Pilot", true, []).Info);
        Assert.Equal("Special implants detected on undock (Crystal)",
            ImplantNotification.Create(456, "en", "Pilot", false, ["Crystal"]).Info);
    }

    [Fact]
    public void NativeUnicodeBuffersHaveRoomForTerminatorsAndWholeCharacters()
    {
        string pilot = new string('x', 61) + "🚀 Pilot";
        var data = ImplantNotification.Create(456, "en", pilot, true, [new string('y', 280)]);
        Assert.Equal(new string('x', 61) + "…", data.Title);
        Assert.Equal(255, data.Info.Length);
        Assert.EndsWith("…", data.Info);
    }
}
