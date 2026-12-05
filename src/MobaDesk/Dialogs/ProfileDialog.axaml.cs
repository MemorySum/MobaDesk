using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using MobaDesk.Models;
using MobaDesk.Services;
using System.Diagnostics;
using System.Net.Sockets;

namespace MobaDesk.Dialogs;

public sealed partial class ProfileDialog : DialogWindow
{
    private readonly ConnectionProfile _draft;
    private readonly bool _isNew;
    private int _lastProtocolIndex;
    private CancellationTokenSource? _testCts;

    public new ConnectionProfile? Result { get; private set; }

    public ProfileDialog(ConnectionProfile draft, bool isNew = false)
    {
        InitializeComponent();
        _draft = draft;
        _isNew = isNew;

        Title = Localization.T(isNew ? "Profile.NewTitle" : "Profile.EditTitle");
        PrimaryButtonText = Localization.T(isNew ? "Profile.SaveConnect" : "Common.Save");
        CloseButtonText = Localization.T("Common.Cancel");
        DefaultButton = ContentDialogButton.Primary;

        Populate();

        ProtocolCombo.SelectionChanged += (_, _) => OnProtocolChanged();
        AuthCombo.SelectionChanged += (_, _) => UpdateSections();
        PrimaryButtonClick += OnSaveClick;
        TestConnectionButton.Click += OnTestConnectionClick;
        Closed += (_, _) => _testCts?.Cancel();

        UpdateSections();
    }

    private void Populate()
    {
        NameBox.Text = _draft.Name;
        GroupBox.Text = _draft.Group;
        ProtocolCombo.SelectedIndex = (int)_draft.Protocol;
        _lastProtocolIndex = ProtocolCombo.SelectedIndex;
        HostBox.Text = _draft.Host;
        PortBox.Value = _draft.Port;
        UserBox.Text = _draft.Username;
        AuthCombo.SelectedIndex = _draft.Auth == AuthKind.PrivateKey ? 1 : 0;
        KeyPathBox.Text = _draft.PrivateKeyPath;
        SavePasswordCheck.IsChecked = _draft.SavePassword;
        UseTlsCheck.IsChecked = _draft.UseTls;

        PasswordInput.PlaceholderText = Localization.T(string.IsNullOrEmpty(_draft.EncryptedPassword)
            ? "Profile.PasswordPlaceholderEmpty"
            : "Profile.PasswordPlaceholder");

        var rdp = _draft.Rdp ?? new RdpSettings();
        RdpWidthBox.Value = rdp.Width;
        RdpHeightBox.Value = rdp.Height;
        RedirectDrivesCheck.IsChecked = rdp.RedirectDrives;
        RedirectClipboardCheck.IsChecked = rdp.RedirectClipboard;
        DomainBox.Text = rdp.Domain;

        var color = _draft.ColorHex;
        var colorIndex = 0;
        for (var i = 0; i < ColorCombo.Items.Count; i++)
        {
            if (ColorCombo.Items[i] is ComboBoxItem item &&
                string.Equals(item.Tag as string, color, StringComparison.OrdinalIgnoreCase))
            {
                colorIndex = i;
                break;
            }
        }

        ColorCombo.SelectedIndex = colorIndex;
    }

    private void OnProtocolChanged()
    {
        var index = Math.Max(0, ProtocolCombo.SelectedIndex);
        var previousDefault = _lastProtocolIndex switch
        {
            2 => 21,
            3 => 3389,
            _ => 22
        };

        var newDefault = index switch
        {
            2 => 21,
            3 => 3389,
            _ => 22
        };

        if (_isNew || PortBox.Value is null || (int)PortBox.Value == previousDefault)
        {
            PortBox.Value = newDefault;
        }

        if (_draft.ColorHex == ConnectionProfile.DefaultColorFor((ProtocolKind)_lastProtocolIndex))
        {
            var defaultColor = ConnectionProfile.DefaultColorFor((ProtocolKind)index);
            for (var i = 0; i < ColorCombo.Items.Count; i++)
            {
                if (ColorCombo.Items[i] is ComboBoxItem item &&
                    string.Equals(item.Tag as string, defaultColor, StringComparison.OrdinalIgnoreCase))
                {
                    ColorCombo.SelectedIndex = i;
                    break;
                }
            }
        }

        _lastProtocolIndex = index;
        UpdateSections();
    }

    private void UpdateSections()
    {
        var protocol = (ProtocolKind)Math.Max(0, ProtocolCombo.SelectedIndex);
        var sshLike = protocol is ProtocolKind.Ssh or ProtocolKind.Sftp;
        var useKey = AuthCombo.SelectedIndex == 1;

        AuthCombo.IsVisible = sshLike;
        KeyPanel.IsVisible = sshLike && useKey;
        UseTlsCheck.IsVisible = protocol == ProtocolKind.Ftp;
        RdpPanel.IsVisible = protocol == ProtocolKind.Rdp;
        PortBox.Value ??= 22;
    }

