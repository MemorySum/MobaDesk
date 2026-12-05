using Avalonia.Controls;
using Avalonia.Interactivity;
using MobaDesk.Models;
using MobaDesk.Services;
using MobaDesk.Ui;

namespace MobaDesk.Dialogs;

public sealed partial class SettingsDialog : DialogWindow
{
    public const int AboutCategory = 4;

    private readonly AppSettings _original;
    private Control[] _panels = Array.Empty<Control>();
    private bool _initializing = true;
    private bool _committed;

    public new AppSettings? Result { get; private set; }

    /// <summary>Set when the user asked to download and install an available update.</summary>
    public UpdateCheckResult? PendingUpdate { get; private set; }

    private UpdateCheckResult? _availableUpdate;

    public SettingsDialog(AppSettings current, int initialCategory = 0)
    {
        InitializeComponent();
        _original = current.Clone();

        PrimaryButtonText = Localization.T("Common.Save");
        CloseButtonText = Localization.T("Common.Cancel");
        DefaultButton = ContentDialogButton.Primary;
        Title = Localization.T("Settings.Title");

        FontSizeBox.Value = current.TerminalFontSize;
        ScrollbackBox.Value = current.ScrollbackLines;
        MonitorIntervalBox.Value = current.MonitorIntervalSeconds;
        ConnectionTimeoutBox.Value = current.ConnectionTimeoutSeconds;
        CopyOnSelectCheck.IsChecked = current.CopyOnSelect;

        AboutVersionText.Text = $"v{UpdateService.CurrentVersion}";
        AutoUpdateCheck.IsChecked = current.CheckUpdatesOnStartup;
        if (!OperatingSystem.IsWindows())
        {
            AutoUpdateCheck.IsEnabled = false;
            CheckUpdateButton.IsEnabled = false;
            UpdateStatusText.Text = Localization.T("Update.WindowsOnly");
        }
        else if (UpdateService.IsClickOnceDeployed())
        {
            AutoUpdateCheck.IsEnabled = false;
            CheckUpdateButton.IsEnabled = false;
            UpdateStatusText.Text = Localization.T("Update.ClickOnceManaged");
        }

        ThemeCombo.SelectedIndex = current.Theme switch
        {
            "Dark" => 1,
            "Light" => 2,
            _ => 0
        };

        MaterialCombo.SelectedIndex = current.Material switch
        {
            "MicaAlt" => 1,
            "Acrylic" => 2,
            "Solid" => 3,
            _ => 0
        };

        InterfaceModeCombo.SelectedIndex = current.InterfaceMode == UiModeService.Simple ? 1 : 0;

        LanguageCombo.SelectedIndex = Localization.IsEnglish ? 1 : 0;

        _initializing = false;
        RequestedThemeVariant = ThemeService.ToThemeVariant(current.Theme);

        _panels = new Control[]
        {
            AppearancePanel, TerminalPanel, ConnectionsPanel, GeneralPanel, AboutPanel
        };
        CategoryList.SelectedIndex = Math.Clamp(initialCategory, 0, _panels.Length - 1);
        CategoryList.SelectionChanged += (_, _) => ShowCategory();
        ShowCategory();

        ThemeCombo.SelectionChanged += (_, _) => PreviewChanges();
        MaterialCombo.SelectionChanged += (_, _) => PreviewChanges();
        InterfaceModeCombo.SelectionChanged += (_, _) => PreviewChanges();
        LanguageCombo.SelectionChanged += (_, _) => PreviewChanges();

        PrimaryButtonClick += OnSaveClick;
        Opened += (_, _) =>
        {
            Loc.Register(this);
            UpdateTexts();
        };
        Closed += (_, _) =>
        {
            Localization.LanguageChanged -= OnLanguageChanged;
            if (!_committed)
            {
                Revert();
            }
        };

        Localization.LanguageChanged += OnLanguageChanged;
    }

    private void OnLanguageChanged(object? sender, EventArgs e) => UpdateTexts();

    private void ShowCategory()
    {
        var selected = Math.Clamp(CategoryList.SelectedIndex, 0, _panels.Length - 1);
        for (var i = 0; i < _panels.Length; i++)
        {
            _panels[i].IsVisible = i == selected;
        }
    }

