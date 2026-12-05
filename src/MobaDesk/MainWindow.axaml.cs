using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using FluentIcons.Avalonia;
using FluentIcons.Common;
using MobaDesk.Dialogs;
using MobaDesk.Models;
using MobaDesk.Services;
using MobaDesk.Ui;
using MobaDesk.Views;
using Renci.SshNet;
using System.Collections.ObjectModel;
using System.Collections.Specialized;

namespace MobaDesk;

public sealed partial class MainWindow : Window
{
    private const string ProfileDragFormat = "MobaDesk.Profile";

    private readonly ObservableCollection<SidebarRow> _rows = new();
    private readonly HashSet<string> _collapsedFolders = new();
    private readonly List<ConnectionProfile> _recentMultiSelection = new();
    private readonly List<TabEntry> _tabs = new();
    private DateTime _recentMultiAt;
    private ConnectionProfile? _dragProfile;
    private TabEntry? _selectedTab;
    private SidebarRow? _pressRow;
    private Point _pressPoint;
    private PointerPressedEventArgs? _pressArgs;
    private KeyModifiers _pointerModifiers;
    private bool _dragging;
    private bool _broadcastOn;
    private string _theme = "System";
    private string _material = "Mica";
    private string _interfaceMode = UiModeService.Elegant;
    private bool _sidebarVisible = true;
    private bool _closingConfirmed;
    private bool _closePromptActive;

    /// <summary>One open tab: the hosted view plus its hand-built strip header.</summary>
    private sealed class TabEntry
    {
        public required Control Content { get; init; }
        public object? Tag { get; set; }
        public string Header { get; set; } = "";
        public Border HeaderElement { get; init; } = null!;
        public TextBlock HeaderText { get; init; } = null!;
        public Button CloseButton { get; init; } = null!;
    }

    public MainWindow()
    {
        InitializeComponent();

        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaTitleBarHeightHint = 46;
        WindowDecorations = WindowDecorations.BorderOnly;

        AppTitleBar.PointerPressed += OnTitleBarPointerPressed;
        AppTitleBar.DoubleTapped += OnTitleBarDoubleTapped;

        ConfigureWindow();

        ApplyTheme(App.Settings.Theme);
        ApplyMaterial(App.Settings.Material);
        ActualThemeVariantChanged += (_, _) => OnActualThemeVariantChanged();

        _interfaceMode = App.Settings.InterfaceMode;
        UiModeService.ConfigureList(SessionsList, _interfaceMode);
        if (UiModeService.IsElegant(_interfaceMode))
        {
            RootGrid.Opacity = 0;
        }

        RootGrid.Loaded += OnRootLoaded;

        Loc.Register(RootGrid);
        Localization.LanguageChanged += OnLanguageChanged;

        SessionsList.ItemsSource = _rows;
        App.ProfileStore.Profiles.CollectionChanged += OnProfilesChanged;
        App.ProfileStore.Folders.CollectionChanged += OnProfilesChanged;

        // A multiline TextBox handles Enter itself, so a normal KeyDown handler is not
        // invoked. Register with handledEventsToo so Ctrl+Enter still reaches us.
        BroadcastCommandBox.AddHandler(
            InputElement.KeyDownEvent,
            OnBroadcastCommandKeyDown,
            handledEventsToo: true);

        BroadcastSplitter.DragMoved += OnBroadcastSplitterDragMoved;

        DragDrop.AddDragOverHandler(RootGrid, OnRootDragOver);
        DragDrop.AddDropHandler(RootGrid, OnRootDrop);
        DragDrop.AddDragOverHandler(SessionsList, OnSessionsDragOver);
        DragDrop.AddDropHandler(SessionsList, OnSessionsDrop);

        AddHandler(KeyDownEvent, OnWindowKeyDown, handledEventsToo: true);
        // Capture modifiers before the list's selection logic handles the press, so
        // SelectionChanged can tell a plain click from a Ctrl/Shift selection.
        AddHandler(PointerPressedEvent, OnPointerPressedTrackModifiers,
            RoutingStrategies.Tunnel, handledEventsToo: true);

        VersionLabel.Text = $"v{UpdateService.CurrentVersion}";
        RefreshFilter();
        UpdateChrome();
        SetStatus(Localization.T("Status.Ready"), StatusKind.Success);

        Closing += OnWindowClosing;
        Closed += OnWindowClosed;
    }

    /// <summary>Asks the user whether an unknown or changed SSH host key may be trusted.</summary>
    public async Task<bool> ConfirmHostKeyAsync(HostKeyInfo info, string? savedFingerprint)
    {
        if (!IsLoaded)
        {
            return false;
        }

        var endpoint = $"{info.Host}:{info.Port}";
        var dialog = new DialogWindow
        {
            Title = Localization.T("HostKey.Title"),
            DialogBody = savedFingerprint == null
                ? Localization.T("HostKey.FirstUse", endpoint, info.Fingerprint)
                : Localization.T("HostKey.Mismatch", endpoint, info.Fingerprint, savedFingerprint),
            PrimaryButtonText = Localization.T("HostKey.TrustSave"),
            CloseButtonText = Localization.T("Common.Cancel"),
            DefaultButton = savedFingerprint == null ? ContentDialogButton.Primary : ContentDialogButton.Secondary
        };

        return await dialog.ShowAsync(this) == ContentDialogResult.Primary;
    }

    public bool ApplyTheme(string theme)
    {
        _theme = theme;
        ThemeService.ApplyTheme(this, theme);
        return ThemeService.ApplyMaterial(this, RootGrid, _material, ThemeService.IsDarkEffective(theme));
    }

    public bool ApplyMaterial(string material)
    {
        _material = material;
        return ThemeService.ApplyMaterial(this, RootGrid, material, ThemeService.IsDarkEffective(_theme));
    }

    /// <summary>The material currently applied (including live previews from the settings dialog).</summary>
    public string CurrentMaterial => _material;

