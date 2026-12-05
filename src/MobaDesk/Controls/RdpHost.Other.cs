#if !WINDOWS
using Avalonia.Controls;

namespace MobaDesk.Controls;

/// <summary>
/// Placeholder for platforms without an embeddable RDP client. RdpView falls back to
/// launching the platform client instead (FreeRDP on Linux, Microsoft Remote Desktop on macOS).
/// </summary>
public sealed class RdpHost : Control
{
    public static bool IsSupported => false;

    public event EventHandler<RdpStatusEventArgs>? StatusChanged;

    public event EventHandler? FullScreenChanged;

    public RdpSessionStatus CurrentStatus { get; private set; } = RdpSessionStatus.Disconnected;

    public bool IsConnected => false;

    public bool IsFullScreen => false;

    public void Connect(RdpConnectionOptions options) =>
        StatusChanged?.Invoke(this, new RdpStatusEventArgs(
            RdpSessionStatus.Error, "Embedded RDP is not available on this platform."));

    public void Disconnect()
    {
    }

    public void ToggleFullScreen() => FullScreenChanged?.Invoke(this, EventArgs.Empty);

    public void Close()
    {
    }
}
#endif
