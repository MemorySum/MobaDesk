using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using FluentIcons.Common;
using MobaDesk.Controls;
using MobaDesk.Models;
using MobaDesk.Services;
using MobaDesk.Ui;

namespace MobaDesk.Views;

public sealed partial class RdpView : UserControl, IDisposable
{
    private static readonly IBrush SuccessBrush = Brush.Parse("#34D399");
    private static readonly IBrush DangerBrush = Brush.Parse("#F87171");
    private static readonly IBrush WarningBrush = Brush.Parse("#FBBF24");
    private static readonly IBrush MutedBrush = Brush.Parse("#94A3B8");

    private readonly ConnectionProfile _profile;
    private bool _started;
    private bool _disposed;

    public RdpView(ConnectionProfile profile)
    {
        InitializeComponent();
        _profile = profile;

        Loc.Register(this);
        Localization.LanguageChanged += OnLanguageChanged;
        SessionHost.StatusChanged += OnSessionStatusChanged;
        SessionHost.FullScreenChanged += OnFullScreenChanged;
        Unloaded += OnUnloaded;

        SessionHost.IsVisible = RdpHost.IsSupported;
        FullScreenButton.IsVisible = RdpHost.IsSupported;
        DisconnectButton.IsEnabled = false;
        FullScreenButton.IsEnabled = false;

        ClientNameText.Text = RdpHost.IsSupported ? "Windows RDP ActiveX" : RdpLauncher.ClientName;
        if (!RdpHost.IsSupported)
        {
            ExternalButton.IsVisible = true;
            FallbackPanel.IsVisible = true;
            FallbackTitle.Text = Localization.T("Rdp.EmbeddedUnsupported");
            FallbackText.Text = Localization.T("Rdp.EmbeddedUnsupportedHint");
        }

        Populate();
        SetStatus(RdpSessionStatus.Disconnected, Localization.T("Rdp.Status.Disconnected"));
        Loaded += OnLoaded;
        UpdateFullScreenChrome();
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        if (_started)
        {
            return;
        }

        _started = true;
        if (!RdpHost.IsSupported)
        {
            return;
        }

        // Let the native host finish its first layout before activating the ActiveX control.
        Dispatcher.UIThread.Post(StartSession, DispatcherPriority.Background);
    }

    private void OnUnloaded(object? sender, RoutedEventArgs e) => CloseSession();

    private void StartSession()
    {
        if (_disposed)
        {
            return;
        }

        if (!ApplyToProfile(out var password))
        {
            SettingsPanel.IsVisible = true;
            return;
        }

        var rdp = _profile.Rdp ?? new RdpSettings();
        SetStatus(RdpSessionStatus.Connecting, Localization.T("Rdp.Status.Connecting"));
        SessionHost.Connect(new RdpConnectionOptions(
            _profile.Host,
            _profile.Port,
            _profile.Username,
            rdp.Domain,
            password,
            rdp.Width,
            rdp.Height,
            rdp.RedirectDrives,
            rdp.RedirectClipboard));
    }

    private void OnSessionStatusChanged(object? sender, RdpStatusEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        SetStatus(e.Status, e.Message ?? string.Empty);
        if (e.Status == RdpSessionStatus.Error && !string.IsNullOrEmpty(e.Message))
        {
            StatusInfoBar.Severity = InfoBarSeverity.Error;
            StatusInfoBar.Message = e.Message;
            StatusInfoBar.IsOpen = true;
            // Offer the platform client as a fallback when the embedded control cannot connect.
            ExternalButton.IsVisible = true;
        }
        else if (e.Status == RdpSessionStatus.Connected)
        {
            StatusInfoBar.IsOpen = false;
            if (RdpHost.IsSupported)
            {
                ExternalButton.IsVisible = false;
            }
        }
    }

    private void SetStatus(RdpSessionStatus status, string message)
    {
        StatusText.Text = message;
        StatusText.Foreground = status switch
        {
            RdpSessionStatus.Connected => SuccessBrush,
            RdpSessionStatus.Connecting => WarningBrush,
            RdpSessionStatus.Error => DangerBrush,
            _ => MutedBrush
        };

        var active = status is RdpSessionStatus.Connected or RdpSessionStatus.Connecting;
        DisconnectButton.IsEnabled = status == RdpSessionStatus.Connected;
        ReconnectButton.IsEnabled = status != RdpSessionStatus.Connecting;
        FullScreenButton.IsEnabled = status == RdpSessionStatus.Connected;
        if (status != RdpSessionStatus.Connected)
        {
            FullScreenIcon.Symbol = Symbol.FullScreenMaximize;
        }
    }

    private void OnFullScreenChanged(object? sender, EventArgs e) => UpdateFullScreenChrome();

    private void UpdateFullScreenChrome()
    {
        var fullScreen = SessionHost.IsFullScreen;
        FullScreenIcon.Symbol = fullScreen ? Symbol.FullScreenMinimize : Symbol.FullScreenMaximize;
        ToolTip.SetTip(FullScreenButton,
            Localization.T(fullScreen ? "Rdp.Toolbar.ExitFullScreen" : "Rdp.Toolbar.FullScreen"));
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        Loc.ApplyTree(this);
        UpdateFullScreenChrome();
        UpdatePasswordPlaceholder();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Localization.LanguageChanged -= OnLanguageChanged;
        SessionHost.StatusChanged -= OnSessionStatusChanged;
        SessionHost.FullScreenChanged -= OnFullScreenChanged;
        SessionHost.Close();
    }

