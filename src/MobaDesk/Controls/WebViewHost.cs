using Avalonia;
using Avalonia.Media;
using MobaDesk.Services;
using NativeWebView.Core;
using NativeWebViewControl = NativeWebView.Controls.NativeWebView;

namespace MobaDesk.Controls;

/// <summary>
/// Hosts the terminal/editor pages in the platform-native web engine through NativeWebView
/// (WebView2 on Windows, WKWebView on macOS, WebKitGTK on Linux). The pages are served from a
/// loopback HTTP server because native web views do not offer WebView2's virtual host mapping.
/// </summary>
public sealed class WebViewHost : NativeWebViewControl
{
    public static readonly StyledProperty<Color> DefaultBackgroundColorProperty =
        AvaloniaProperty.Register<WebViewHost, Color>(nameof(DefaultBackgroundColor),
            Color.FromArgb(255, 255, 255, 255));

    private AssetServer? _assets;
    private bool _messageHandlerAttached;

    public WebViewHost()
    {
        NativeWebViewRuntime.EnsureCurrentPlatformRegistered();
        InstanceConfiguration.EnvironmentOptions.UserDataFolder = AppPaths.WebViewDataDirectory;
        InstanceConfiguration.ControllerOptions.ProfileName = "MobaDesk";
    }

    /// <summary>Raised with the JSON/text payload posted by the page.</summary>
    public event EventHandler<string>? MessageReceived;

    public bool IsReady => IsInitialized;

    public double ViewWidth => Bounds.Width;

    public double ViewHeight => Bounds.Height;

    public Color DefaultBackgroundColor
    {
        get => GetValue(DefaultBackgroundColorProperty);
        set => SetValue(DefaultBackgroundColorProperty, value);
    }

    public async Task PrepareAsync()
    {
        if (!IsInitialized)
        {
            await InitializeAsync();
        }

        if (!_messageHandlerAttached)
        {
            WebMessageReceived += (_, e) =>
                MessageReceived?.Invoke(this, e.Message ?? e.Json ?? string.Empty);
            _messageHandlerAttached = true;
        }

        _assets ??= AssetServer.Start(AppPaths.AssetsDirectory);
    }

    public void NavigateAsset(string relativePath)
    {
        _assets ??= AssetServer.Start(AppPaths.AssetsDirectory);
        Navigate(_assets.GetUrl(relativePath));
    }

    public void Close()
    {
        var assets = _assets;
        _assets = null;
        if (assets != null)
        {
            _ = assets.DisposeAsync();
        }

        Dispose();
    }
}
