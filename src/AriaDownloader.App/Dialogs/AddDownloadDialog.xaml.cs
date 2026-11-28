using System.Globalization;
using AriaDownloader.App.Helpers;
using AriaDownloader.App.Views;
using AriaDownloader.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace AriaDownloader.App.Dialogs;

public sealed partial class AddDownloadDialog : ContentDialog
{
    private bool _probing;
    private string? _clipboardText;
    private string? _clipboardPrefill;

    public AddDownloadDialog()
    {
        InitializeComponent();

        var settings = App.Shell.Settings;
        DirBox.Text = settings.DownloadDirectory;
        SplitBox.Value = settings.Split;
        PauseMetadataBox.IsChecked = settings.PauseMetadata;
        ProxyModeBox.SelectedIndex = 0;
        ProxyKindBox.SelectedIndex = 0;
    }

    public IReadOnlyList<string> Urls { get; private set; } = Array.Empty<string>();

    public string? TorrentPath { get; private set; }

    public string Directory
    {
        get
        {
            var value = DirBox.Text?.Trim();
            return string.IsNullOrWhiteSpace(value) ? App.Shell.Settings.DownloadDirectory : value!;
        }
    }

    public int Split => double.IsNaN(SplitBox.Value)
        ? 64
        : (int)Math.Clamp(SplitBox.Value, 1, 64);

    public long SpeedLimitBytes
    {
        get
        {
            var kib = double.IsNaN(LimitBox.Value) ? 0 : Math.Max(0, LimitBox.Value);
            return (long)(kib * 1024);
        }
    }

    public bool PauseMetadata => PauseMetadataBox.IsChecked == true;

    /// <summary>null follows the global proxy, an empty string bypasses it.</summary>
    public string? TaskProxyUri => ProxyMode switch
    {
        "direct" => string.Empty,
        "custom" => AppSettings.BuildProxyUri(
            SelectedProxyKind(),
            ProxyHostBox.Text,
            ToPort(ProxyPortBox.Value, SelectedProxyKind() == AppSettings.ProxySocks5 ? 1080 : 8080)),
        _ => null
    };

    public string? TaskProxyUsername => ProxyMode == "custom" ? ProxyUserBox.Text?.Trim() : null;

    public string? TaskProxyPassword => ProxyMode == "custom" ? ProxyPasswordBox.Password : null;

    private string ProxyMode
        => (ProxyModeBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "inherit";

    private string SelectedProxyKind()
        => (ProxyKindBox.SelectedItem as ComboBoxItem)?.Tag as string ?? AppSettings.ProxyHttp;

    private void ProxyMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (CustomProxyPanel is null)
        {
            return;
        }

        CustomProxyPanel.Visibility = ProxyMode == "custom" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        ValidationBar.IsOpen = false;

        if (ProxyMode == "custom" && string.IsNullOrEmpty(TaskProxyUri))
        {
            args.Cancel = true;
            ShowValidation("请填写自定义代理的服务器地址与端口。");
            return;
        }

        if (!string.IsNullOrWhiteSpace(TorrentPath))
        {
            return;
        }

        // The box is prefilled from the clipboard, but an emptied box still
        // falls back to that clipboard text (the "leave it blank" default).
        var text = string.IsNullOrWhiteSpace(UrlBox.Text) ? _clipboardText : UrlBox.Text;
        var urls = DownloadsPage.ParseUrls(text);
        if (urls.Count == 0)
        {
            args.Cancel = true;
            ShowValidation("请输入至少一个链接，或选择一个 .torrent 文件。");
            return;
        }

        Urls = urls;
    }

    /// <summary>Fills the link box from the clipboard once the dialog is on screen.</summary>
    private void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        if (!string.IsNullOrWhiteSpace(UrlBox.Text) || !string.IsNullOrWhiteSpace(TorrentPath))
        {
            return;
        }

