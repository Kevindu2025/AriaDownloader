using System.Runtime.InteropServices;
using AriaDownloader.App.Helpers;
using AriaDownloader.App.ViewModels;
using AriaDownloader.App.Views;
using AriaDownloader.Core.Diagnostics;
using AriaDownloader.Core.Settings;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AriaDownloader.App;

public sealed partial class MainWindow : Window
{
    private TrayIcon? _tray;
    private bool _shutdownStarted;
    private bool _exitRequested;

    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        try
        {
            AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
            AppWindow.Resize(new Windows.Graphics.SizeInt32(1180, 780));
        }
        catch (Exception ex)
        {
            AppLog.Warn("无法设置窗口图标或尺寸", ex);
        }

        AppWindow.Closing += OnClosing;
        ContentFrame.Navigate(typeof(DownloadsPage));
        CreateTrayIcon();
    }

    public ShellViewModel Shell => App.Shell;

    private void CreateTrayIcon()
    {
        try
        {
            var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
            _tray = new TrayIcon(
                handle,
                Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"),
                "AriaDownloader")
            {
                OnShow = ShowAndActivate,
                OnExit = () => _ = ExitAsync(),
                OnTogglePause = () => _ = TogglePauseAsync()
            };

            _tray.AddCommand(1, "显示主窗口");
            _tray.AddCommand(2, "全部暂停 / 继续");
            _tray.AddCommand(3, "-");
            _tray.AddCommand(4, "退出");
        }
        catch (Exception ex)
        {
            AppLog.Warn("创建托盘图标失败，将不会最小化到托盘", ex);
            _tray = null;
        }
    }

    private async Task TogglePauseAsync()
    {
        if (Shell.VisibleDownloads.Count > 0 &&
            Shell.VisibleDownloads.All(item => item.Snapshot?.Phase == Core.Downloads.DownloadPhase.Paused))
        {
            await Shell.ResumeAllAsync();
        }
        else
        {
            await Shell.PauseAllAsync();
        }
    }

    /// <summary>Shows the window, restoring it if minimized, and brings it to the front.</summary>
    public void ShowAndActivate()
    {
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);

        if (!AppWindow.IsVisible)
        {
            AppWindow.Show();
        }

        ShowWindow(handle, SwRestore);
        Activate();
        SetForegroundWindow(handle);
    }

    private void HideToTray()
    {
        AppWindow.Hide();
        _tray?.SetTooltip($"AriaDownloader · {Shell.ActiveCountText} 个进行中");
    }

    /// <summary>
    /// Hides the window and keeps the app in the tray (used for startup-task
    /// launches). Returns false when no tray icon exists, so a startup launch
    /// is never left without a way back to the UI.
    /// </summary>
    public bool StartHidden()
    {
        if (_tray is null)
        {
            return false;
        }

        HideToTray();
        return true;
    }

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not NavigationViewItem item || item.Tag is not string tag)
        {
            return;
        }

        if (tag == "settings")
        {
            if (ContentFrame.CurrentSourcePageType != typeof(SettingsPage))
            {
                ContentFrame.Navigate(typeof(SettingsPage));
            }

            return;
        }

        if (ContentFrame.CurrentSourcePageType != typeof(DownloadsPage))
        {
            ContentFrame.Navigate(typeof(DownloadsPage));
        }

        App.Shell.SetFilter(tag);
    }

    private async void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_shutdownStarted)
        {
            return;
        }

        if (!_exitRequested && _tray is not null &&
            Shell.Settings.ExitBehavior == AppSettings.ExitTray)
        {
            args.Cancel = true;
            HideToTray();
            return;
        }

        args.Cancel = true;
        await ExitAsync();
    }

    public async Task ExitAsync()
    {
        if (_shutdownStarted)
        {
            return;
        }

        _shutdownStarted = true;
        _exitRequested = true;

        // "直接退出" leaves the engine downloading; the other two modes end it.
        // An explicit tray-menu exit in "驻留后台" is a real quit, so it stops
        // the engine too.
        var stopEngine = Shell.Settings.ExitBehavior != AppSettings.ExitDetach;

        try
        {
            await App.Shell.ShutdownAsync(stopEngine);
        }
        catch (Exception ex)
        {
            AppLog.Error("关闭引擎时出错", ex);
        }

        _tray?.Dispose();
        _tray = null;
        SingleInstance.StopListening();

        AppWindow.Closing -= OnClosing;
        if (!AppWindow.IsVisible)
        {
            AppWindow.Show();
        }

        Close();
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    private const int SwRestore = 9;
}
