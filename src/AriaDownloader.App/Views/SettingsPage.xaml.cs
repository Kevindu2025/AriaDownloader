using AriaDownloader.App.Helpers;
using AriaDownloader.App.ViewModels;
using AriaDownloader.Core.Diagnostics;
using AriaDownloader.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace AriaDownloader.App.Views;

public sealed partial class SettingsPage : Page
{
    public SettingsPage()
    {
        InitializeComponent();
        LoadSettings();
    }

    public ShellViewModel Shell => App.Shell;

    private void LoadSettings()
    {
        var settings = App.Shell.Settings;

        DirBox.Text = settings.DownloadDirectory;
        ConcurrentBox.Value = settings.MaxConcurrentDownloads;
        SplitBox.Value = settings.Split;
        SeedBox.Value = settings.SeedTimeMinutes;
        DownloadLimitBox.Value = settings.MaxOverallDownloadLimit / 1024.0;
        UploadLimitBox.Value = settings.MaxOverallUploadLimit / 1024.0;
        ResumeSwitch.IsOn = settings.AutoResumeSession;
        NotifySwitch.IsOn = settings.NotifyOnComplete;
        PauseMetadataSwitch.IsOn = settings.PauseMetadata;
        StartWithWindowsSwitch.IsOn = settings.StartWithWindows;
        ExitBehaviorBox.SelectedIndex = settings.ExitBehavior switch
        {
            AppSettings.ExitTray => 0,
            AppSettings.ExitDetach => 1,
            _ => 2
        };
        EnginePathBox.Text = settings.EnginePath;

        ThemeBox.SelectedIndex = settings.Theme switch
        {
            "Light" => 1,
            "Dark" => 2,
            _ => 0
        };

        ProxyTypeBox.SelectedIndex = settings.ProxyType switch
        {
            AppSettings.ProxyHttp => 1,
            AppSettings.ProxySocks5 => 2,
            _ => 0
        };
        ProxyHostBox.Text = settings.ProxyHost;
        ProxyPortBox.Value = settings.ProxyPort;
        ProxyUserBox.Text = settings.ProxyUsername;
        ProxyPasswordBox.Password = settings.ProxyPassword;
        ProxyBypassBox.Text = settings.ProxyBypass;
        UpdateProxyFields();
    }

