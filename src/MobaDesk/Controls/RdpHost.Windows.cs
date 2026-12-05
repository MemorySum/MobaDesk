#if WINDOWS
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using MobaDesk.Services;
using System.Runtime.InteropServices;
using WinAxHost = System.Windows.Forms.AxHost;
using WinPanel = System.Windows.Forms.Panel;

namespace MobaDesk.Controls;

/// <summary>
/// Embeds the Microsoft RDP ActiveX client (mstscax.dll) in a tab. The ActiveX control is
/// hosted inside a WinForms panel, which Avalonia reparents through NativeControlHost.
/// </summary>
public sealed class RdpHost : NativeControlHost
{
    // Microsoft RDP Client Control, version 11 (non-scriptable, safe for desktop hosting).
    private const string RdpClientClsid = "A0C63C30-F08D-4AB4-907C-34905D770C7D";

    private static bool _classAvailabilityChecked;
    private static bool _classAvailable;

    private readonly WinPanel _container;
    private readonly AxRdpClient _ax;
    private readonly DispatcherTimer _statusTimer;
    private readonly DispatcherTimer _durationTimer;
    private object? _rdp;
    private bool _disposed;
    private bool _wasConnected;
    private bool _geometryLogged;
    private DateTime _connectedAt;
    private DateTime _connectStartedAt;

    public RdpHost()
    {
        _container = new WinPanel { Visible = true };

        _ax = new AxRdpClient();
        _ax.BeginInit();
        _container.Controls.Add(_ax);
        _ax.Dock = System.Windows.Forms.DockStyle.Fill;
        _ax.EndInit();

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _statusTimer.Tick += (_, _) => PollStatus();
        _durationTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _durationTimer.Tick += (_, _) => RaiseStatus(CurrentStatus, BuildStatusText(), log: false);
    }

    public static bool IsSupported
    {
        get
        {
            if (!_classAvailabilityChecked)
            {
                _classAvailabilityChecked = true;
                _classAvailable = CheckClassRegistered();
            }

            return _classAvailable;
        }
    }

    public event EventHandler<RdpStatusEventArgs>? StatusChanged;

    public event EventHandler? FullScreenChanged;

    public RdpSessionStatus CurrentStatus { get; private set; } = RdpSessionStatus.Disconnected;

    public bool IsConnected { get; private set; }

    public bool IsFullScreen { get; private set; }

    public void Connect(RdpConnectionOptions options)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _container.CreateControl();
            dynamic rdp = _ax.Rdp;
            _rdp = rdp;

            TrySet(() => rdp.Server = options.Host);
            TrySet(() => rdp.AdvancedSettings2.RDPPort = options.Port);
            TrySet(() => rdp.UserName = options.UserName);
            TrySet(() => rdp.Domain = options.Domain);
            TrySet(() => rdp.DesktopWidth = options.DesktopWidth);
            TrySet(() => rdp.DesktopHeight = options.DesktopHeight);
            TrySet(() => rdp.ColorDepth = 32);
            TrySet(() => rdp.FullScreen = false);
            TrySet(() => rdp.AdvancedSettings2.RedirectDrives = options.RedirectDrives);
            TrySet(() => rdp.AdvancedSettings2.RedirectClipboard = options.RedirectClipboard);
            TrySet(() => rdp.AdvancedSettings2.EnableCredSspSupport = true);
            TrySet(() => rdp.AdvancedSettings2.AuthenticationLevel = 2);
            // Scale the remote desktop to the tab instead of showing scrollbars.
            TrySet(() => rdp.AdvancedSettings2.SmartSizing = true);

            if (!string.IsNullOrEmpty(options.Password))
            {
                try
                {
                    ((IMsTscNonScriptable)(object)rdp).put_ClearTextPassword(options.Password);
                }
                catch (Exception ex)
                {
                    Log.Warn($"RDP password injection failed; the client will prompt: {ex.Message}");
                }
            }

