using AriaDownloader.App.ViewModels;
using AriaDownloader.App.Helpers;
using AriaDownloader.Core.Diagnostics;
using AriaDownloader.Core.Settings;
using Microsoft.UI.Xaml;

namespace AriaDownloader.App;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
        UnhandledException += (_, args) =>
        {
            AppLog.Error("未处理异常", args.Exception);
        };
    }

    public static ShellViewModel Shell { get; private set; } = null!;

    public static Window? MainWindow { get; private set; }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        if (!SingleInstance.TryAcquire())
        {
            // Another copy is running: ask it to show its window and leave. The
            // mutex already guarantees we never start a second engine.
            SingleInstance.SignalExisting();
            Exit();
            return;
        }

        var settings = AppSettings.Load();
        if (!File.Exists(AppSettings.SettingsPath))
        {
            // Persist the generated RPC token and default paths on first run so
            // later launches (and the logs) refer to the same configuration.
            settings.Save();
        }

        AppLog.Configure(settings.LogsDirectory);
        AppLog.Info($"应用启动，数据目录 {AppSettings.DataDirectory}");

        Shell = new ShellViewModel(settings);
        NotificationService.TryRegister();
        MainWindow = new MainWindow();
        MainWindow.Activate();
        ApplyTheme(settings.Theme);

        SingleInstance.StartListening(() =>
        {
            if (MainWindow is MainWindow window)
            {
                window.DispatcherQueue.TryEnqueue(window.ShowAndActivate);
            }
        });

        await Shell.InitializeAsync();
    }

    public static void ApplyTheme(string theme)
    {
        if (MainWindow?.Content is not FrameworkElement root)
        {
            return;
        }

        root.RequestedTheme = theme switch
        {
            "Light" => ElementTheme.Light,
            "Dark" => ElementTheme.Dark,
            _ => ElementTheme.Default
        };
    }
}
