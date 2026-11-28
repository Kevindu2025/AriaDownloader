using AriaDownloader.App.Dialogs;
using AriaDownloader.App.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace AriaDownloader.App.Views;

public sealed partial class DownloadsPage : Page
{
    private DispatcherQueueTimer? _timer;

    public DownloadsPage()
    {
        InitializeComponent();
    }

    public ShellViewModel Shell => App.Shell;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        if (_timer is null)
        {
            _timer = DispatcherQueue.CreateTimer();
            _timer.Interval = TimeSpan.FromSeconds(1);
            _timer.IsRepeating = true;
            _timer.Tick += async (_, _) =>
            {
                if (App.Shell.IsEngineReady)
                {
                    await App.Shell.RefreshAsync();
                }
            };
        }

        _timer.Start();
        _ = App.Shell.RefreshAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _timer?.Stop();
        base.OnNavigatedFrom(e);
    }

    private static DownloadItemViewModel? ItemOf(object sender)
        => (sender as FrameworkElement)?.DataContext as DownloadItemViewModel;

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new AddDownloadDialog
        {
            XamlRoot = XamlRoot
        };

        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary)
        {
            return;
        }

        try
        {
            if (!string.IsNullOrWhiteSpace(dialog.TorrentPath))
            {
                await Shell.AddTorrentAsync(
                    dialog.TorrentPath!,
                    dialog.Directory,
                    dialog.Split,
                    dialog.SpeedLimitBytes,
                    dialog.PauseMetadata,
                    dialog.TaskProxyUri,
                    dialog.TaskProxyUsername,
                    dialog.TaskProxyPassword);
            }
            else
            {
                await Shell.AddLinksAsync(
                    dialog.Urls,
                    dialog.Directory,
                    dialog.Split,
                    dialog.SpeedLimitBytes,
                    dialog.PauseMetadata,
                    dialog.TaskProxyUri,
                    dialog.TaskProxyUsername,
                    dialog.TaskProxyPassword);
            }
        }
        catch (Exception ex)
        {
            Shell.ShowError("添加任务失败：" + ex.Message);
        }
    }

    private async void PauseAll_Click(object sender, RoutedEventArgs e) => await Shell.PauseAllAsync();

    private async void ResumeAll_Click(object sender, RoutedEventArgs e) => await Shell.ResumeAllAsync();

    private async void Purge_Click(object sender, RoutedEventArgs e) => await Shell.PurgeAsync();

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await Shell.RefreshAsync();

    private async void RestartEngine_Click(object sender, RoutedEventArgs e)
        => await Shell.RestartEngineAsync();

    private void ErrorBar_Close(InfoBar sender, object args) => Shell.DismissError();

    private void NoticeBar_Close(InfoBar sender, object args) => Shell.DismissNotice();

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => Shell.SelectedDownload = DownloadList.SelectedItem as DownloadItemViewModel;

    private async void ItemPause_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item)
        {
            await Shell.PauseAsync(item);
        }
    }

    private async void ItemResume_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item)
        {
            await Shell.ResumeAsync(item);
        }
    }

    private void ItemFolder_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item)
        {
            Shell.OpenDownloadFolder(item);
        }
    }

    private async void ItemDelete_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item)
        {
            await Shell.DeleteAsync(item);
        }
    }

    private void DetailsOpenFolder_Click(object sender, RoutedEventArgs e)
        => Shell.OpenDownloadFolder(Shell.SelectedDownload);

    private void DetailsCopy_Click(object sender, RoutedEventArgs e)
    {
        if (Shell.SelectedDownload is { } item)
        {
            Shell.CopyLink(item);
        }
    }

    private async void DetailsRetry_Click(object sender, RoutedEventArgs e)
    {
        if (Shell.SelectedDownload is { } item)
        {
            await Shell.RetryAsync(item);
        }
    }

    private async void DetailsDelete_Click(object sender, RoutedEventArgs e)
    {
        if (Shell.SelectedDownload is { } item)
        {
            await Shell.DeleteAsync(item);
        }
    }

    private async void DetailsApplySelection_Click(object sender, RoutedEventArgs e)
    {
        if (Shell.SelectedDownload is { } item)
        {
            await Shell.ApplyFileSelectionAsync(item);
        }
    }

    private void Page_DragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems) ||
            e.DataView.Contains(StandardDataFormats.Text))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "添加到下载";
            e.DragUIOverride.IsCaptionVisible = true;
            e.DragUIOverride.IsGlyphVisible = true;
        }
    }

    private async void Page_Drop(object sender, DragEventArgs e)
    {
        var deferral = e.GetDeferral();
        try
        {
            var settings = Shell.Settings;

            if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                var items = await e.DataView.GetStorageItemsAsync();
                foreach (var file in items.OfType<StorageFile>()
                             .Where(file => file.Name.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase)))
                {
                    await Shell.AddTorrentAsync(
                        file.Path,
                        settings.DownloadDirectory,
                        settings.Split,
                        0,
                        settings.PauseMetadata);
                }

                return;
            }

            if (e.DataView.Contains(StandardDataFormats.Text))
            {
                var text = await e.DataView.GetTextAsync();
                var urls = ParseUrls(text);
                if (urls.Count > 0)
                {
                    await Shell.AddLinksAsync(
                        urls,
                        settings.DownloadDirectory,
                        settings.Split,
                        0,
                        settings.PauseMetadata);
                }
            }
        }
        catch (Exception ex)
        {
            Shell.ShowError("拖放添加失败：" + ex.Message);
        }
        finally
        {
            deferral.Complete();
        }
    }

    internal static List<string> ParseUrls(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new List<string>();
        }

        return text
            .Split(new[] { '\r', '\n', '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.Contains("://", StringComparison.Ordinal) ||
                           line.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase) ||
                           line.StartsWith("ed2k:", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }
}
