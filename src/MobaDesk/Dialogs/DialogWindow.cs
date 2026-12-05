using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using MobaDesk.Services;

namespace MobaDesk.Dialogs;

public enum ContentDialogResult
{
    None,
    Primary,
    Secondary
}

public enum ContentDialogButton
{
    None,
    Primary,
    Secondary
}

public sealed class ContentDialogButtonClickEventArgs : EventArgs
{
    public bool Cancel { get; set; }
}

/// <summary>
/// Replacement for the WinUI <c>ContentDialog</c>. Avalonia dialogs are real windows,
/// so this renders the familiar card chrome itself and shows modally over its owner.
/// </summary>
public class DialogWindow : Window
{
    public static readonly StyledProperty<object?> DialogBodyProperty =
        AvaloniaProperty.Register<DialogWindow, object?>(nameof(DialogBody));

    public static readonly StyledProperty<string?> PrimaryButtonTextProperty =
        AvaloniaProperty.Register<DialogWindow, string?>(nameof(PrimaryButtonText));

    public static readonly StyledProperty<string?> SecondaryButtonTextProperty =
        AvaloniaProperty.Register<DialogWindow, string?>(nameof(SecondaryButtonText));

    public static readonly StyledProperty<string?> CloseButtonTextProperty =
        AvaloniaProperty.Register<DialogWindow, string?>(nameof(CloseButtonText));

    public static readonly StyledProperty<bool> IsPrimaryButtonEnabledProperty =
        AvaloniaProperty.Register<DialogWindow, bool>(nameof(IsPrimaryButtonEnabled), true);

    public static readonly StyledProperty<bool> IsSecondaryButtonEnabledProperty =
        AvaloniaProperty.Register<DialogWindow, bool>(nameof(IsSecondaryButtonEnabled), true);

    /// <summary>Optional content pinned to the left of the footer, opposite the dialog buttons.</summary>
    public static readonly StyledProperty<object?> FooterContentProperty =
        AvaloniaProperty.Register<DialogWindow, object?>(nameof(FooterContent));

    private readonly Border _card;
    private readonly TextBlock _titleBlock;
    private readonly ContentControl _bodyHost;
    private readonly ContentControl _footerHost;
    private readonly StackPanel _buttonRow;
    private readonly Button _primaryButton;
    private readonly Button _secondaryButton;
    private readonly Button _closeButton;

    static DialogWindow()
    {
        DialogBodyProperty.Changed.AddClassHandler<DialogWindow>((dialog, _) => dialog.SyncBody());
        FooterContentProperty.Changed.AddClassHandler<DialogWindow>((dialog, _) => dialog.SyncFooter());
        PrimaryButtonTextProperty.Changed.AddClassHandler<DialogWindow>((dialog, _) => dialog.SyncButtons());
        SecondaryButtonTextProperty.Changed.AddClassHandler<DialogWindow>((dialog, _) => dialog.SyncButtons());
        CloseButtonTextProperty.Changed.AddClassHandler<DialogWindow>((dialog, _) => dialog.SyncButtons());
        IsPrimaryButtonEnabledProperty.Changed.AddClassHandler<DialogWindow>((dialog, _) => dialog.SyncButtons());
        IsSecondaryButtonEnabledProperty.Changed.AddClassHandler<DialogWindow>((dialog, _) => dialog.SyncButtons());
        TitleProperty.Changed.AddClassHandler<DialogWindow>((dialog, _) => dialog.SyncTitle());
    }

