namespace MobaDesk.Controls;

public enum RdpSessionStatus
{
    Connecting,
    Connected,
    Disconnected,
    Error
}

public sealed class RdpStatusEventArgs : EventArgs
{
    public RdpStatusEventArgs(RdpSessionStatus status, string? message = null)
    {
        Status = status;
        Message = message;
    }

    public RdpSessionStatus Status { get; }

    public string? Message { get; }
}

/// <summary>Everything the RDP host needs to start a session.</summary>
public sealed record RdpConnectionOptions(
    string Host,
    int Port,
    string UserName,
    string Domain,
    string? Password,
    int DesktopWidth,
    int DesktopHeight,
    bool RedirectDrives,
    bool RedirectClipboard);