    /// <summary>
    /// Avalonia re-themes controls on its own when following the system, but the DWM backdrop
    /// and the material veil are applied imperatively, so they need a nudge on system changes.
    /// </summary>
    private void OnActualThemeVariantChanged()
    {
        if (!string.Equals(_theme, "System", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        ThemeService.ApplyTheme(this, _theme);
        ThemeService.ApplyMaterial(this, RootGrid, _material, ThemeService.IsDarkEffective(_theme));
    }

    public void ApplyInterfaceMode(string mode)
    {
        _interfaceMode = mode;
        UiModeService.ConfigureList(SessionsList, mode);
        if (!UiModeService.IsElegant(mode))
        {
            RootGrid.Opacity = 1;
            EmptyState.Opacity = 1;
        }
    }

    private void OnRootLoaded(object? sender, RoutedEventArgs e)
    {
        RootGrid.Loaded -= OnRootLoaded;

        // The native window handle only exists once the window is shown, so the backdrop
        // requested in the constructor needs one more pass here.
        ApplyMaterial(_material);
        ThemeService.ApplyWindowCorners(this);

        UiModeService.PlayEntrance(RootGrid, _interfaceMode, offset: 8, durationMs: 320);

        if (EmptyState.IsVisible)
        {
            UiModeService.PlayEntrance(EmptyState, _interfaceMode, offset: 16, durationMs: 300);
        }

        _ = ShowStorageWarningsAsync();
        _ = CheckForUpdatesOnStartupAsync();
    }

    /// <summary>Surfaces unreadable configuration files instead of silently starting empty.</summary>
    private async Task ShowStorageWarningsAsync()
    {
        var warnings = new List<string>();
        if (App.ProfileStore.ProfilesUnreadable)
        {
            warnings.Add(Localization.T("Storage.ProfilesUnreadable"));
        }

        if (App.ProfileStore.FoldersUnreadable)
        {
            warnings.Add(Localization.T("Storage.FoldersUnreadable"));
        }

        if (App.Settings.LoadFailed)
        {
            warnings.Add(Localization.T("Storage.SettingsUnreadable"));
        }

        if (warnings.Count == 0)
        {
            return;
        }

        try
        {
            var dialog = new DialogWindow
            {
                Title = Localization.T("Storage.WarningTitle"),
                DialogBody = string.Join(Environment.NewLine + Environment.NewLine, warnings),
                CloseButtonText = Localization.T("Common.Close"),
                DefaultButton = ContentDialogButton.Secondary
            };
            await dialog.ShowAsync(this);
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not show configuration warning: {ex.Message}");
        }
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        Loc.ApplyTree(RootGrid);
        foreach (var tab in _tabs)
        {
            Loc.ApplyTree(tab.Content);
            ApplyTabFlyoutText(tab);

            if (tab.Content is ConcurrentTerminalView)
            {
                tab.Header = Localization.T("Tab.Concurrent");
                tab.HeaderText.Text = tab.Header;
            }
        }

        UpdateChrome();
        SetStatus(Localization.T("Status.Ready"), StatusKind.Success);
    }

    private void ConfigureWindow()
    {
        try
        {
            var iconPath = AppPaths.AssetFile("app.ico");
            if (File.Exists(iconPath))
            {
                Icon = new WindowIcon(iconPath);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Failed to set window icon: {ex.Message}");
        }

        try
        {
            var screen = Screens?.Primary;
            if (screen == null)
            {
                return;
            }

            var workArea = screen.WorkingArea;
            var scale = screen.Scaling;
            var width = Math.Clamp(workArea.Size.Width / scale - 160, 1024, 1560);
            var height = Math.Clamp(workArea.Size.Height / scale - 120, 680, 980);
            Width = width;
            Height = height;
            Position = new PixelPoint(
                workArea.X + (int)((workArea.Size.Width - width * scale) / 2),
                workArea.Y + (int)((workArea.Size.Height - height * scale) / 2));
        }
        catch (Exception ex)
        {
            Log.Warn($"Failed to size main window: {ex.Message}");
        }
    }

    // ---- Custom title bar ----

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(AppTitleBar).Properties.IsLeftButtonPressed)
        {
            return;
        }

        // Let the buttons in the title bar handle their own presses.
        if (e.Source is Visual visual && visual.FindAncestorOfType<Button>(includeSelf: true) != null)
        {
            return;
        }

        BeginMoveDrag(e);
        e.Handled = true;
    }

    private void OnTitleBarDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual visual && visual.FindAncestorOfType<Button>(includeSelf: true) != null)
        {
            return;
        }

        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeClick(object? sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    private async void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            return;
        }

