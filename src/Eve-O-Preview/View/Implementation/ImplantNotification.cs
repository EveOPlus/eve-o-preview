using System;
using System.Runtime.InteropServices;
using EveOPreview.UI;

namespace EveOPreview.View;

internal static class ImplantNotification
{
    private const uint NimModify = 1, NifInfo = 0x10, NiifWarning = 2, NiifRespectQuietTime = 0x80;
    // DesktopValidation checks the existing Avalonia tray icon with this window and ID.
    private const uint TrayIconId = 1;

    internal static bool Show(nint messageWindow, string language, string character, bool training, string[] specialSets)
    {
        if (messageWindow == 0 || string.IsNullOrWhiteSpace(character) || (!training && specialSets.Length == 0))
            return false;
        var data = Create(messageWindow, language, character, training, specialSets);
        // Let the shell queue simultaneous undocks and apply the user's notification preferences.
        return Shell_NotifyIconW(NimModify, ref data);
    }

    internal static NotifyIconData Create(nint messageWindow, string language, string character, bool training, string[] specialSets)
    {
        var text = new WorkspaceLocalization(language);
        string body = training ? text.Get("Training implants detected on undock") : "";
        if (specialSets.Length > 0)
        {
            if (training) body += Environment.NewLine;
            body += text.Get("Special implants detected on undock") + " (" + string.Join(", ", specialSets) + ")";
        }
        return new NotifyIconData
        {
            Size = (uint)Marshal.SizeOf<NotifyIconData>(),
            Window = messageWindow,
            Id = TrayIconId,
            Flags = NifInfo,
            Tip = "",
            Title = Limit($"{character} · Eve-O Preview Plus", 63),
            Info = Limit(body, 255),
            InfoFlags = NiifWarning | NiifRespectQuietTime
        };
    }

    private static string Limit(string value, int max)
    {
        if (value.Length <= max) return value;
        int end = char.IsHighSurrogate(value[max - 2]) ? max - 2 : max - 1;
        return value[..end] + "…";
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct NotifyIconData
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, CallbackMessage;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint TimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title;
        public uint InfoFlags;
        public Guid GuidItem;
        public nint BalloonIcon;
    }

    [DllImport("shell32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(uint message, ref NotifyIconData data);
}