            Log.Info($"RDP connecting to {options.Host}:{options.Port} (user={options.UserName})");
            IsConnected = false;
            _wasConnected = false;
            _connectStartedAt = DateTime.UtcNow;
            IsFullScreen = false;
            CurrentStatus = RdpSessionStatus.Connecting;
            RaiseStatus(CurrentStatus, Localization.T("Rdp.Status.Connecting"));
            rdp.Connect();
            _statusTimer.Start();
        }
        catch (Exception ex)
        {
            Log.Error("Failed to start embedded RDP session", ex);
            CurrentStatus = RdpSessionStatus.Error;
            RaiseStatus(CurrentStatus, ex.Message);
        }
    }

    public void Disconnect()
    {
        _statusTimer.Stop();
        _durationTimer.Stop();
        try
        {
            if (_rdp is not null)
            {
                ((dynamic)_rdp).Disconnect();
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"RDP disconnect failed: {ex.Message}");
        }

        IsConnected = false;
        IsFullScreen = false;
        CurrentStatus = RdpSessionStatus.Disconnected;
        RaiseStatus(CurrentStatus, Localization.T("Rdp.Status.Disconnected"));
        FullScreenChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ToggleFullScreen()
    {
        if (_rdp is null || !IsConnected)
        {
            return;
        }

        try
        {
            dynamic rdp = _rdp;
            rdp.FullScreen = !Convert.ToBoolean(rdp.FullScreen);
            IsFullScreen = Convert.ToBoolean(rdp.FullScreen);
            FullScreenChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            Log.Warn($"RDP fullscreen toggle failed: {ex.Message}");
        }
    }

    public void Close()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _statusTimer.Stop();
        _durationTimer.Stop();
        try
        {
            if (_rdp is not null)
            {
                ((dynamic)_rdp).Disconnect();
            }
        }
        catch
        {
            // The control may already be torn down.
        }

        _rdp = null;
    }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        _container.CreateControl();
        Log.Info($"RDP surface ready (container={_container.Handle}, control={_ax.Handle})");
        return new PlatformHandle(_container.Handle, "HWND");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        Close();
        try
        {
            _ax.Dispose();
        }
        catch (Exception ex)
        {
            Log.Warn($"Failed to dispose the RDP control: {ex.Message}");
        }

        try
        {
            _container.Dispose();
        }
        catch
        {
            // ignored
        }

        base.DestroyNativeControlCore(control);
    }

    private void PollStatus()
    {
        if (_disposed || _rdp is null)
        {
            return;
        }

        try
        {
            dynamic rdp = _rdp;
            if (!_geometryLogged && Bounds.Width > 0)
            {
                _geometryLogged = true;
                Log.Info($"RDP geometry host={Bounds.Width:0}x{Bounds.Height:0} ax={_ax.Width}x{_ax.Height}");
            }

            // IMsTscAx.Connected: 0 = not connected, 1 = connected, 2 = establishing.
            var state = Convert.ToInt32(rdp.Connected);
            var connected = state == 1;
            var fullScreen = safeFullScreen(rdp);

            if (connected && !IsConnected)
            {
                IsConnected = true;
                _wasConnected = true;
                _connectedAt = DateTime.UtcNow;
                CurrentStatus = RdpSessionStatus.Connected;
                RaiseStatus(CurrentStatus, BuildStatusText());
                _durationTimer.Start();
            }
            else if (!connected && IsConnected)
            {
                IsConnected = false;
                _durationTimer.Stop();
                CurrentStatus = RdpSessionStatus.Disconnected;
                RaiseStatus(CurrentStatus, Localization.T("Rdp.Status.Disconnected"));
            }
            else if (state == 0 &&
                     CurrentStatus == RdpSessionStatus.Connecting &&
                     DateTime.UtcNow - _connectStartedAt > TimeSpan.FromSeconds(3))
            {
                // The control reports 0 instead of 2 once the attempt has failed.
                CurrentStatus = _wasConnected
                    ? RdpSessionStatus.Disconnected
                    : RdpSessionStatus.Error;
                RaiseStatus(CurrentStatus, Localization.T(
                    _wasConnected ? "Rdp.Status.Disconnected" : "Rdp.Status.ConnectFailed"));
            }

            if (fullScreen != IsFullScreen)
            {
                IsFullScreen = fullScreen;
                FullScreenChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"RDP status poll failed: {ex.Message}");
        }

        static bool safeFullScreen(object target)
        {
            try
            {
                dynamic rdp = target;
                return Convert.ToBoolean(rdp.FullScreen);
            }
            catch
            {
                return false;
            }
        }
    }

    private string BuildStatusText()
    {
        if (!IsConnected)
        {
            return Localization.T("Rdp.Status.Disconnected");
        }

        var duration = DateTime.UtcNow - _connectedAt;
        return duration.TotalHours >= 1
            ? $"{Localization.T("Rdp.Status.Connected")} · {(int)duration.TotalHours:00}:{duration.Minutes:00}:{duration.Seconds:00}"
            : $"{Localization.T("Rdp.Status.Connected")} · {duration.Minutes:00}:{duration.Seconds:00}";
    }

    private void RaiseStatus(RdpSessionStatus status, string? message, bool log = true)
    {
        if (log)
        {
            Log.Info($"RDP status {status}: {message}");
        }

        StatusChanged?.Invoke(this, new RdpStatusEventArgs(status, message));
    }

    private static bool CheckClassRegistered()
    {
        try
        {
            // Activating once here lets RdpView choose the fallback instead of crashing later.
            using var probe = new AxRdpClient();
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"RDP ActiveX control unavailable: {ex.Message}");
            return false;
        }
    }

    private static void TrySet(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Log.Warn($"RDP option not applied: {ex.Message}");
        }
    }

    [ComImport]
    [Guid("C1E6743A-41C1-4A74-832A-0DD06C1C7A0E")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMsTscNonScriptable
    {
        [DispId(1)]
        void put_ClearTextPassword([MarshalAs(UnmanagedType.BStr)] string password);

        [DispId(2)]
        void put_PortablePassword([MarshalAs(UnmanagedType.BStr)] string password);

        [DispId(3)]
        void put_BinaryPassword([MarshalAs(UnmanagedType.BStr)] string password);

        [DispId(4)]
        void get_PortableSalt([MarshalAs(UnmanagedType.BStr)] out string salt);

        [DispId(5)]
        void get_BinarySalt([MarshalAs(UnmanagedType.BStr)] out string salt);

        [DispId(6)]
        void ResetPassword();
    }

    private sealed class AxRdpClient : WinAxHost
    {
        public AxRdpClient() : base(RdpClientClsid)
        {
        }

        public object Rdp => GetOcx()!;
    }
}
#endif
