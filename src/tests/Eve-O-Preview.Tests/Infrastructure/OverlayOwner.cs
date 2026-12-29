using System;
using Avalonia.Controls;

namespace EveOPreview.Tests.Infrastructure;

/// <summary>Real image-window stand-in for isolated Win32 overlay tests.</summary>
internal sealed class OverlayOwner : Window, IDisposable
{
    public OverlayOwner()
    {
        Width = 320;
        Height = 180;
        ShowActivated = false;
        ShowInTaskbar = false;
        Show();
    }

    public IntPtr Handle => TryGetPlatformHandle()!.Handle;
    public void Dispose() => Close();
}