    private void UpdateTexts()
    {
        Title = Localization.T("Settings.Title");
        PrimaryButtonText = Localization.T("Common.Save");
        CloseButtonText = Localization.T("Common.Cancel");

        Loc.ApplyTree(this);

        MaterialInfoBar.Message = Localization.T("Settings.MaterialFallback");
        if (!OperatingSystem.IsWindows())
        {
            UpdateStatusText.Text = Localization.T("Update.WindowsOnly");
        }
        else if (UpdateService.IsClickOnceDeployed())
        {
            UpdateStatusText.Text = Localization.T("Update.ClickOnceManaged");
        }
    }

    private void PreviewChanges()
    {
        if (_initializing)
        {
            return;
        }

        var theme = SelectedTheme();
        RequestedThemeVariant = ThemeService.ToThemeVariant(theme);
        App.Shell?.ApplyTheme(theme);
        var supported = App.Shell?.ApplyMaterial(SelectedMaterial()) ?? true;
        App.Shell?.ApplyInterfaceMode(SelectedInterfaceMode());
        RefreshMaterial();

        MaterialInfoBar.IsOpen = !supported;
        MaterialInfoBar.Message = Localization.T("Settings.MaterialFallback");

        Localization.SetLanguage(SelectedLanguage());
        UpdateTexts();
    }

    private void OnSaveClick(object? sender, ContentDialogButtonClickEventArgs args)
    {
        Result = BuildResult();
        _committed = true;
    }

    private AppSettings BuildResult() => new()
    {
        TerminalFontSize = ToInt(FontSizeBox.Value, _original.TerminalFontSize),
        ScrollbackLines = ToInt(ScrollbackBox.Value, _original.ScrollbackLines),
        MonitorIntervalSeconds = ToInt(MonitorIntervalBox.Value, _original.MonitorIntervalSeconds),
        ConnectionTimeoutSeconds = ToInt(ConnectionTimeoutBox.Value, _original.ConnectionTimeoutSeconds),
        TerminalFontFamily = _original.TerminalFontFamily,
        CopyOnSelect = CopyOnSelectCheck.IsChecked == true,
        Theme = SelectedTheme(),
        Material = SelectedMaterial(),
        InterfaceMode = SelectedInterfaceMode(),
        Language = SelectedLanguage(),
        CheckUpdatesOnStartup = AutoUpdateCheck.IsChecked == true,
        LastUpdateCheckUtc = _original.LastUpdateCheckUtc
    };

    private async void OnCheckUpdateClick(object? sender, RoutedEventArgs e)
    {
        if (!OperatingSystem.IsWindows())
        {
            UpdateStatusText.Text = Localization.T("Update.WindowsOnly");
            return;
        }

        if (UpdateService.IsClickOnceDeployed())
        {
            UpdateStatusText.Text = Localization.T("Update.ClickOnceManaged");
            return;
        }

        _availableUpdate = null;
        InstallUpdateButton.IsVisible = false;
        CheckUpdateButton.IsEnabled = false;
        UpdateStatusText.Text = Localization.T("Update.Checking");

        try
        {
            var result = await UpdateService.CheckLatestReleaseAsync(CancellationToken.None);
            if (result.IsNewer)
            {
                _availableUpdate = result;
                UpdateStatusText.Text = Localization.T("Update.Available", result.Manifest.Version);
                InstallUpdateButton.IsVisible = true;
            }
            else
            {
                UpdateStatusText.Text = Localization.T("Update.UpToDate", result.Manifest.Version);
            }
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = Localization.T("Update.CheckFailed", ex.Message);
        }
        finally
        {
            CheckUpdateButton.IsEnabled = true;
        }
    }

    private void OnInstallUpdateClick(object? sender, RoutedEventArgs e)
    {
        if (_availableUpdate == null)
        {
            return;
        }

        PendingUpdate = _availableUpdate;
        Result = BuildResult();
        _committed = true;
        Close();
    }

    private void Revert()
    {
        App.Shell?.ApplyTheme(_original.Theme);
        App.Shell?.ApplyMaterial(_original.Material);
        App.Shell?.ApplyInterfaceMode(_original.InterfaceMode);
        Localization.SetLanguage(_original.Language);
    }

    private string SelectedTheme() =>
        (ThemeCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "System";

    private string SelectedMaterial() =>
        (MaterialCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "Mica";

    private string SelectedInterfaceMode() =>
        (InterfaceModeCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? UiModeService.Elegant;

    private string SelectedLanguage() =>
        (LanguageCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? Localization.Chinese;

    private static int ToInt(decimal? value, int fallback) =>
        value is null ? fallback : (int)Math.Clamp(value.Value, int.MinValue, int.MaxValue);
}