    private void OnSaveClick(object? sender, ContentDialogButtonClickEventArgs args)
    {
        ErrorBar.IsOpen = false;
        var protocol = (ProtocolKind)Math.Max(0, ProtocolCombo.SelectedIndex);
        var host = HostBox.Text?.Trim() ?? string.Empty;
        var user = UserBox.Text?.Trim() ?? string.Empty;

        if (string.IsNullOrEmpty(host))
        {
            Fail(args, Localization.T("Profile.Validation.Host"));
            return;
        }

        if (protocol != ProtocolKind.Rdp && string.IsNullOrEmpty(user))
        {
            Fail(args, Localization.T("Profile.Validation.Username"));
            return;
        }

        var port = PortBox.Value is null ? 22 : (int)PortBox.Value;
        if (port is < 1 or > 65535)
        {
            Fail(args, Localization.T("Profile.Validation.Port"));
            return;
        }

        var useKey = protocol is ProtocolKind.Ssh or ProtocolKind.Sftp && AuthCombo.SelectedIndex == 1;
        if (useKey && string.IsNullOrWhiteSpace(KeyPathBox.Text))
        {
            Fail(args, Localization.T("Profile.Validation.Key"));
            return;
        }

        _draft.Name = string.IsNullOrWhiteSpace(NameBox.Text) ? host : NameBox.Text.Trim();
        var group = GroupBox.Text?.Trim() ?? string.Empty;
        _draft.Group = group.Length == 0 || group == Localization.T("Common.DefaultGroup") ? "" : group;
        _draft.Protocol = protocol;
        _draft.Host = host;
        _draft.Port = port;
        _draft.Username = user;
        _draft.Auth = useKey ? AuthKind.PrivateKey : AuthKind.Password;
        _draft.PrivateKeyPath = KeyPathBox.Text?.Trim() ?? string.Empty;
        _draft.UseTls = UseTlsCheck.IsChecked == true;

        var remember = SavePasswordCheck.IsChecked == true;
        var typedPassword = PasswordInput.Text;
        if (!string.IsNullOrEmpty(typedPassword))
        {
            _draft.SetPassword(typedPassword);
        }

        if (!remember)
        {
            _draft.SetPassword(null);
            _draft.SetPassphrase(null);
        }
        else if (!string.IsNullOrEmpty(PassphraseInput.Text))
        {
            _draft.SetPassphrase(PassphraseInput.Text);
        }

        _draft.SavePassword = remember;
        _draft.ColorHex = (ColorCombo.SelectedItem as ComboBoxItem)?.Tag as string
                          ?? ConnectionProfile.DefaultColorFor(protocol);

        _draft.Rdp = new RdpSettings
        {
            Width = ToInt((double?)RdpWidthBox.Value, 1600),
            Height = ToInt((double?)RdpHeightBox.Value, 900),
            RedirectDrives = RedirectDrivesCheck.IsChecked == true,
            RedirectClipboard = RedirectClipboardCheck.IsChecked == true,
            Domain = DomainBox.Text?.Trim() ?? string.Empty
        };

        Result = _draft;
    }

    private void Fail(ContentDialogButtonClickEventArgs args, string message)
    {
        args.Cancel = true;
        ErrorBar.Message = message;
        ErrorBar.IsOpen = true;
    }

    private static int ToInt(double? value, int fallback) =>
        value is null ? fallback : (int)Math.Clamp(value.Value, int.MinValue, int.MaxValue);

    private async void OnBrowseKeyClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = Localization.T("Common.Browse"),
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("All files") { Patterns = new[] { "*" } }
                }
            });

            var path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
            if (!string.IsNullOrEmpty(path))
            {
                KeyPathBox.Text = path;
            }
        }
        catch (Exception ex)
        {
            ErrorBar.Message = Localization.T("Profile.Validation.Picker", ex.Message);
            ErrorBar.IsOpen = true;
        }
    }

    /// <summary>
    /// Checks that the host and port currently typed in the dialog accept a TCP connection.
    /// This deliberately stops before authentication so an unsaved profile can be probed
    /// without prompting for host keys or sending credentials.
    /// </summary>
    private async void OnTestConnectionClick(object? sender, RoutedEventArgs e)
    {
        if (_testCts != null)
        {
            return;
        }

        var host = HostBox.Text?.Trim() ?? string.Empty;
        var port = PortBox.Value is null ? 0 : (int)PortBox.Value;
        if (host.Length == 0 || port is < 1 or > 65535)
        {
            ShowTestResult(Localization.T("Profile.TestInvalid"), false);
            return;
        }

        var timeoutSeconds = Math.Clamp(App.Settings.ConnectionTimeoutSeconds, 3, 15);
        var timeout = TimeSpan.FromSeconds(timeoutSeconds);
        var cts = new CancellationTokenSource();
        _testCts = cts;
        TestConnectionButton.IsEnabled = false;
        ShowTestResult(Localization.T("Profile.Testing", host, port), null);

        var started = Stopwatch.StartNew();
        try
        {
            using var client = new TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
            timeoutCts.CancelAfter(timeout);
            await client.ConnectAsync(host, port, timeoutCts.Token);
            started.Stop();
            ShowTestResult(
                Localization.T("Profile.TestSuccess", host, port, started.ElapsedMilliseconds), true);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // The dialog was closed while the probe was still running.
        }
        catch (OperationCanceledException)
        {
            ShowTestResult(Localization.T("Profile.TestTimeout", host, port, timeoutSeconds), false);
        }
        catch (Exception ex)
        {
            ShowTestResult(Localization.T("Profile.TestFailed", ex.Message), false);
        }
        finally
        {
            _testCts = null;
            cts.Dispose();
            TestConnectionButton.IsEnabled = true;
        }
    }

    private void ShowTestResult(string text, bool? success)
    {
        TestConnectionText.Text = text;
        TestConnectionText.Foreground = success switch
        {
            true => Brush.Parse("#34D399"),
            false => Brush.Parse("#F87171"),
            _ => null
        };
    }
}