        var text = ClipboardText.TryRead();
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var urls = DownloadsPage.ParseUrls(text).Where(IsStandardLink).ToList();
        if (urls.Count == 0)
        {
            return;
        }

        _clipboardText = text.Trim();
        _clipboardPrefill = string.Join(Environment.NewLine, urls);
        UrlBox.Text = _clipboardPrefill;
        ClipboardHint.Text = $"已从剪贴板填入 {urls.Count} 个链接，可直接开始下载";
        ClipboardPanel.Visibility = Visibility.Visible;
    }

    private void ClearClipboard_Click(object sender, RoutedEventArgs e)
    {
        _clipboardText = null;
        _clipboardPrefill = null;
        UrlBox.Text = string.Empty;
        ClipboardPanel.Visibility = Visibility.Collapsed;
        UrlBox.Focus(FocusState.Programmatic);
    }

    private static bool IsStandardLink(string url)
    {
        if (url.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("ed2k:", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("thunder://", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
               uri.Scheme is "http" or "https" or "ftp" or "sftp";
    }

    private static int ToPort(double value, int fallback)
    {
        if (double.IsNaN(value))
        {
            return fallback;
        }

        var port = (int)Math.Clamp(value, 1, 65535);
        return port is > 0 and <= 65535 ? port : fallback;
    }

    private void ShowValidation(string message)
    {
        ValidationBar.Message = message;
        ValidationBar.IsOpen = true;
    }

    private async void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FolderPicker
            {
                SuggestedStartLocation = PickerLocationId.Downloads
            };
            picker.FileTypeFilter.Add("*");

            var window = App.MainWindow;
            if (window is not null)
            {
                WinRT.Interop.InitializeWithWindow.Initialize(
                    picker, WinRT.Interop.WindowNative.GetWindowHandle(window));
            }

            var folder = await picker.PickSingleFolderAsync();
            if (folder is not null)
            {
                DirBox.Text = folder.Path;
            }
        }
        catch (Exception ex)
        {
            ShowValidation("打开文件夹选择器失败：" + ex.Message);
        }
    }

    private async void PickTorrent_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.Downloads
            };
            picker.FileTypeFilter.Add(".torrent");

            var window = App.MainWindow;
            if (window is not null)
            {
                WinRT.Interop.InitializeWithWindow.Initialize(
                    picker, WinRT.Interop.WindowNative.GetWindowHandle(window));
            }

            var file = await picker.PickSingleFileAsync();
            if (file is null)
            {
                return;
            }

            TorrentPath = file.Path;
            TorrentLabel.Text = "种子文件：" + file.Path;
            TorrentLabel.Visibility = Visibility.Visible;
            ValidationBar.IsOpen = false;
        }
        catch (Exception ex)
        {
            ShowValidation("选择种子文件失败：" + ex.Message);
        }
    }

    private async void Probe_Click(object sender, RoutedEventArgs e)
    {
        if (_probing)
        {
            return;
        }

        var urls = DownloadsPage.ParseUrls(UrlBox.Text);
        if (urls.Count == 0)
        {
            ProbeText.Text = "请先输入链接。";
            return;
        }

        _probing = true;
        ProbeButton.IsEnabled = false;
        ProbeText.Text = "正在预检…";
        try
        {
            ProbeText.Text = await App.Shell.ProbeAsync(urls[0]);
        }
        catch (Exception ex)
        {
            ProbeText.Text = "预检失败：" + ex.Message;
        }
        finally
        {
            _probing = false;
            ProbeButton.IsEnabled = true;
        }
    }

    private void UrlBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(TorrentPath))
        {
            TorrentPath = null;
            TorrentLabel.Visibility = Visibility.Collapsed;
        }

        if (_clipboardPrefill is not null && UrlBox.Text != _clipboardPrefill)
        {
            // The user typed or pasted their own link; stop advertising the
            // clipboard default.
            ClipboardPanel.Visibility = Visibility.Collapsed;
        }
    }
}
