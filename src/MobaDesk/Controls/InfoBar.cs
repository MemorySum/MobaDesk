using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FluentIcons.Avalonia;
using FluentIcons.Common;

namespace MobaDesk.Controls;

public enum InfoBarSeverity
{
    Informational,
    Success,
    Warning,
    Error
}

/// <summary>
/// Small inline notification banner. Replaces the WinUI <c>InfoBar</c> with a
/// self-contained control so no templating package is required.
/// </summary>
public class InfoBar : Border
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<InfoBar, string?>(nameof(Title));

    public static readonly StyledProperty<string?> MessageProperty =
        AvaloniaProperty.Register<InfoBar, string?>(nameof(Message));

    public static readonly StyledProperty<InfoBarSeverity> SeverityProperty =
        AvaloniaProperty.Register<InfoBar, InfoBarSeverity>(nameof(Severity), InfoBarSeverity.Informational);

    public static readonly StyledProperty<bool> IsOpenProperty =
        AvaloniaProperty.Register<InfoBar, bool>(nameof(IsOpen));

    public static readonly StyledProperty<bool> IsClosableProperty =
        AvaloniaProperty.Register<InfoBar, bool>(nameof(IsClosable), true);

    public static readonly StyledProperty<object?> ActionButtonProperty =
        AvaloniaProperty.Register<InfoBar, object?>(nameof(ActionButton));

    private readonly Border _indicator;
    private readonly TextBlock _titleBlock;
    private readonly TextBlock _messageBlock;
    private readonly Button _closeButton;
    private readonly ContentControl _actionHost;

    static InfoBar()
    {
        IsOpenProperty.Changed.AddClassHandler<InfoBar>((bar, _) => bar.IsVisible = bar.IsOpen);
        SeverityProperty.Changed.AddClassHandler<InfoBar>((bar, _) => bar.ApplySeverity());
        TitleProperty.Changed.AddClassHandler<InfoBar>((bar, _) => bar.ApplyText());
        MessageProperty.Changed.AddClassHandler<InfoBar>((bar, _) => bar.ApplyText());
        IsClosableProperty.Changed.AddClassHandler<InfoBar>((bar, _) => bar.ApplyCloseButton());
        ActionButtonProperty.Changed.AddClassHandler<InfoBar>((bar, _) => bar._actionHost.Content = bar.ActionButton);
    }

    public InfoBar()
    {
        CornerRadius = new CornerRadius(6);
        BorderThickness = new Thickness(1);
        Padding = new Thickness(10, 8, 8, 8);
        IsVisible = false;

        _indicator = new Border
        {
            Width = 3,
            CornerRadius = new CornerRadius(2),
            Margin = new Thickness(0, 0, 10, 0)
        };

        _titleBlock = new TextBlock
        {
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap
        };

        _messageBlock = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.9
        };

        _closeButton = new Button
        {
            Content = new SymbolIcon { Symbol = Symbol.Dismiss, FontSize = 12 },
            Width = 24,
            Height = 24,
            Padding = new Thickness(0),
            MinWidth = 24,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0)
        };
        _closeButton.Click += (_, _) => IsOpen = false;

        _actionHost = new ContentControl
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0)
        };

        var text = new StackPanel { Spacing = 2 };
        text.Children.Add(_titleBlock);
        text.Children.Add(_messageBlock);

        var grid = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("Auto,*,Auto,Auto") };
        Grid.SetColumn(_indicator, 0);
        Grid.SetColumn(text, 1);
        Grid.SetColumn(_actionHost, 2);
        Grid.SetColumn(_closeButton, 3);
        grid.Children.Add(_indicator);
        grid.Children.Add(text);
        grid.Children.Add(_actionHost);
        grid.Children.Add(_closeButton);

        Child = grid;
        ApplySeverity();
        ApplyText();
        ApplyCloseButton();
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Message
    {
        get => GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    public InfoBarSeverity Severity
    {
        get => GetValue(SeverityProperty);
        set => SetValue(SeverityProperty, value);
    }

    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public bool IsClosable
    {
        get => GetValue(IsClosableProperty);
        set => SetValue(IsClosableProperty, value);
    }

    public object? ActionButton
    {
        get => GetValue(ActionButtonProperty);
        set => SetValue(ActionButtonProperty, value);
    }

    private void ApplySeverity()
    {
        var color = Severity switch
        {
            InfoBarSeverity.Success => Color.FromArgb(0x33, 0x34, 0xD3, 0x99),
            InfoBarSeverity.Warning => Color.FromArgb(0x33, 0xFB, 0xBF, 0x24),
            InfoBarSeverity.Error => Color.FromArgb(0x33, 0xF8, 0x71, 0x71),
            _ => Color.FromArgb(0x33, 0x38, 0xBD, 0xF8)
        };

        var accent = Severity switch
        {
            InfoBarSeverity.Success => Color.FromArgb(255, 0x34, 0xD3, 0x99),
            InfoBarSeverity.Warning => Color.FromArgb(255, 0xFB, 0xBF, 0x24),
            InfoBarSeverity.Error => Color.FromArgb(255, 0xF8, 0x71, 0x71),
            _ => Color.FromArgb(255, 0x38, 0xBD, 0xF8)
        };

        Background = new SolidColorBrush(color);
        BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, accent.R, accent.G, accent.B));
        _indicator.Background = new SolidColorBrush(accent);
    }

    private void ApplyText()
    {
        var title = string.IsNullOrEmpty(Title) ? null : Title;
        _titleBlock.Text = title;
        _titleBlock.IsVisible = title != null;
        _messageBlock.Text = Message;
        _messageBlock.IsVisible = !string.IsNullOrEmpty(Message);
    }

    private void ApplyCloseButton()
    {
        _closeButton.IsVisible = IsClosable;
    }
}
