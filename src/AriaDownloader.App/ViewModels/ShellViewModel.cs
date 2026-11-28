using System.Collections.ObjectModel;
using System.Diagnostics;
using AriaDownloader.App.Helpers;
using AriaDownloader.Core.Diagnostics;
using AriaDownloader.Core.Downloads;
using AriaDownloader.Core.Engine;
using AriaDownloader.Core.Rpc;
using AriaDownloader.Core.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Windows.ApplicationModel.DataTransfer;

namespace AriaDownloader.App.ViewModels;

public sealed partial class ShellViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly DispatcherQueue _dispatcher;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly Dictionary<string, DownloadItemViewModel> _items = new(StringComparer.Ordinal);
    private EngineProcess? _engine;
    private string _filter = "all";
    private string _visibleSignature = string.Empty;
    private bool _firstRefresh = true;
    private int _notificationRefreshPending;

    public ShellViewModel(AppSettings settings)
    {
        _settings = settings;
        _dispatcher = DispatcherQueue.GetForCurrentThread()
                      ?? throw new InvalidOperationException("ShellViewModel 必须在 UI 线程创建。");
    }

    public AppSettings Settings => _settings;

    public ObservableCollection<DownloadItemViewModel> VisibleDownloads { get; } = new();

    public string DownloadDirectory => _settings.DownloadDirectory;

    [ObservableProperty] private string _engineStatusText = "正在启动引擎…";
    [ObservableProperty] private string _engineVersionText = string.Empty;
    [ObservableProperty] private bool _isEngineReady;
    [ObservableProperty] private string _downloadSpeedText = "—";
    [ObservableProperty] private string _uploadSpeedText = "—";
    [ObservableProperty] private string _activeCountText = "0";
    [ObservableProperty] private string _waitingCountText = "0";
    [ObservableProperty] private string _stoppedCountText = "0";
    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private bool _errorOpen;
    [ObservableProperty] private string _noticeMessage = string.Empty;
    [ObservableProperty] private bool _noticeOpen;
    [ObservableProperty] private string _engineDownMessage = string.Empty;
    [ObservableProperty] private bool _engineDownOpen;
    [ObservableProperty] private DownloadItemViewModel? _selectedDownload;
    [ObservableProperty] private Visibility _detailsVisibility = Visibility.Collapsed;
    [ObservableProperty] private Visibility _emptyVisibility = Visibility.Visible;

    partial void OnSelectedDownloadChanged(DownloadItemViewModel? value)
    {
        DetailsVisibility = value is null ? Visibility.Collapsed : Visibility.Visible;
    }

    public async Task InitializeAsync()
    {
        try
        {
            await StartEngineAsync().ConfigureAwait(true);
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            AppLog.Error("启动引擎失败", ex);
            IsEngineReady = false;
            EngineStatusText = "引擎未运行";
            EngineDownMessage = ex.Message;
            EngineDownOpen = true;
        }
    }

    public async Task ShutdownAsync(bool stopEngine = true)
    {
        _lifetime.Cancel();
        var engine = _engine;
        if (engine is not null)
        {
            _engine = null;
            engine.Exited -= OnEngineExited;
            engine.Notification -= OnEngineNotification;

            try
            {
                if (!stopEngine)
                {
                    await engine.DetachAsync().ConfigureAwait(false);
                }

                await engine.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                AppLog.Warn("关闭引擎时出错", ex);
            }
        }
    }

    private async Task StartEngineAsync()
    {
        var executable = EngineLocator.Locate(_settings.EnginePath);
        if (executable is null)
        {
            throw new EngineStartException(
                "找不到 aria2-next.exe。请把引擎放到应用的 engine 目录，或在“设置”中指定路径。");
        }

        var port = NetworkPorts.GetFreePort();

        // aria2-next starts ED2K with no servers and no Kad contacts; install
        // the bundled lists before FromSettings computes their paths.
        var ed2k = Ed2kBootstrap.EnsureInstalled(
            Path.Combine(AppContext.BaseDirectory, "Assets", "ed2k"),
            _settings.EngineStateDirectory);
        AppLog.Info("ED2K 引导数据：" + ed2k);

        var options = EngineOptions.FromSettings(_settings, executable, port);
        _engine = new EngineProcess(options);
        _engine.Exited += OnEngineExited;
        _engine.Notification += OnEngineNotification;

        EngineStatusText = "正在启动 aria2-next…";

        // A previous UI may have exited with "leave the engine running". Take
        // it over instead of spawning a second engine on the same state dir.
        if (await _engine.TryAdoptAsync(ct: _lifetime.Token).ConfigureAwait(true))
        {
            EngineVersionText = $"{_engine.Version?.Product ?? "aria2-next"} {_engine.Version?.Version}";
            EngineStatusText = $"{EngineVersionText} · 端口 {_engine.Port} · 后台引擎";
            IsEngineReady = true;
            EngineDownOpen = false;
            AppLog.Info("引擎就绪（接管后台引擎）：" + EngineStatusText);
            return;
        }

        await _engine.StartAsync(ct: _lifetime.Token).ConfigureAwait(true);

        EngineVersionText = $"{_engine.Version?.Product ?? "aria2-next"} {_engine.Version?.Version}";
        EngineStatusText = $"{EngineVersionText} · 端口 {_engine.Port}";
        IsEngineReady = true;
        EngineDownOpen = false;
        AppLog.Info("引擎就绪：" + EngineStatusText);
    }

    public async Task RestartEngineAsync()
    {
        EngineDownOpen = false;
        IsEngineReady = false;
        EngineStatusText = "正在重启引擎…";

        if (_engine is not null)
        {
            _engine.Exited -= OnEngineExited;
            _engine.Notification -= OnEngineNotification;
            await _engine.DisposeAsync().ConfigureAwait(true);
            _engine = null;
        }

        try
        {
            await StartEngineAsync().ConfigureAwait(true);
            _firstRefresh = true;
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            AppLog.Error("重启引擎失败", ex);
            EngineStatusText = "引擎未运行";
            EngineDownMessage = ex.Message;
            EngineDownOpen = true;
        }
    }

    public async Task RefreshAsync()
    {
        if (!IsEngineReady || _engine?.Downloads is null)
        {
            return;
        }

        if (!await _refreshGate.WaitAsync(0).ConfigureAwait(true))
        {
            return;
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));

            var downloads = _engine.Downloads;
            var snapshots = await downloads.GetAllAsync(timeout.Token).ConfigureAwait(true);
            var stat = await downloads.GetGlobalStatAsync(timeout.Token).ConfigureAwait(true);

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var snapshot in snapshots)
            {
                seen.Add(snapshot.Gid);
                if (!_items.TryGetValue(snapshot.Gid, out var item))
                {
                    item = new DownloadItemViewModel(snapshot.Gid);
                    _items[snapshot.Gid] = item;
                }

                var previousPhase = item.Phase;
                item.Update(snapshot);

                if (!_firstRefresh &&
                    previousPhase != snapshot.Phase &&
                    snapshot.Phase == DownloadPhase.Complete &&
                    _settings.NotifyOnComplete)
                {
                    ShowNotice($"“{item.Name}”下载完成");
                    NotificationService.Show("下载完成", item.Name);
                }

                if (!_firstRefresh &&
                    previousPhase != snapshot.Phase &&
                    snapshot.Phase == DownloadPhase.Error &&
                    item.Snapshot?.ErrorCode is not 0)
                {
                    ShowNotice($"“{item.Name}”下载出错：{item.ErrorDetail}");
                }
            }

            foreach (var gid in _items.Keys.Where(gid => !seen.Contains(gid)).ToArray())
            {
                if (SelectedDownload?.Gid == gid)
                {
                    SelectedDownload = null;
                }

                _items.Remove(gid);
            }

            DownloadSpeedText = Humanize.Speed(stat.DownloadSpeedValue);
            UploadSpeedText = Humanize.Speed(stat.UploadSpeedValue);
            ActiveCountText = stat.ActiveCount.ToString();
            WaitingCountText = stat.WaitingCount.ToString();
            StoppedCountText = stat.StoppedCount.ToString();

            _firstRefresh = false;
            RebuildVisible();
        }
        catch (OperationCanceledException)
        {
            // Refresh timed out or the app is shutting down.
        }
        catch (Exception ex)
        {
            AppLog.Warn("刷新任务列表失败", ex);
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    public void SetFilter(string tag)
    {
        if (_filter == tag)
        {
            return;
        }

        _filter = tag;
        _visibleSignature = string.Empty;
        RebuildVisible();
    }

    private bool MatchesFilter(DownloadItemViewModel item) => _filter switch
    {
        "active" => item.Phase == DownloadPhase.Active,
        "waiting" => item.Phase is DownloadPhase.Waiting or DownloadPhase.Paused,
        "completed" => item.Phase == DownloadPhase.Complete,
        "error" => item.Phase == DownloadPhase.Error,
        _ => true
    };

    private void RebuildVisible()
    {
        var filtered = _items.Values
            .Where(MatchesFilter)
            .OrderBy(item => item.Phase switch
            {
                DownloadPhase.Active => 0,
                DownloadPhase.Waiting => 1,
                DownloadPhase.Paused => 2,
                DownloadPhase.Error => 3,
                DownloadPhase.Complete => 4,
                _ => 5
            })
            .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

        var signature = _filter + "|" +
                        string.Join(",", filtered.Select(item => item.Gid)) + "|" +
                        string.Join(",", filtered.Select(item => (int)item.Phase)) + "|" +
                        string.Join(",", filtered.Select(item => item.Name));
        if (signature == _visibleSignature)
        {
            EmptyVisibility = VisibleDownloads.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        _visibleSignature = signature;
        VisibleDownloads.Clear();
        foreach (var item in filtered)
        {
            VisibleDownloads.Add(item);
        }

        EmptyVisibility = VisibleDownloads.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (SelectedDownload is not null && !VisibleDownloads.Contains(SelectedDownload))
        {
            SelectedDownload = null;
        }
    }

    public async Task AddLinksAsync(
        IReadOnlyList<string> urls,
        string directory,
        int split,
        long speedLimit,
        bool pauseMetadata,
        string? proxyUri = null,
        string? proxyUsername = null,
        string? proxyPassword = null)
    {
        var downloads = RequireDownloads();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await downloads.AddUriAsync(urls, new AddDownloadOptions
        {
            Directory = directory,
            Split = split,
            MaxConnectionPerServer = split,
            MaxDownloadLimit = speedLimit,
            PauseMetadata = pauseMetadata,
            SeedTimeMinutes = _settings.SeedTimeMinutes,
            UserAgent = _settings.UserAgent,
            ProxyUri = proxyUri,
            ProxyUsername = proxyUsername,
            ProxyPassword = proxyPassword
        }, timeout.Token).ConfigureAwait(true);

        ShowNotice($"已添加 {urls.Count} 个任务");
        await RefreshAsync().ConfigureAwait(true);
    }

    public async Task AddTorrentAsync(
        string torrentPath,
        string directory,
        int split,
        long speedLimit,
        bool pauseMetadata,
        string? proxyUri = null,
        string? proxyUsername = null,
        string? proxyPassword = null)
    {
        var downloads = RequireDownloads();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await downloads.AddTorrentAsync(torrentPath, new AddDownloadOptions
        {
            Directory = directory,
            Split = split,
            MaxConnectionPerServer = split,
            MaxDownloadLimit = speedLimit,
            SeedTimeMinutes = _settings.SeedTimeMinutes,
            PauseMetadata = pauseMetadata,
            ProxyUri = proxyUri,
            ProxyUsername = proxyUsername,
            ProxyPassword = proxyPassword
        }, timeout.Token).ConfigureAwait(true);

        ShowNotice($"已添加种子：{Path.GetFileName(torrentPath)}");
        await RefreshAsync().ConfigureAwait(true);
    }

    public async Task<string> ProbeAsync(string uri)
    {
        if (!IsEngineReady || _engine?.Downloads is null)
        {
            return "引擎尚未就绪。";
        }

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var result = await _engine.Downloads.ProbeAsync(uri, new AddDownloadOptions
            {
                Directory = _settings.DownloadDirectory
            }, timeout.Token).ConfigureAwait(true);

            if (result is null)
            {
                return "预检没有返回结果。";
            }

            if (!string.IsNullOrWhiteSpace(result.Error))
            {
                return "预检失败：" + result.Error;
            }

            var parts = new List<string> { $"HTTP {result.Status?.ToString() ?? "?"}" };
            if (!string.IsNullOrWhiteSpace(result.TotalLength))
            {
                parts.Add(Humanize.Size(RpcNumbers.ToLong(result.TotalLength)));
            }

            if (!string.IsNullOrWhiteSpace(result.ContentType))
            {
                parts.Add(result.ContentType!);
            }

            if (!string.IsNullOrWhiteSpace(result.Filename))
            {
                parts.Add("文件名 " + result.Filename);
            }

            parts.Add(result.Resumable == true ? "支持断点续传" : "不支持断点续传");
            return string.Join(" · ", parts);
        }
        catch (Exception ex)
        {
            return "预检失败：" + ex.Message;
        }
    }

    public async Task PauseAsync(DownloadItemViewModel item)
    {
        try
        {
            await RequireDownloads().PauseAsync(item.Gid, CancellationToken.None).ConfigureAwait(true);
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    public async Task ResumeAsync(DownloadItemViewModel item)
    {
        try
        {
            await RequireDownloads().UnpauseAsync(item.Gid, CancellationToken.None).ConfigureAwait(true);
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    public async Task PauseAllAsync()
    {
        try
        {
            await RequireDownloads().PauseAllAsync(CancellationToken.None).ConfigureAwait(true);
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    public async Task ResumeAllAsync()
    {
        try
        {
            await RequireDownloads().UnpauseAllAsync(CancellationToken.None).ConfigureAwait(true);
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    public async Task DeleteAsync(DownloadItemViewModel item)
    {
        try
        {
            await RequireDownloads().RemoveCompletelyAsync(item.Gid, CancellationToken.None).ConfigureAwait(true);
            ShowNotice($"已删除“{item.Name}”");
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    public async Task PurgeAsync()
    {
        try
        {
            await RequireDownloads().PurgeResultsAsync(CancellationToken.None).ConfigureAwait(true);
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    public async Task RetryAsync(DownloadItemViewModel item)
    {
        if (item.Snapshot is null)
        {
            return;
        }

        try
        {
            await RequireDownloads().RetryAsync(item.Snapshot, CancellationToken.None).ConfigureAwait(true);
            ShowNotice($"已重新添加“{item.Name}”");
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    /// <summary>Writes the checkbox state of every file back to aria2 and resumes the task.</summary>
    public async Task ApplyFileSelectionAsync(DownloadItemViewModel item)
    {
        var downloads = RequireDownloads();
        try
        {
            var chosen = item.Files.Where(file => file.IsSelected).Select(file => file.Index).ToArray();
            if (chosen.Length == 0)
            {
                ShowError("至少需要选择一个文件。");
                return;
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await downloads.SelectFilesAsync(item.Gid, chosen, timeout.Token).ConfigureAwait(true);
            await downloads.UnpauseAsync(item.Gid, timeout.Token).ConfigureAwait(true);
            ShowNotice($"已选择 {chosen.Length} 个文件，开始下载");
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            ShowError("应用文件选择失败：" + ex.Message);
        }
    }

    public void OpenDownloadFolder(DownloadItemViewModel? item)
    {
        var directory = string.IsNullOrWhiteSpace(item?.Directory) ? _settings.DownloadDirectory : item!.Directory;
        try
        {
            Directory.CreateDirectory(directory);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{directory}\"")
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            ShowError("无法打开目录：" + ex.Message);
        }
    }

    public void CopyLink(DownloadItemViewModel item)
    {
        var link = item.FirstUri
                   ?? (string.IsNullOrWhiteSpace(item.InfoHash) ? null : item.InfoHash);
        if (string.IsNullOrWhiteSpace(link))
        {
            ShowError("这个任务没有可复制的链接。");
            return;
        }

        var package = new DataPackage();
        package.SetText(link);
        Clipboard.SetContent(package);
        ShowNotice("链接已复制到剪贴板");
    }

    /// <summary>Persists settings and applies them live. Returns true when the engine had to be restarted.</summary>
    public async Task<bool> ApplySettingsAsync()
    {
        var restarted = false;
        try
        {
            _settings.Save();
            App.ApplyTheme(_settings.Theme);

            // --stop-with-process is fixed at spawn time: switching between
            // "leave it running" and the other modes needs a fresh engine.
            var wantsStopWithProcess = _settings.ExitBehavior != AppSettings.ExitDetach;
            var engineModeChanged = IsEngineReady && _engine is not null &&
                                    _engine.Options.StopWithProcess != wantsStopWithProcess;

            if (engineModeChanged)
            {
                AppLog.Info($"退出行为已更改，重启引擎以应用 stop-with-process={wantsStopWithProcess}");
                await RestartEngineAsync().ConfigureAwait(true);
                restarted = true;
            }
            else if (IsEngineReady && _engine?.Downloads is not null)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await _engine.Downloads
                    .SetGlobalLimitsAsync(_settings.MaxOverallDownloadLimit, _settings.MaxOverallUploadLimit, timeout.Token)
                    .ConfigureAwait(true);
                await _engine.Downloads
                    .SetMaxConcurrentDownloadsAsync(_settings.MaxConcurrentDownloads, timeout.Token)
                    .ConfigureAwait(true);
                // aria2 accepts all-proxy in changeGlobalOption, so a proxy
                // change takes effect immediately and survives only as long as
                // the engine process; EngineOptions passes it at startup too.
                await _engine.Downloads
                    .SetProxyAsync(
                        _settings.EffectiveProxyUri,
                        _settings.ProxyUsername,
                        _settings.ProxyPassword,
                        _settings.ProxyBypass,
                        timeout.Token)
                    .ConfigureAwait(true);
            }

            ShowNotice(restarted ? "设置已保存，引擎已按新的退出行为重启" : "设置已保存");
        }
        catch (Exception ex)
        {
            ShowError("保存设置失败：" + ex.Message);
        }

        return restarted;
    }

    public void ShowError(string message)
    {
        ErrorMessage = message;
        ErrorOpen = true;
        AppLog.Warn("UI 错误：" + message);
    }

    public void ShowNotice(string message)
    {
        NoticeMessage = message;
        NoticeOpen = true;
    }

    public void DismissError() => ErrorOpen = false;

    public void DismissNotice() => NoticeOpen = false;

    private DownloadService RequireDownloads()
    {
        if (_engine?.Downloads is null)
        {
            throw new InvalidOperationException("下载引擎尚未就绪。");
        }

        return _engine.Downloads;
    }

    private void OnEngineNotification(object? sender, AriaNotification notification)
    {
        AppLog.Info($"通知 {notification.Method} {notification.Gid}");

        // Event-driven refresh: notifications arrive in bursts (start then
        // complete), so one refresh per burst is enough. The 1 s timer in
        // DownloadsPage stays as a fallback for state aria2 does not announce
        // (speed, connection counts).
        if (Interlocked.Exchange(ref _notificationRefreshPending, 1) == 1)
        {
            return;
        }

        var queued = _dispatcher.TryEnqueue(async () =>
        {
            try
            {
                await Task.Delay(200, _lifetime.Token).ConfigureAwait(true);
                AppLog.Info("通知触发刷新");
                await RefreshAsync().ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                // App is shutting down.
            }
            catch (Exception ex)
            {
                AppLog.Warn("通知触发刷新失败", ex);
            }
            finally
            {
                Interlocked.Exchange(ref _notificationRefreshPending, 0);
            }
        });

        if (!queued)
        {
            Interlocked.Exchange(ref _notificationRefreshPending, 0);
        }
    }

    private void OnEngineExited(object? sender, EngineExitedEventArgs args)
    {
        _dispatcher.TryEnqueue(() =>
        {
            IsEngineReady = false;
            EngineStatusText = "引擎已退出";
            EngineDownMessage =
                $"aria2-next 意外退出（代码 {args.ExitCode}）。\n{args.StderrTail}";
            EngineDownOpen = true;
            AppLog.Warn("引擎意外退出：" + args.StderrTail);
        });
    }
}

internal static class NetworkPorts
{
    public static int GetFreePort()
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