    private void CloseSession()
    {
        if (_started)
        {
            SessionHost.Close();
        }
    }

    private void Populate()
    {
        var rdp = _profile.Rdp ?? new RdpSettings();
        HostBox.Text = _profile.Host;
        PortBox.Value = _profile.Port <= 0 ? 3389 : _profile.Port;
        UserBox.Text = _profile.Username;
        DomainBox.Text = rdp.Domain;
        WidthBox.Value = rdp.Width;
        HeightBox.Value = rdp.Height;
        DrivesCheck.IsChecked = rdp.RedirectDrives;
        ClipboardCheck.IsChecked = rdp.RedirectClipboard;
        SavePasswordCheck.IsChecked = _profile.SavePassword;
        UpdatePasswordPlaceholder();

        TitleText.Text = string.IsNullOrWhiteSpace(_profile.Name)
            ? Localization.T("Rdp.Title")
            : _profile.Name;
    }

    private void UpdatePasswordPlaceholder()
    {
        PasswordInput.PlaceholderText = Localization.T(string.IsNullOrEmpty(_profile.EncryptedPassword)
            ? "Rdp.PasswordPlaceholder"
            : "Rdp.PasswordPlaceholderSaved");
    }

    private bool ApplyToProfile(out string? password)
    {
        password = null;
        StatusInfoBar.IsOpen = false;

        var host = HostBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(host))
        {
            ShowStatus(Localization.T("Rdp.Validation.Host"), false);
            return false;
        }

        var port = PortBox.Value is null ? 3389 : (int)PortBox.Value;
        if (port is < 1 or > 65535)
        {
            ShowStatus(Localization.T("Rdp.Validation.Port"), false);
            return false;
        }

        _profile.Host = host;
        _profile.Port = port;
        _profile.Username = UserBox.Text?.Trim() ?? string.Empty;
        _profile.Name = string.IsNullOrWhiteSpace(_profile.Name) ? host : _profile.Name;
        _profile.Rdp = new RdpSettings
        {
            Width = ToInt(WidthBox.Value, 1600),
            Height = ToInt(HeightBox.Value, 900),
            // Embedded sessions always start in the tab; the toolbar button toggles fullscreen.
            FullScreen = false,
            RedirectDrives = DrivesCheck.IsChecked == true,
            RedirectClipboard = ClipboardCheck.IsChecked == true,
            Domain = DomainBox.Text?.Trim() ?? string.Empty
        };

        var typedPassword = PasswordInput.Text;
        var remember = SavePasswordCheck.IsChecked == true;
        if (!string.IsNullOrEmpty(typedPassword))
        {
            if (remember)
            {
                _profile.SetPassword(typedPassword);
            }

            password = typedPassword;
        }
        else
        {
            password = _profile.GetPassword();
        }

        if (!remember)
        {
            _profile.SetPassword(null);
        }

        _profile.SavePassword = remember;
        _profile.LastConnected = DateTime.Now;
        App.ProfileStore.Save();
        return true;
    }

    private void OnToggleSettingsClick(object? sender, RoutedEventArgs e) =>
        SettingsPanel.IsVisible = !SettingsPanel.IsVisible;

    private void OnFullScreenClick(object? sender, RoutedEventArgs e) => SessionHost.ToggleFullScreen();

    private void OnReconnectClick(object? sender, RoutedEventArgs e)
    {
        SessionHost.Disconnect();
        StartSession();
    }

    private void OnDisconnectClick(object? sender, RoutedEventArgs e) => SessionHost.Disconnect();

    private void OnApplyClick(object? sender, RoutedEventArgs e)
    {
        if (!ApplyToProfile(out _))
        {
            return;
        }

        SettingsPanel.IsVisible = false;
        SessionHost.Disconnect();
        StartSession();
    }

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        if (ApplyToProfile(out _))
        {
            ShowStatus(Localization.T("Rdp.SettingsSaved"), true);
        }
    }

    private void OnExternalClick(object? sender, RoutedEventArgs e)
    {
        if (!ApplyToProfile(out var password))
        {
            SettingsPanel.IsVisible = true;
            return;
        }

        try
        {
            RdpLauncher.Launch(_profile, password);
            ShowStatus(Localization.T(string.IsNullOrEmpty(password)
                ? "Rdp.LaunchedNoPassword"
                : "Rdp.Launched"), true);
            App.Shell?.ReportStatus(Localization.T("Status.RdpStarted", $"{_profile.Host}:{_profile.Port}"));
        }
        catch (Exception ex)
        {
            Log.Error("Failed to launch RDP externally", ex);
            ShowStatus(Localization.T("Rdp.LaunchFailed", ex.Message), false);
        }
    }

    private void ShowStatus(string message, bool success)
    {
        StatusInfoBar.Severity = success ? InfoBarSeverity.Success : InfoBarSeverity.Error;
        StatusInfoBar.Message = message;
        StatusInfoBar.IsOpen = true;
    }

    private static int ToInt(decimal? value, int fallback) =>
        value is null ? fallback : (int)Math.Clamp(value.Value, int.MinValue, int.MaxValue);
}