    private void ApplyToSettings()
    {
        var settings = App.Shell.Settings;

        settings.DownloadDirectory = string.IsNullOrWhiteSpace(DirBox.Text)
            ? AppSettings.DefaultDownloadDirectory()
            : DirBox.Text.Trim();
        settings.MaxConcurrentDownloads = ToInt(ConcurrentBox.Value, 5, 1, 16);
        settings.Split = ToInt(SplitBox.Value, 64, 1, 64);
        settings.MaxConnectionPerServer = settings.Split;
        settings.SeedTimeMinutes = ToInt(SeedBox.Value, 0, 0, 100000);
        settings.MaxOverallDownloadLimit = ToBytesPerSecond(DownloadLimitBox.Value);
        settings.MaxOverallUploadLimit = ToBytesPerSecond(UploadLimitBox.Value);
        settings.AutoResumeSession = ResumeSwitch.IsOn;
        settings.NotifyOnComplete = NotifySwitch.IsOn;
        settings.PauseMetadata = PauseMetadataSwitch.IsOn;
        settings.StartWithWindows = StartWithWindowsSwitch.IsOn;
        settings.ExitBehavior =
            (ExitBehaviorBox.SelectedItem as ComboBoxItem)?.Tag as string ?? AppSettings.ExitStop;
        settings.CloseToTray = settings.ExitBehavior == AppSettings.ExitTray;
        settings.EnginePath = EnginePathBox.Text?.Trim() ?? string.Empty;
        settings.Theme = (ThemeBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "Default";

        settings.ProxyType = SelectedProxyType();
        settings.ProxyHost = ProxyHostBox.Text?.Trim() ?? string.Empty;
        settings.ProxyPort = ToInt(ProxyPortBox.Value, settings.ProxyType == AppSettings.ProxySocks5 ? 1080 : 8080, 1, 65535);
        settings.ProxyUsername = ProxyUserBox.Text?.Trim() ?? string.Empty;
        settings.ProxyPassword = ProxyPasswordBox.Password;
        settings.ProxyBypass = ProxyBypassBox.Text?.Trim() ?? string.Empty;
    }

    private string SelectedProxyType()
        => (ProxyTypeBox.SelectedItem as ComboBoxItem)?.Tag as string ?? AppSettings.ProxyNone;

    private void ProxyType_Changed(object sender, SelectionChangedEventArgs e) => UpdateProxyFields();

    private void UpdateProxyFields()
    {
        var enabled = SelectedProxyType() != AppSettings.ProxyNone;
        ProxyHostBox.IsEnabled = enabled;
        ProxyPortBox.IsEnabled = enabled;
        ProxyUserBox.IsEnabled = enabled;
        ProxyPasswordBox.IsEnabled = enabled;
        ProxyBypassBox.IsEnabled = enabled;
        TestProxyButton.IsEnabled = enabled;
        if (!enabled)
        {
            ProxyTestText.Text = string.Empty;
        }
    }

    private async void TestProxy_Click(object sender, RoutedEventArgs e)
    {
        var uri = AppSettings.BuildProxyUri(
            SelectedProxyType(),
            ProxyHostBox.Text,
            ToInt(ProxyPortBox.Value, 8080, 1, 65535));

        if (uri.Length == 0 || !Uri.TryCreate(uri, UriKind.Absolute, out var parsed))
        {
            ProxyTestText.Text = "请填写有效的代理服务器地址。";
            return;
        }

        TestProxyButton.IsEnabled = false;
        ProxyTestText.Text = "正在连接…";
        try
        {
            using var client = new System.Net.Sockets.TcpClient();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await client.ConnectAsync(parsed.Host, parsed.Port, cts.Token);
            ProxyTestText.Text = $"已连通 {parsed.Host}:{parsed.Port}（只检查端口可达，不验证协议与认证）";
        }
        catch (Exception ex)
        {
            ProxyTestText.Text = "连接失败：" + ex.Message;
        }
        finally
        {
            TestProxyButton.IsEnabled = SelectedProxyType() != AppSettings.ProxyNone;
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        ApplyToSettings();
        var restarted = await App.Shell.ApplySettingsAsync();

        var message = restarted
            ? "设置已保存；退出行为已生效，下载引擎已重启"
            : "设置已保存";
        var severity = InfoBarSeverity.Success;

        if (App.Shell.Settings.StartWithWindows)
        {
            if (await StartupRegistration.EnsureEnabledAsync())
            {
                message += "；已设为随 Windows 启动";
            }
            else
            {
                severity = InfoBarSeverity.Warning;
                message += "；但系统未允许开机启动，请在“任务管理器 > 启动应用”中允许 AriaDownloader";
            }
        }
        else if (await StartupRegistration.DisableAsync())
        {
            message += "；已取消随 Windows 启动";
        }
        else
        {
            severity = InfoBarSeverity.Warning;
            message += "；取消开机启动失败，详见日志";
        }

        SettingsBar.Severity = severity;
        SettingsBar.Message = message;
        SettingsBar.IsOpen = true;
        LoadSettings();
    }

    private async void RestartEngine_Click(object sender, RoutedEventArgs e)
    {
        ApplyToSettings();
        App.Shell.Settings.Save();
        await App.Shell.RestartEngineAsync();

        SettingsBar.Severity = App.Shell.IsEngineReady ? InfoBarSeverity.Success : InfoBarSeverity.Warning;
        SettingsBar.Message = App.Shell.IsEngineReady ? "引擎已重启" : "引擎未能启动，请检查路径与日志";
        SettingsBar.IsOpen = true;
    }

    private void OpenLogs_Click(object sender, RoutedEventArgs e)
        => OpenFolder(App.Shell.Settings.LogsDirectory);

    private void OpenData_Click(object sender, RoutedEventArgs e)
        => OpenFolder(AppSettings.DataDirectory);

    private static void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{path}\"")
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            AppLog.Error("无法打开目录 " + path, ex);
        }
    }

    private async void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.Downloads };
            picker.FileTypeFilter.Add("*");
            Initialize(picker);
            var folder = await picker.PickSingleFolderAsync();
            if (folder is not null)
            {
                DirBox.Text = folder.Path;
            }
        }
        catch (Exception ex)
        {
            SettingsBar.Severity = InfoBarSeverity.Error;
            SettingsBar.Message = "选择目录失败：" + ex.Message;
            SettingsBar.IsOpen = true;
        }
    }

    private async void BrowseEngine_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads };
            picker.FileTypeFilter.Add(".exe");
            Initialize(picker);
            var file = await picker.PickSingleFileAsync();
            if (file is not null)
            {
                EnginePathBox.Text = file.Path;
            }
        }
        catch (Exception ex)
        {
            SettingsBar.Severity = InfoBarSeverity.Error;
            SettingsBar.Message = "选择引擎失败：" + ex.Message;
            SettingsBar.IsOpen = true;
        }
    }

    private static void Initialize(object picker)
    {
        var window = App.MainWindow;
        if (window is not null)
        {
            WinRT.Interop.InitializeWithWindow.Initialize(
                picker, WinRT.Interop.WindowNative.GetWindowHandle(window));
        }
    }

    private static int ToInt(double value, int fallback, int min, int max)
    {
        if (double.IsNaN(value))
        {
            return fallback;
        }

        return (int)Math.Clamp(value, min, max);
    }

    private static long ToBytesPerSecond(double kibibytes)
    {
        if (double.IsNaN(kibibytes) || kibibytes <= 0)
        {
            return 0;
        }

        return (long)(kibibytes * 1024);
    }
}