    public DialogWindow()
    {
        WindowDecorations = WindowDecorations.None;
        CanResize = false;
        ShowInTaskbar = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        MinWidth = 300;
        MaxWidth = 960;
        MaxHeight = 860;
        Background = Brushes.Transparent;

        _titleBlock = new TextBlock
        {
            FontSize = 17,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap
        };
        _titleBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        _titleBlock.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(_titleBlock).Properties.IsLeftButtonPressed)
            {
                BeginMoveDrag(e);
                e.Handled = true;
            }
        };

        _bodyHost = new ContentControl();

        _footerHost = new ContentControl
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 12, 0),
            IsVisible = false
        };

        _primaryButton = new Button { MinWidth = 84 };
        _primaryButton.SetResourceReference(Control.ThemeProperty, "AccentButtonStyle");
        _primaryButton.Click += OnPrimaryClick;

        _secondaryButton = new Button { MinWidth = 84 };
        _secondaryButton.Click += OnSecondaryClick;

        _closeButton = new Button { MinWidth = 84 };
        _closeButton.Click += OnCloseClick;

        _buttonRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        _buttonRow.Children.Add(_secondaryButton);
        _buttonRow.Children.Add(_primaryButton);
        _buttonRow.Children.Add(_closeButton);

        var footer = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("*,Auto") };
        footer.Children.Add(_footerHost);
        Grid.SetColumn(_buttonRow, 1);
        footer.Children.Add(_buttonRow);

        var root = new StackPanel { Spacing = 16 };
        root.Children.Add(_titleBlock);
        root.Children.Add(_bodyHost);
        root.Children.Add(footer);

        _card = new Border
        {
            Child = root,
            Padding = new Thickness(20),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            ClipToBounds = true
        };
        _card.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        _card.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");

        Content = _card;

        Opened += (_, _) => RefreshMaterial();
        ActualThemeVariantChanged += (_, _) => RefreshMaterial();

        KeyDown += OnKeyDown;

        SyncTitle();
        SyncButtons();
        SyncBody();
        SyncFooter();
    }

    /// <summary>The dialog content. Equivalent to the ContentDialog's implicit content.</summary>
    public object? DialogBody
    {
        get => GetValue(DialogBodyProperty);
        set => SetValue(DialogBodyProperty, value);
    }

    /// <summary>Optional content pinned to the left of the footer, opposite the dialog buttons.</summary>
    public object? FooterContent
    {
        get => GetValue(FooterContentProperty);
        set => SetValue(FooterContentProperty, value);
    }

    public string? PrimaryButtonText
    {
        get => GetValue(PrimaryButtonTextProperty);
        set => SetValue(PrimaryButtonTextProperty, value);
    }

    public string? SecondaryButtonText
    {
        get => GetValue(SecondaryButtonTextProperty);
        set => SetValue(SecondaryButtonTextProperty, value);
    }

    public string? CloseButtonText
    {
        get => GetValue(CloseButtonTextProperty);
        set => SetValue(CloseButtonTextProperty, value);
    }

    public bool IsPrimaryButtonEnabled
    {
        get => GetValue(IsPrimaryButtonEnabledProperty);
        set => SetValue(IsPrimaryButtonEnabledProperty, value);
    }

    public bool IsSecondaryButtonEnabled
    {
        get => GetValue(IsSecondaryButtonEnabledProperty);
        set => SetValue(IsSecondaryButtonEnabledProperty, value);
    }

    public ContentDialogButton DefaultButton { get; set; } = ContentDialogButton.None;

    /// <summary>Result passed to the caller of <see cref="ShowAsync"/>.</summary>
    public ContentDialogResult Result { get; protected set; } = ContentDialogResult.None;

    public event EventHandler<ContentDialogButtonClickEventArgs>? PrimaryButtonClick;
    public event EventHandler<ContentDialogButtonClickEventArgs>? SecondaryButtonClick;
    public event EventHandler? CloseButtonClick;

    /// <summary>Reapplies the window material and rounded corners (theme/material previews).</summary>
    public void RefreshMaterial() => ThemeService.ApplyDialogMaterial(this, _card);

    /// <summary>Shows the dialog modally. Falls back to the application shell as owner.</summary>
    public async Task<ContentDialogResult> ShowAsync(Window? owner = null)
    {
        owner ??= App.Shell;
        if (owner == null)
        {
            Log.Error($"Cannot show {GetType().Name} because no owner window is available.");
            return ContentDialogResult.None;
        }

        ThemeService.ApplyDialogTheme(this);
        await ShowDialog<bool>(owner);
        return Result;
    }

    /// <summary>Validates the primary action; set <see cref="ContentDialogButtonClickEventArgs.Cancel"/> to keep the dialog open.</summary>
    protected virtual void OnPrimaryButtonClick(ContentDialogButtonClickEventArgs args)
    {
        PrimaryButtonClick?.Invoke(this, args);
    }

    protected virtual void OnSecondaryButtonClick(ContentDialogButtonClickEventArgs args)
    {
        SecondaryButtonClick?.Invoke(this, args);
    }

    protected void CloseWith(ContentDialogResult result)
    {
        Result = result;
        Close();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        CloseButtonClick?.Invoke(this, EventArgs.Empty);
        CloseWith(ContentDialogResult.None);
    }

    private void OnPrimaryClick(object? sender, RoutedEventArgs e)
    {
        var args = new ContentDialogButtonClickEventArgs();
        OnPrimaryButtonClick(args);
        if (args.Cancel)
        {
            return;
        }

        CloseWith(ContentDialogResult.Primary);
    }

    private void OnSecondaryClick(object? sender, RoutedEventArgs e)
    {
        var args = new ContentDialogButtonClickEventArgs();
        OnSecondaryButtonClick(args);
        if (args.Cancel)
        {
            return;
        }

        CloseWith(ContentDialogResult.Secondary);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CloseButtonClick?.Invoke(this, EventArgs.Empty);
            CloseWith(ContentDialogResult.None);
            e.Handled = true;
            return;
        }

        if (e.Key != Key.Enter || DefaultButton != ContentDialogButton.Primary)
        {
            return;
        }

        if (FocusManager?.GetFocusedElement() is TextBox or NumericUpDown)
        {
            return;
        }

        OnPrimaryClick(this, e);
        e.Handled = true;
    }

    private void SyncTitle()
    {
        _titleBlock.Text = Title;
        _titleBlock.IsVisible = !string.IsNullOrEmpty(Title);
    }

    private void SyncBody()
    {
        _bodyHost.Content = DialogBody;
    }

    private void SyncFooter()
    {
        _footerHost.Content = FooterContent;
        _footerHost.IsVisible = FooterContent != null;
    }

    private void SyncButtons()
    {
        _primaryButton.Content = PrimaryButtonText;
        _primaryButton.IsVisible = !string.IsNullOrEmpty(PrimaryButtonText);
        _primaryButton.IsEnabled = IsPrimaryButtonEnabled;

        _secondaryButton.Content = SecondaryButtonText;
        _secondaryButton.IsVisible = !string.IsNullOrEmpty(SecondaryButtonText);
        _secondaryButton.IsEnabled = IsSecondaryButtonEnabled;

        _closeButton.Content = CloseButtonText;
        _closeButton.IsVisible = !string.IsNullOrEmpty(CloseButtonText);

        _buttonRow.IsVisible = _primaryButton.IsVisible || _secondaryButton.IsVisible || _closeButton.IsVisible;
    }
}
