using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using MobaDesk.Models;
using MobaDesk.Services;

namespace MobaDesk;

public partial class App : Application
{
    public static ProfileStore ProfileStore { get; } = new();

    public static AppSettings Settings { get; set; } = AppSettings.Load();

    public static MainWindow? Shell { get; private set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Directory.CreateDirectory(AppPaths.WebViewDataDirectory);
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", AppPaths.WebViewDataDirectory);

        Localization.SetLanguage(Settings.Language, notify: false);
        SshAuth.HostKeyVerifier = HostKeyVerifier.Verify;

        Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
            Log.Error("Unhandled UI exception\n" + e.Exception);

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Error("Unhandled exception", e.ExceptionObject as Exception);

        ProfileStore.Load();
        Log.Info("MobaDesk started.");

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Shell = new MainWindow();
            desktop.MainWindow = Shell;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