        if (e.Key == Key.T)
        {
            e.Handled = true;
            await CreateProfileAsync(ProtocolKind.Ssh);
        }
        else if (e.Key == Key.W && _selectedTab is { } tab)
        {
            e.Handled = true;
            await RequestCloseTabAsync(tab);
        }
    }

    private void OnProfilesChanged(object? sender, NotifyCollectionChangedEventArgs e) => RefreshFilter();

    private void RefreshFilter()
    {
        var query = (SearchBox.Text ?? "").Trim();

        bool Matches(ConnectionProfile profile, string folder) =>
            query.Length == 0 ||
            profile.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            profile.Host.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            profile.Username.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            folder.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            profile.ProtocolLabel.Contains(query, StringComparison.OrdinalIgnoreCase);

        _rows.Clear();

        foreach (var profile in App.ProfileStore.Profiles
                     .Where(p => string.IsNullOrEmpty(p.Group) && Matches(p, ""))
                     .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            _rows.Add(SidebarRow.ForProfile(profile, 0));
        }

        foreach (var folder in App.ProfileStore.Folders)
        {
            var items = App.ProfileStore.Profiles
                .Where(p => p.Group == folder && Matches(p, folder))
                .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            if (query.Length > 0 && items.Count == 0)
            {
                continue;
            }

            var expanded = !_collapsedFolders.Contains(folder);
            _rows.Add(SidebarRow.ForFolder(folder, items.Count, expanded));
            if (!expanded)
            {
                continue;
            }

            foreach (var profile in items)
            {
                _rows.Add(SidebarRow.ForProfile(profile, 16));
            }
        }

        ProfileCountText.Text = App.ProfileStore.Profiles.Count.ToString();
    }

    private void UpdateChrome()
    {
        var count = _tabs.Count;
        var showingEmpty = count == 0;
        var wasEmpty = EmptyState.IsVisible;
        TabStrip.IsVisible = count > 0;
        EmptyState.IsVisible = showingEmpty;

        if (showingEmpty && !wasEmpty && EmptyState.IsLoaded)
        {
            UiModeService.PlayEntrance(EmptyState, _interfaceMode, offset: 16, durationMs: 280);
        }
        else if (!showingEmpty)
        {
            EmptyState.Opacity = 1;
        }

        SessionCountText.Text = Localization.T("Status.Sessions", SessionCount());
        UpdateBroadcastBarVisibility();
        UpdateBroadcastState();

        if (count == 0 && _broadcastOn)
        {
            SetBroadcast(false);
        }
    }

    private int SessionCount() =>
        _tabs.Sum(tab => tab.Content is ConcurrentTerminalView concurrent ? concurrent.Count : 1);

    public void ReportStatus(string message, bool isError = false) =>
        SetStatus(message, isError ? StatusKind.Error : StatusKind.Success);

    public void UpdateTabHeader(object content, string title)
    {
        if (FindTab(content) is { } tab)
        {
            tab.Header = title;
            tab.HeaderText.Text = title;
        }
    }

    private TabEntry? FindTab(object content) =>
        _tabs.FirstOrDefault(tab => ReferenceEquals(tab.Content, content));

    private void SetStatus(string message, StatusKind kind)
    {
        StatusText.Text = message;
        var color = kind switch
        {
            StatusKind.Busy => Color.FromRgb(56, 189, 248),
            StatusKind.Success => Color.FromRgb(52, 211, 153),
            StatusKind.Error => Color.FromRgb(248, 113, 113),
            _ => Color.FromRgb(148, 163, 184)
        };
        StatusDot.Fill = new SolidColorBrush(color);
    }

    private enum StatusKind
    {
        Idle,
        Busy,
        Success,
        Error
    }

    // ---- Tabs ----

    /// <summary>Builds a strip header and hosts the view; the tab starts unselected.</summary>
    private TabEntry BuildTab(string header, Symbol glyph, Control content, object? tag, string? toolTip)
    {
        var glyphText = new SymbolIcon
        {
            Symbol = glyph,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center
        };
        glyphText.SetResourceReference(SymbolIcon.ForegroundProperty, "TextFillColorSecondaryBrush");

        var headerText = new TextBlock
        {
            Text = header,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 180
        };

        var closeButton = new Button
        {
            Width = 22,
            Height = 22,
            Padding = new Thickness(0),
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = new SymbolIcon
            {
                Symbol = Symbol.Dismiss,
                FontSize = 9,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        Loc.SetToolTip(closeButton, "Tab.Close");

        var headerElement = new Border
        {
            Height = 34,
            Padding = new Thickness(10, 0, 4, 0),
            CornerRadius = new CornerRadius(6, 6, 0, 0),
            VerticalAlignment = VerticalAlignment.Bottom,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { glyphText, headerText, closeButton }
            }
        };
        if (toolTip != null)
        {
            ToolTip.SetTip(headerElement, toolTip);
        }

        var entry = new TabEntry
        {
            Content = content,
            Tag = tag,
            Header = header,
            HeaderElement = headerElement,
            HeaderText = headerText,
            CloseButton = closeButton
        };

        closeButton.Click += async (_, _) => await RequestCloseTabAsync(entry);
        headerElement.PointerPressed += (_, _) => SelectTab(entry);
        headerElement.ContextFlyout = CreateTabContextFlyout(entry);

        content.IsVisible = false;
        TabContentHost.Children.Add(content);
        TabStripPanel.Children.Add(headerElement);
        return entry;
    }

    private TabEntry AddTab(ConnectionProfile profile, Control content)
    {
        var entry = BuildTab(profile.Name, profile.ProtocolSymbol, content, profile, toolTip: null);
        _tabs.Add(entry);
        SelectTab(entry);
        UpdateChrome();
        return entry;
    }

    private TabEntry AddConcurrentTab(IReadOnlyList<ConnectionProfile> profiles, ConcurrentTerminalView content,
        string? header = null)
    {
        var entry = BuildTab(header ?? Localization.T("Tab.Concurrent"), Symbol.Prompt, content, profiles,
            string.Join("\n", profiles.Select(profile => profile.Name)));
        _tabs.Add(entry);

        content.PanesChanged += UpdateChrome;
        content.Empty += () =>
        {
            if (FindTab(content) is { } emptyTab)
            {
                _ = CloseTabAsync(emptyTab);
            }
        };

        SelectTab(entry);
        UpdateChrome();
        return entry;
    }

    private void SelectTab(TabEntry? tab)
    {
        _selectedTab = tab;

        foreach (var entry in _tabs)
        {
            var selected = ReferenceEquals(entry, tab);
            entry.Content.IsVisible = selected;
            if (selected)
            {
                entry.HeaderElement.SetResourceReference(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
                entry.HeaderElement.BringIntoView();
            }
            else
            {
                entry.HeaderElement.Background = Brushes.Transparent;
            }
        }

        UpdateBroadcastBarVisibility();
        UpdateBroadcastState();
    }

    private SshTerminalView CreateTerminal(ConnectionProfile profile, SshCredentials credentials)
    {
        var terminal = new SshTerminalView(profile, credentials);
        terminal.UserInput += OnTerminalUserInput;
        terminal.UserPasted += OnTerminalUserPasted;
        terminal.BroadcastMembershipChanged += _ => UpdateBroadcastState();
        return terminal;
    }

    /// <summary>Opens a new tab with two terminals of the same profile, side by side or stacked.</summary>
    public void OpenSplitTab(ConnectionProfile profile, SshCredentials credentials, bool horizontal)
    {
        var view = new ConcurrentTerminalView(
            horizontal ? TerminalSplitOrientation.Stacked : TerminalSplitOrientation.SideBySide);
        var terminals = new List<SshTerminalView>();

        for (var index = 0; index < 2; index++)
        {
            var terminal = CreateTerminal(profile, credentials);
            view.Add(profile, terminal);
            terminals.Add(terminal);
        }

        AddConcurrentTab(new[] { profile, profile }, view, Localization.T("Tab.Split", profile.Name));
        _ = Task.WhenAll(terminals.Select(terminal => terminal.StartAsync()));
        SetStatus(Localization.T("Sidebar.OpenedMany", 2), StatusKind.Success);
    }

    /// <summary>Opens a remote file in a new editor tab. Double-clicking a file in the browser calls this.</summary>
    public void OpenRemoteFileEditor(ConnectionProfile profile, SshCredentials credentials, RemoteEntry entry)
    {
        var editor = new RemoteEditorView(profile, credentials, entry);
        var tab = BuildTab(entry.Name, Symbol.Edit, editor, entry, entry.FullPath);
        _tabs.Add(tab);
        SelectTab(tab);
        UpdateChrome();
        _ = editor.StartAsync();
    }

    private async Task OpenProfileAsync(ConnectionProfile profile)
    {
        try
        {
            SetStatus(Localization.T("Sidebar.Opening", profile.Name), StatusKind.Busy);

            if (profile.Protocol == ProtocolKind.Rdp)
            {
                var rdpView = new RdpView(profile);
                AddTab(profile, rdpView);
                SetStatus(Localization.T("Status.RdpReady", profile.Host), StatusKind.Success);
                return;
            }

            var credentials = await AcquireCredentialsAsync(profile);
            if (credentials == null)
            {
                SetStatus(Localization.T("Sidebar.Canceled"), StatusKind.Idle);
                return;
            }

            switch (profile.Protocol)
            {
                case ProtocolKind.Ssh:
                    {
                        var terminal = CreateTerminal(profile, credentials);
                        AddTab(profile, terminal);
                        await terminal.StartAsync();
                        break;
                    }
                case ProtocolKind.Sftp:
                case ProtocolKind.Ftp:
                    {
                        var browser = new FileBrowserView(profile, credentials);
                        AddTab(profile, browser);
                        await browser.StartAsync();
                        break;
                    }
            }

            profile.LastConnected = DateTime.Now;
            App.ProfileStore.Save();
            SetStatus(Localization.T("Sidebar.Opened", profile.Name), StatusKind.Success);
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to open profile '{profile.Name}'", ex);
            SetStatus(SshAuth.Describe(ex), StatusKind.Error);
        }
    }

    private async Task OpenConcurrentAsync(IReadOnlyList<ConnectionProfile> profiles)
    {
        SetStatus(Localization.T("Sidebar.OpeningMany", profiles.Count), StatusKind.Busy);

        var view = new ConcurrentTerminalView();
        var opened = new List<ConnectionProfile>();

        foreach (var profile in profiles)
        {
            SetStatus(Localization.T("Sidebar.Opening", profile.Name), StatusKind.Busy);
            try
            {
                var credentials = await AcquireCredentialsAsync(profile);
                if (credentials == null)
                {
                    continue;
                }

                var terminal = CreateTerminal(profile, credentials);
                view.Add(profile, terminal);
                opened.Add(profile);
            }
            catch (Exception ex)
            {
                Log.Error($"Failed to open profile '{profile.Name}'", ex);
                SetStatus(SshAuth.Describe(ex), StatusKind.Error);
            }
        }

        if (opened.Count == 0)
        {
            SetStatus(Localization.T("Sidebar.Canceled"), StatusKind.Idle);
            return;
        }

        AddConcurrentTab(opened, view);
        await Task.WhenAll(view.Terminals.Select(terminal => terminal.StartAsync()));

        foreach (var profile in opened)
        {
            profile.LastConnected = DateTime.Now;
        }

        App.ProfileStore.Save();
        SetStatus(Localization.T("Sidebar.OpenedMany", opened.Count), StatusKind.Success);
    }

    private async Task<SshCredentials?> AcquireCredentialsAsync(ConnectionProfile profile)
    {
        if (profile.Auth == AuthKind.PrivateKey)
        {
            var passphrase = profile.GetPassphrase();
            if (string.IsNullOrEmpty(passphrase) && PrivateKeyNeedsPassphrase(profile.PrivateKeyPath))
            {
                var dialog = new PasswordDialog(
                    Localization.T("Password.PassphraseTitle"),
                    Localization.T("Password.PassphraseMessage", Path.GetFileName(profile.PrivateKeyPath)),
                    Localization.T("Password.Unlock"),
                    passwordPlaceholder: Localization.T("Password.PassphrasePlaceholder"));

                if (await dialog.ShowAsync() != ContentDialogResult.Primary)
                {
                    return null;
                }

                passphrase = dialog.Password;
                if (dialog.RememberPassword)
                {
                    profile.SetPassphrase(passphrase);
                    App.ProfileStore.Save();
                }
            }

            return new SshCredentials(profile.GetPassword() ?? "", passphrase);
        }

        var password = profile.GetPassword();
        if (string.IsNullOrEmpty(password))
        {
            var dialog = new PasswordDialog(
                Localization.T("Password.ConnectTitle", profile.Host),
                Localization.T("Password.ConnectMessage", profile.Username, profile.Host),
                Localization.T("Password.Connect"));

            if (await dialog.ShowAsync() != ContentDialogResult.Primary || string.IsNullOrEmpty(dialog.Password))
            {
                return null;
            }

            password = dialog.Password;
            if (dialog.RememberPassword)
            {
                profile.SetPassword(password);
                App.ProfileStore.Save();
            }
        }

        return new SshCredentials(password, profile.GetPassphrase());
    }

    private static bool PrivateKeyNeedsPassphrase(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return false;
            }

            using var _ = new PrivateKeyFile(path);
            return false;
        }
        catch
        {
            return true;
        }
    }

    private async Task CreateProfileAsync(ProtocolKind protocol)
    {
        var draft = new ConnectionProfile
        {
            Protocol = protocol,
            Port = protocol switch
            {
                ProtocolKind.Ftp => 21,
                ProtocolKind.Rdp => 3389,
                _ => 22
            }
        };

        var dialog = new ProfileDialog(draft, isNew: true);
        if (await dialog.ShowAsync() == ContentDialogResult.Primary && dialog.Result != null)
        {
            App.ProfileStore.Add(dialog.Result);
            App.ProfileStore.EnsureFolder(dialog.Result.Group);
            RefreshFilter();
            await OpenProfileAsync(dialog.Result);
        }
    }

    private async Task EditProfileAsync(ConnectionProfile profile)
    {
        var dialog = new ProfileDialog(profile.Clone());
        if (await dialog.ShowAsync() == ContentDialogResult.Primary && dialog.Result != null)
        {
            profile.CopyEditableFrom(dialog.Result);
            App.ProfileStore.Save();
            App.ProfileStore.EnsureFolder(profile.Group);
            RefreshFilter();

            foreach (var tab in _tabs)
            {
                if (ReferenceEquals(tab.Tag, profile))
                {
                    tab.Header = profile.Name;
                    tab.HeaderText.Text = profile.Name;
                }
                else if (tab.Tag is IReadOnlyList<ConnectionProfile> group &&
                         group.Contains(profile) &&
                         tab.Content is ConcurrentTerminalView concurrent)
                {
                    concurrent.UpdateTitle(profile);
                }
            }

            SetStatus(Localization.T("Sidebar.ProfileUpdated"), StatusKind.Success);
        }
    }

    private async Task DeleteProfileAsync(ConnectionProfile profile)
    {
        var dialog = new DialogWindow
        {
            Title = Localization.T("Sidebar.DeleteTitle"),
            DialogBody = Localization.T("Sidebar.DeleteConfirm", profile.Name),
            PrimaryButtonText = Localization.T("Common.Delete"),
            CloseButtonText = Localization.T("Common.Cancel"),
            DefaultButton = ContentDialogButton.Secondary
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            App.ProfileStore.Remove(profile);
            RefreshFilter();
            SetStatus(Localization.T("Sidebar.Deleted", profile.Name), StatusKind.Idle);
        }
    }

    /// <summary>Builds the right-click menu shown on a tab header.</summary>
    private MenuFlyout CreateTabContextFlyout(TabEntry tab)
    {
        var flyout = new MenuFlyout();
        var closeCurrent = AddTabMenuItem(flyout, "Tab.CloseCurrent", Symbol.Dismiss,
            () => RequestCloseTabAsync(tab));
        var closeOthers = AddTabMenuItem(flyout, "Tab.CloseOthers", Symbol.Dismiss,
            () => CloseTabsAsync(OtherTabs(tab)));
        flyout.Items.Add(new Separator());
        var closeLeft = AddTabMenuItem(flyout, "Tab.CloseLeft", Symbol.ArrowLeft,
            () => CloseTabsAsync(TabsBefore(tab)));
        var closeRight = AddTabMenuItem(flyout, "Tab.CloseRight", Symbol.ArrowRight,
            () => CloseTabsAsync(TabsAfter(tab)));
        flyout.Items.Add(new Separator());
        AddTabMenuItem(flyout, "Tab.CloseAll", Symbol.Dismiss, () => CloseTabsAsync(AllTabs()));

        flyout.Opening += (_, _) =>
        {
            var index = _tabs.IndexOf(tab);
            var count = _tabs.Count;
            closeCurrent.IsEnabled = index >= 0;
            closeOthers.IsEnabled = count > 1;
            closeLeft.IsEnabled = index > 0;
            closeRight.IsEnabled = index >= 0 && index < count - 1;
        };

        return flyout;
    }

    private static MenuItem AddTabMenuItem(MenuFlyout flyout, string key, Symbol glyph, Func<Task> action)
    {
        var item = new MenuItem
        {
            Icon = new SymbolIcon { Symbol = glyph }
        };
        Loc.SetKey(item, key);
        item.Click += async (_, _) => await action();
        flyout.Items.Add(item);
        return item;
    }

    /// <summary>Re-applies localized text to an open tab's context menu after a language switch.</summary>
    private static void ApplyTabFlyoutText(TabEntry tab)
    {
        if (tab.HeaderElement.ContextFlyout is not MenuFlyout flyout)
        {
            return;
        }

        foreach (var entry in flyout.Items)
        {
            if (entry is MenuItem item && Loc.GetKey(item) is { Length: > 0 } key)
            {
                item.Header = Localization.T(key);
            }
        }
    }

    private IEnumerable<TabEntry> AllTabs() => _tabs.ToList();

    private IEnumerable<TabEntry> OtherTabs(TabEntry tab) =>
        _tabs.Where(item => !ReferenceEquals(item, tab)).ToList();

    private IEnumerable<TabEntry> TabsBefore(TabEntry tab)
    {
        var result = new List<TabEntry>();
        foreach (var item in _tabs)
        {
            if (ReferenceEquals(item, tab))
            {
                break;
            }

            result.Add(item);
        }

        return result;
    }

    private IEnumerable<TabEntry> TabsAfter(TabEntry tab)
    {
        var result = new List<TabEntry>();
        var found = false;
        foreach (var item in _tabs)
        {
            if (!found)
            {
                found = ReferenceEquals(item, tab);
                continue;
            }

            result.Add(item);
        }

        return result;
    }

    private async Task CloseTabsAsync(IEnumerable<TabEntry> tabs)
    {
        foreach (var tab in tabs.ToList())
        {
            await RequestCloseTabAsync(tab);
        }
    }

    private async Task CloseTabAsync(TabEntry tab)
    {
        var index = _tabs.IndexOf(tab);
        if (index < 0)
        {
            return;
        }

        _tabs.Remove(tab);
        TabStripPanel.Children.Remove(tab.HeaderElement);
        TabContentHost.Children.Remove(tab.Content);

        switch (tab.Content)
        {
            case IAsyncDisposable asyncDisposable:
                try
                {
                    await asyncDisposable.DisposeAsync();
                }
                catch (Exception ex)
                {
                    Log.Warn($"Dispose session failed: {ex.Message}");
                }

                break;
            case IDisposable disposable:
                disposable.Dispose();
                break;
        }

        if (ReferenceEquals(_selectedTab, tab))
        {
            SelectTab(_tabs.Count == 0 ? null : _tabs[Math.Clamp(index, 0, _tabs.Count - 1)]);
        }

        UpdateChrome();
    }

    private async Task RequestCloseTabAsync(TabEntry tab)
    {
        if (tab.Content is RemoteEditorView editor && !await editor.ConfirmCloseAsync())
        {
            return;
        }

        await CloseTabAsync(tab);
    }

    // ---- Concurrent (broadcast) input ----

    private IEnumerable<SshTerminalView> TerminalViews() =>
        _tabs.SelectMany(tab => tab.Content switch
        {
            SshTerminalView terminal => (IEnumerable<SshTerminalView>)new[] { terminal },
            ConcurrentTerminalView concurrent => concurrent.Terminals,
            _ => Array.Empty<SshTerminalView>()
        });

    private void OnBroadcastToggleClick(object? sender, RoutedEventArgs e) =>
        SetBroadcast(BroadcastToggle.IsChecked == true);

    private void SetBroadcast(bool on)
    {
        _broadcastOn = on;
        BroadcastToggle.IsChecked = on;
        UpdateBroadcastBarVisibility();
        UpdateBroadcastState();

        if (on)
        {
            BroadcastCommandBox.Focus();
        }

        SetStatus(Localization.T(on ? "Broadcast.On" : "Broadcast.Off"),
            on ? StatusKind.Success : StatusKind.Idle);
    }

    /// <summary>A concurrent (or split) tab keeps the command bar visible without the global toggle.</summary>
    private bool IsConcurrentTabSelected => _selectedTab?.Content is ConcurrentTerminalView;

    private void UpdateBroadcastBarVisibility()
    {
        var visible = _broadcastOn || IsConcurrentTabSelected;
        BroadcastBar.IsVisible = visible;
        BroadcastSplitter.IsVisible = visible;
    }

    /// <summary>Drag the line above the command bar to resize the command area.</summary>
    private void OnBroadcastSplitterDragMoved(object? sender, double pointerY)
    {
        if (BroadcastBar.Parent is not Control host || host.Bounds.Height <= 0)
        {
            return;
        }

        const double minimum = 72;   // padding + one line of input
        const double terminalMinimum = 220;
        var maximum = Math.Max(minimum, host.Bounds.Height - terminalMinimum);
        var target = host.Bounds.Height - pointerY - BroadcastSplitter.Bounds.Height;
        BroadcastBar.Height = Math.Clamp(target, minimum, maximum);
    }

    /// <summary>
    /// Sessions a command-bar action targets. With the global toggle on this spans every tab;
    /// otherwise it stays inside the currently selected concurrent tab.
    /// </summary>
    private IEnumerable<SshTerminalView> BroadcastTargets()
    {
        if (_broadcastOn)
        {
            return TerminalViews();
        }

        return _selectedTab?.Content is ConcurrentTerminalView concurrent
            ? concurrent.Terminals
            : Array.Empty<SshTerminalView>();
    }

    private void UpdateBroadcastState()
    {
        if (BroadcastCountText == null || BroadcastSendButton == null || BroadcastCtrlCButton == null ||
            BroadcastClearTerminalsButton == null)
        {
            return;
        }

        var total = TerminalViews().Count();
        var members = BroadcastTargets().Count(view => view.IsBroadcastMember);
        BroadcastCountText.Text = total == 0
            ? Localization.T("Broadcast.None")
            : Localization.T("Broadcast.Members", members);
        BroadcastSendButton.IsEnabled = members > 0;
        BroadcastCtrlCButton.IsEnabled = members > 0;
        BroadcastClearTerminalsButton.IsEnabled = members > 0;
        BroadcastToggle.IsEnabled = total > 0;
    }

    private void OnTerminalUserInput(SshTerminalView source, byte[] data)
    {
        if (!source.IsBroadcastMember)
        {
            return;
        }

        var targets = _broadcastOn ? TerminalViews() : ConcurrentSiblings(source);
        foreach (var view in targets)
        {
            if (!ReferenceEquals(view, source) && view.IsBroadcastMember)
            {
                view.WriteBroadcast(data);
            }
        }
    }

    /// <summary>
    /// Mirrors a paste as text, not bytes: each session wraps it in bracketed-paste markers
    /// only when its own remote application asked for them, so a peer without support does
    /// not receive marker escape codes as literal input.
    /// </summary>
    private async void OnTerminalUserPasted(SshTerminalView source, string text)
    {
        if (!source.IsBroadcastMember)
        {
            return;
        }

        var targets = _broadcastOn ? TerminalViews() : ConcurrentSiblings(source);
        foreach (var view in targets)
        {
            if (!ReferenceEquals(view, source) && view.IsBroadcastMember)
            {
                await view.WritePastedTextAsync(text);
            }
        }
    }

    /// <summary>
    /// Terminals sharing the source's concurrent tab. A concurrent tab is itself a broadcast
    /// group, so its panes mirror typed and pasted input even when the global toggle is off.
    /// </summary>
    private IEnumerable<SshTerminalView> ConcurrentSiblings(SshTerminalView source)
    {
        foreach (var tab in _tabs)
        {
            if (tab.Content is ConcurrentTerminalView concurrent && concurrent.Contains(source))
            {
                return concurrent.Terminals;
            }
        }

        return Array.Empty<SshTerminalView>();
    }

    private void OnBroadcastSendClick(object? sender, RoutedEventArgs e) => SendBroadcastCommand();

    private void OnBroadcastCommandKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        // The box is multi-line: plain Enter inserts a line break, Ctrl+Enter sends.
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            return;
        }

        e.Handled = true;
        SendBroadcastCommand();
    }

    private void OnBroadcastClearClick(object? sender, RoutedEventArgs e)
    {
        BroadcastCommandBox.Text = "";
        BroadcastCommandBox.Focus();
    }

    private void OnBroadcastClearTerminalsClick(object? sender, RoutedEventArgs e)
    {
        var members = BroadcastTargets().Where(view => view.IsBroadcastMember).ToList();
        if (members.Count == 0)
        {
            SetStatus(Localization.T("Broadcast.NoMember"), StatusKind.Error);
            return;
        }

        foreach (var view in members)
        {
            view.ClearTerminal();
        }

        BroadcastCommandBox.Focus();
        SetStatus(Localization.T("Broadcast.TerminalsCleared", members.Count), StatusKind.Success);
    }

    private void OnBroadcastCtrlCClick(object? sender, RoutedEventArgs e)
    {
        var members = BroadcastTargets().Where(view => view.IsBroadcastMember).ToList();
        if (members.Count == 0)
        {
            SetStatus(Localization.T("Broadcast.NoMember"), StatusKind.Error);
            return;
        }

        foreach (var view in members)
        {
            view.WriteBroadcast(new byte[] { 0x03 });
        }

        SetStatus(Localization.T("Broadcast.CtrlCSent", members.Count), StatusKind.Success);
    }

    private void SendBroadcastCommand()
    {
        // Ctrl+Enter may race the TextBox's own newline insertion; never send that trailing break.
        var command = (BroadcastCommandBox.Text ?? "").TrimEnd('\r', '\n');
        if (string.IsNullOrWhiteSpace(command))
        {
            SetStatus(Localization.T("Broadcast.EmptyCommand"), StatusKind.Error);
            return;
        }

        var members = BroadcastTargets().Where(view => view.IsBroadcastMember).ToList();
        if (members.Count == 0)
        {
            SetStatus(Localization.T("Broadcast.NoMember"), StatusKind.Error);
            return;
        }

        foreach (var view in members)
        {
            view.SendCommandLine(command);
        }

        BroadcastCommandBox.Text = "";
        SetStatus(Localization.T("Broadcast.Sent", members.Count), StatusKind.Success);
    }

    // ---- Sidebar selection ----

    private int SelectedItemCount => SessionsList.SelectedItems?.Count ?? 0;

    private IEnumerable<object> SelectedItems() =>
        SessionsList.SelectedItems?.Cast<object>() ?? Enumerable.Empty<object>();

    private async void OnSessionsDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (SelectedRow() is { IsFolder: true } folderRow && SelectedItemCount <= 1)
        {
            ToggleFolder(folderRow.Folder);
            return;
        }

        await OpenSelectedAsync();
    }

    private async void OnSessionsKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        if (SelectedRow() is { IsFolder: true } folderRow && SelectedItemCount <= 1)
        {
            e.Handled = true;
            ToggleFolder(folderRow.Folder);
            return;
        }

        if (SelectedProfiles().Count > 0)
        {
            e.Handled = true;
            await OpenSelectedAsync();
        }
    }

    private void OnSessionsPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(SessionsList);

        if (point.Properties.IsRightButtonPressed)
        {
            // Right-pressing an unselected row moves the selection to it so the menu targets it.
            if (FindRow(e.Source) is { } row && !SelectedItems().Contains(row))
            {
                SessionsList.SelectedItem = row;
            }

            return;
        }

        if (point.Properties.IsLeftButtonPressed)
        {
            _pressRow = SelectedRow();
            _pressPoint = point.Position;
            _pressArgs = e;
        }
    }

    private async void OnSessionsPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragging || _pressRow?.Profile == null)
        {
            return;
        }

        var point = e.GetCurrentPoint(SessionsList);
        if (!point.Properties.IsLeftButtonPressed || _pressArgs is null ||
            (Math.Abs(point.Position.X - _pressPoint.X) < 6 &&
             Math.Abs(point.Position.Y - _pressPoint.Y) < 6))
        {
            return;
        }

        var profile = _pressRow.Profile;
        _dragProfile = profile;
        _dragging = true;
        try
        {
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.CreateText(profile.Name));
            await DragDrop.DoDragDropAsync(_pressArgs, transfer, DragDropEffects.Move);
        }
        catch (Exception ex)
        {
            Log.Warn($"Sidebar drag failed: {ex.Message}");
        }
        finally
        {
            _dragProfile = null;
            _dragging = false;
            _pressRow = null;
        }
    }

    private void OnSessionsPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _pressRow = null;
        _pressArgs = null;
    }

    private static SidebarRow? FindRow(object? source) =>
        source is Visual visual
            ? visual.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as SidebarRow
            : null;

    private SidebarRow? SelectedRow() => SessionsList.SelectedItem as SidebarRow;

    private ConnectionProfile? SelectedProfile() => SelectedRow()?.Profile;

    /// <summary>All selected sessions (folder rows are ignored).</summary>
    private List<ConnectionProfile> SelectedProfiles() =>
        SelectedItems()
            .OfType<SidebarRow>()
            .Select(row => row.Profile)
            .Where(profile => profile != null)
            .Select(profile => profile!)
            .Distinct()
            .ToList();

    /// <summary>
    /// Mouse/double-click handling in a multi-select list collapses the selection to the clicked
    /// item before DoubleTapped fires, so remember the last multi-selection and reuse it briefly.
    /// </summary>
    private void OnSessionsSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        var profiles = SelectedProfiles();
        if (profiles.Count > 1)
        {
            _recentMultiSelection.Clear();
            _recentMultiSelection.AddRange(profiles);
            _recentMultiAt = DateTime.UtcNow;
        }
        else if (profiles.Count == 0 || IsSelectionModifierDown())
        {
            // A deliberate Ctrl/Shift deselection must not keep the old multi-selection alive;
            // a plain click during a double-click collapses to one item and keeps it briefly.
            _recentMultiSelection.Clear();
        }
    }

    private void OnPointerPressedTrackModifiers(object? sender, PointerPressedEventArgs e) =>
        _pointerModifiers = e.KeyModifiers;

    private bool IsSelectionModifierDown() =>
        (_pointerModifiers & (KeyModifiers.Shift | KeyModifiers.Control)) != 0;

    private List<ConnectionProfile> ProfilesToOpen()
    {
        var profiles = SelectedProfiles();
        if (profiles.Count == 1 &&
            _recentMultiSelection.Count > 1 &&
            DateTime.UtcNow - _recentMultiAt < TimeSpan.FromSeconds(4) &&
            _recentMultiSelection.Contains(profiles[0]))
        {
            return _recentMultiSelection.ToList();
        }

        return profiles;
    }

    /// <summary>Opens the selected sessions; multiple SSH sessions share one auto-arranged concurrent tab.</summary>
    private async Task OpenSelectedAsync()
    {
        var profiles = ProfilesToOpen();
        if (profiles.Count == 0)
        {
            return;
        }

        if (profiles.Count == 1)
        {
            await OpenProfileAsync(profiles[0]);
            return;
        }

        _recentMultiSelection.Clear();
        SetStatus(Localization.T("Sidebar.OpeningMany", profiles.Count), StatusKind.Busy);

        var sshProfiles = profiles.Where(profile => profile.Protocol == ProtocolKind.Ssh).ToList();
        if (sshProfiles.Count > 1)
        {
            await OpenConcurrentAsync(sshProfiles);

            foreach (var profile in profiles.Where(profile => profile.Protocol != ProtocolKind.Ssh))
            {
                await OpenProfileAsync(profile);
            }

            return;
        }

        foreach (var profile in profiles)
        {
            await OpenProfileAsync(profile);
        }
    }

    private void OnSearchChanged(object? sender, TextChangedEventArgs e) => RefreshFilter();

    private async void OnAddSsh(object? sender, RoutedEventArgs e) => await CreateProfileAsync(ProtocolKind.Ssh);

    private async void OnAddSftp(object? sender, RoutedEventArgs e) => await CreateProfileAsync(ProtocolKind.Sftp);

    private async void OnAddFtp(object? sender, RoutedEventArgs e) => await CreateProfileAsync(ProtocolKind.Ftp);

    private async void OnAddRdp(object? sender, RoutedEventArgs e) => await CreateProfileAsync(ProtocolKind.Rdp);

    private async void OnOpenContextClick(object? sender, RoutedEventArgs e) => await OpenSelectedAsync();

    private async void OnEditContextClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedProfile() is { } profile)
        {
            await EditProfileAsync(profile);
        }
    }

    private void OnDuplicateContextClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedProfile() is { } profile)
        {
            var copy = profile.Clone(newIdentity: true);
            copy.Name = profile.Name + Localization.T("Sidebar.CopySuffix");
            App.ProfileStore.Add(copy);
            RefreshFilter();
            SetStatus(Localization.T("Sidebar.Duplicated", profile.Name), StatusKind.Success);
        }
    }

    private async void OnDeleteContextClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedProfile() is { } profile)
        {
            await DeleteProfileAsync(profile);
        }
    }

    private void OnSessionsContextOpening(object? sender, EventArgs e)
    {
        var openTargets = ProfilesToOpen();
        var profiles = SelectedProfiles();
        var single = profiles.Count == 1 && SelectedItemCount == 1 && openTargets.Count == 1;
        var multi = openTargets.Count > 1;
        var isFolder = profiles.Count == 0 && SelectedRow() is { IsFolder: true } &&
                       SelectedItemCount <= 1;

        OpenItem.IsVisible = openTargets.Count > 0;
        OpenItem.Header = multi
            ? $"{Localization.T("Sidebar.OpenSelected")} ({openTargets.Count})"
            : Localization.T("Sidebar.Open");
        EditItem.IsVisible = single;
        DuplicateItem.IsVisible = single;
        MoveToItem.IsVisible = single;
        ProfileSeparator.IsVisible = openTargets.Count > 0;
        DeleteItem.IsVisible = single;
        RenameFolderItem.IsVisible = isFolder;
        DeleteFolderItem.IsVisible = isFolder;

        if (single)
        {
            PopulateMoveToMenu(profiles[0]);
        }
    }

    private void PopulateMoveToMenu(ConnectionProfile? profile)
    {
        MoveToItem.Items.Clear();
        if (profile == null)
        {
            return;
        }

        var current = profile.Group ?? "";
        var root = new MenuItem
        {
            Header = Localization.T("Sidebar.Root"),
            Icon = new SymbolIcon { Symbol = Symbol.Home },
            IsEnabled = current.Length > 0
        };
        root.Click += (_, _) => MoveProfile(profile, "");
        MoveToItem.Items.Add(root);

        if (App.ProfileStore.Folders.Count > 0)
        {
            MoveToItem.Items.Add(new Separator());
        }

        foreach (var folder in App.ProfileStore.Folders)
        {
            var item = new MenuItem
            {
                Header = folder,
                Icon = new SymbolIcon { Symbol = Symbol.Folder },
                IsEnabled = folder != current
            };
            item.Click += (_, _) => MoveProfile(profile, folder);
            MoveToItem.Items.Add(item);
        }
    }

    private void MoveProfile(ConnectionProfile profile, string folder)
    {
        if (!App.ProfileStore.MoveToFolder(profile, folder))
        {
            return;
        }

        if (folder.Length > 0)
        {
            _collapsedFolders.Remove(folder);
        }

        RefreshFilter();
        var target = folder.Length == 0 ? Localization.T("Sidebar.Root") : folder;
        SetStatus(Localization.T("Sidebar.MovedTo", profile.Name, target), StatusKind.Success);
    }

    private void OnFolderToggleClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: string folder })
        {
            ToggleFolder(folder);
        }
    }

    private void ToggleFolder(string folder)
    {
        if (!_collapsedFolders.Remove(folder))
        {
            _collapsedFolders.Add(folder);
        }

        RefreshFilter();
    }

    private async void OnNewFolderClick(object? sender, RoutedEventArgs e)
    {
        var name = await PromptFolderNameAsync(Localization.T("Sidebar.NewFolder"), "");
        if (name == null)
        {
            return;
        }

        if (!App.ProfileStore.EnsureFolder(name))
        {
            SetStatus(Localization.T("Sidebar.FolderExists", name), StatusKind.Error);
            return;
        }

        _collapsedFolders.Remove(name);
        RefreshFilter();
        SetStatus(Localization.T("Sidebar.FolderCreated", name), StatusKind.Success);
    }

    private async void OnRenameFolderClick(object? sender, RoutedEventArgs e)
    {
        var row = SelectedRow();
        if (row is not { IsFolder: true })
        {
            return;
        }

        var name = await PromptFolderNameAsync(Localization.T("Sidebar.RenameFolder"), row.Folder);
        if (name == null || name == row.Folder)
        {
            return;
        }

        if (!App.ProfileStore.RenameFolder(row.Folder, name))
        {
            SetStatus(Localization.T("Sidebar.FolderExists", name), StatusKind.Error);
            return;
        }

        if (_collapsedFolders.Remove(row.Folder))
        {
            _collapsedFolders.Add(name);
        }

        RefreshFilter();
        SetStatus(Localization.T("Sidebar.FolderRenamed", name), StatusKind.Success);
    }

    private async void OnDeleteFolderClick(object? sender, RoutedEventArgs e)
    {
        var row = SelectedRow();
        if (row is not { IsFolder: true })
        {
            return;
        }

        var dialog = new DialogWindow
        {
            Title = Localization.T("Sidebar.DeleteFolder"),
            DialogBody = Localization.T("Sidebar.DeleteFolderConfirm", row.Folder),
            PrimaryButtonText = Localization.T("Common.Delete"),
            CloseButtonText = Localization.T("Common.Cancel"),
            DefaultButton = ContentDialogButton.Secondary
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        App.ProfileStore.DeleteFolder(row.Folder);
        _collapsedFolders.Remove(row.Folder);
        RefreshFilter();
        SetStatus(Localization.T("Sidebar.FolderDeleted", row.Folder), StatusKind.Idle);
    }

    private async Task<string?> PromptFolderNameAsync(string title, string initial)
    {
        var box = new TextBox
        {
            Text = initial,
            PlaceholderText = Localization.T("Sidebar.FolderNamePlaceholder")
        };
        box.Loaded += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };

        var dialog = new DialogWindow
        {
            Title = title,
            DialogBody = box,
            PrimaryButtonText = Localization.T("Common.Confirm"),
            CloseButtonText = Localization.T("Common.Cancel"),
            DefaultButton = ContentDialogButton.Primary
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return null;
        }

        var name = (box.Text ?? "").Trim();
        return name.Length == 0 ? null : name;
    }

    // ---- Drag & drop (reorder into folders) ----

    private void OnRootDragOver(object? sender, DragEventArgs e) => HandleDragOver(e);

    private void OnSessionsDragOver(object? sender, DragEventArgs e) => HandleDragOver(e);

    private void HandleDragOver(DragEventArgs e)
    {
        e.Handled = true;
        e.DragEffects = _dragProfile == null ? DragDropEffects.None : DragDropEffects.Move;
    }

    private void OnRootDrop(object? sender, DragEventArgs e) => HandleDrop(e);

    private void OnSessionsDrop(object? sender, DragEventArgs e) => HandleDrop(e);

    private void HandleDrop(DragEventArgs e)
    {
        e.Handled = true;
        var profile = _dragProfile;
        _dragProfile = null;
        if (profile == null)
        {
            return;
        }

        var folder = ResolveDropFolder(e) ?? "";
        MoveProfile(profile, folder);
    }

    private string? ResolveDropFolder(DragEventArgs e)
    {
        var row = RowAt(e);
        return row == null ? null : (row.IsFolder ? row.Folder : row.Profile?.Group ?? "");
    }

    private SidebarRow? RowAt(DragEventArgs e)
    {
        var point = e.GetPosition(SessionsList);
        if (point.X < 0 || point.Y < 0 || point.X > SessionsList.Bounds.Width ||
            point.Y > SessionsList.Bounds.Height)
        {
            return null;
        }

        for (var i = 0; i < _rows.Count; i++)
        {
            if (SessionsList.ContainerFromIndex(i) is not ListBoxItem item)
            {
                continue;
            }

            var origin = item.TransformToVisual(SessionsList)?.Transform(new Point(0, 0)) ?? default;
            if (point.X >= origin.X && point.X <= origin.X + item.Bounds.Width &&
                point.Y >= origin.Y && point.Y <= origin.Y + item.Bounds.Height)
            {
                return item.DataContext as SidebarRow;
            }
        }

        return null;
    }

    private void OnToggleSidebarClick(object? sender, RoutedEventArgs e)
    {
        _sidebarVisible = !_sidebarVisible;
        UiModeService.SetSidebarVisible(SidebarRoot, BodyGrid.ColumnDefinitions[0], _sidebarVisible, _interfaceMode);
    }

    private async void OnSettingsClick(object? sender, RoutedEventArgs e) => await OpenSettingsAsync();

    private async void OnAboutClick(object? sender, RoutedEventArgs e) =>
        await OpenSettingsAsync(SettingsDialog.AboutCategory);

    private async Task OpenSettingsAsync(int category = 0)
    {
        var dialog = new SettingsDialog(App.Settings, category);
        await dialog.ShowAsync();

        if (dialog.Result != null)
        {
            var loadFailed = App.Settings.LoadFailed;
            App.Settings = dialog.Result;
            // Preserve the protection flag: Save() must not overwrite an unreadable file.
            App.Settings.LoadFailed = loadFailed;
            App.Settings.Save();
            ApplySettingsToOpenViews();
            SetStatus(
                Localization.T(loadFailed ? "Status.SettingsNotSaved" : "Status.SettingsSaved"),
                loadFailed ? StatusKind.Error : StatusKind.Success);
        }

        if (dialog.PendingUpdate != null)
        {
            await DownloadAndInstallUpdateAsync(dialog.PendingUpdate);
        }
    }

    // ---- Updates ----

    private async Task CheckForUpdatesOnStartupAsync()
    {
        // The published update feed installs the Windows setup.exe; there is no
        // in-app installer for the Linux/macOS packages.
        if (!OperatingSystem.IsWindows() || UpdateService.IsClickOnceDeployed() || !App.Settings.CheckUpdatesOnStartup)
        {
            return;
        }

        if (DateTimeOffset.TryParse(App.Settings.LastUpdateCheckUtc, out var lastCheck) &&
            DateTimeOffset.UtcNow - lastCheck.ToUniversalTime() < TimeSpan.FromHours(24))
        {
            return;
        }

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(6));
            if (!IsLoaded)
            {
                return;
            }

            var update = await UpdateService.CheckLatestReleaseAsync(CancellationToken.None);
            Log.Info($"Update check: current={UpdateService.CurrentVersion} latest={update.Manifest.Version} newer={update.IsNewer}");
            App.Settings.LastUpdateCheckUtc = DateTimeOffset.UtcNow.ToString("O");
            App.Settings.Save();

            if (!update.IsNewer || !IsLoaded)
            {
                return;
            }

            var prompt = new DialogWindow
            {
                Title = Localization.T("Update.NewVersionTitle"),
                DialogBody = new ScrollViewer
                {
                    MaxHeight = 420,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Content = new TextBlock
                    {
                        Text = Localization.T(
                            "Update.NewVersionMessage", update.Manifest.Version, update.Manifest.Notes),
                        TextWrapping = TextWrapping.Wrap,
                        MaxWidth = 560
                    }
                },
                PrimaryButtonText = Localization.T("Update.InstallNow"),
                CloseButtonText = Localization.T("Update.Later"),
                DefaultButton = ContentDialogButton.Primary
            };

            if (await prompt.ShowAsync() == ContentDialogResult.Primary)
            {
                await DownloadAndInstallUpdateAsync(update);
            }
        }
        catch (Exception ex)
        {
            // A check failure is not worth interrupting startup.
            Log.Warn($"Startup update check failed: {ex.Message}");
        }
    }

    private async Task DownloadAndInstallUpdateAsync(UpdateCheckResult update)
    {
        if (!IsLoaded || !OperatingSystem.IsWindows() || UpdateService.IsClickOnceDeployed())
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        var progress = new ProgressBar { Minimum = 0, Maximum = 100, Value = 0, Width = 380 };
        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(status);
        content.Children.Add(progress);

        var dialog = new DialogWindow
        {
            Title = Localization.T("Update.Title"),
            DialogBody = content,
            CloseButtonText = Localization.T("Common.Cancel"),
            DefaultButton = ContentDialogButton.Secondary
        };
        string? installer = null;
        string? error = null;
        var closedByUpdate = false;

        dialog.CloseButtonClick += (_, _) => cancellation.Cancel();
        // Any close that we did not initiate (Alt+F4, Escape, Cancel) aborts the update.
        dialog.Closed += (_, _) =>
        {
            if (!closedByUpdate)
            {
                cancellation.Cancel();
            }
        };

        var showTask = dialog.ShowAsync();
        var reported = new Progress<double>(fraction =>
        {
            progress.Value = Math.Clamp(fraction * 100, 0, 100);
            status.Text = Localization.T("Update.Downloading", progress.Value);
        });

        try
        {
            installer = await UpdateService.DownloadAsync(update, reported, cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            // The user closed the dialog.
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }

        if (cancellation.IsCancellationRequested)
        {
            return;
        }

        if (installer == null)
        {
            if (error != null)
            {
                status.Text = Localization.T("Update.InstallFailed", error);
                dialog.CloseButtonText = Localization.T("Common.Close");
                await showTask;
            }

            return;
        }

        closedByUpdate = true;
        dialog.Close();
        await showTask;

        if (cancellation.IsCancellationRequested)
        {
            return;
        }

        if (!await ConfirmCloseEditorsAsync())
        {
            return;
        }

        try
        {
            UpdateService.LaunchInstaller(installer);
            _closingConfirmed = true;
            Close();
        }
        catch (Exception ex)
        {
            Log.Error("Failed to start the update installer", ex);
            var failed = new DialogWindow
            {
                Title = Localization.T("Update.Title"),
                DialogBody = Localization.T("Update.InstallFailed", ex.Message),
                CloseButtonText = Localization.T("Common.Close")
            };
            await failed.ShowAsync();
        }
    }

    /// <summary>Asks each dirty editor tab to save or discard. False cancels the close.</summary>
    private async Task<bool> ConfirmCloseEditorsAsync()
    {
        var editors = _tabs
            .Select(tab => tab.Content)
            .OfType<RemoteEditorView>()
            .ToList();

        foreach (var editor in editors)
        {
            if (!await editor.ConfirmCloseAsync())
            {
                return false;
            }
        }

        return true;
    }

    private void ApplySettingsToOpenViews()
    {
        foreach (var terminal in TerminalViews())
        {
            terminal.ApplySettings();
        }
    }

    private async void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closingConfirmed)
        {
            return;
        }

        e.Cancel = true;
        if (_closePromptActive)
        {
            return;
        }

        _closePromptActive = true;
        try
        {
            if (!await ConfirmCloseEditorsAsync())
            {
                return;
            }

            _closingConfirmed = true;
            Close();
        }
        catch (Exception ex)
        {
            Log.Error("Failed to confirm unsaved editor changes before closing", ex);
        }
        finally
        {
            _closePromptActive = false;
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        Localization.LanguageChanged -= OnLanguageChanged;
        App.ProfileStore.Save();
        foreach (var tab in _tabs)
        {
            switch (tab.Content)
            {
                case IDisposable disposable:
                    disposable.Dispose();
                    break;
                case IAsyncDisposable asyncDisposable:
                    try
                    {
                        asyncDisposable.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(2));
                    }
                    catch (Exception ex)
                    {
                        Log.Warn($"Dispose on shutdown failed: {ex.Message}");
                    }

                    break;
            }
        }
    }
}
