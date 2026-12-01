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
        var startHidden = ShouldStartHidden();

        if (!SingleInstance.TryAcquire())
        {
            // Another copy is running: ask it to show its window and leave. The
            // mutex already guarantees we never start a second engine. A
            // startup-task launch must not steal focus from that instance.
            if (!startHidden)
            {
                SingleInstance.SignalExisting();
            }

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
        AppLog.Info(startHidden ? "启动方式：托盘（开机启动或 --minimized）" : "启动方式：主窗口");

        if (settings.StartWithWindows)
        {
            var enabled = await StartupRegistration.EnsureEnabledAsync();
            AppLog.Info(enabled ? "开机启动已启用" : "开机启动未能启用");
            AppLog.Info("开机启动状态 " + await StartupRegistration.DescribeStateAsync());
        }

        Shell = new ShellViewModel(settings);
        NotificationService.TryRegister();
        var window = new MainWindow();
        MainWindow = window;

        // A startup-task launch has no user in front of the screen: keep the
        // window in the tray but let the engine start and resume the session.
        if (!startHidden || !window.StartHidden())
        {
            window.Activate();
        }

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

    /// <summary>
    /// Startup-task launches stay in the tray. <c>--minimized</c> is the
    /// equivalent switch for the unpackaged build and for manual testing.
    /// </summary>
    private static bool ShouldStartHidden()
    {
        if (Environment.GetCommandLineArgs().Any(arg =>
                string.Equals(arg, "--minimized", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (!StartupRegistration.IsPackaged)
        {
            // AppInstance requires package identity; querying it unpackaged throws.
            return false;
        }

        try
        {
            var kind = Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent()
                .GetActivatedEventArgs().Kind;
            AppLog.Info("激活类型 " + kind);
            return kind == Microsoft.Windows.AppLifecycle.ExtendedActivationKind.StartupTask;
        }
        catch (Exception ex)
        {
            AppLog.Warn("无法读取激活类型", ex);
            return false;
        }
    }
}
