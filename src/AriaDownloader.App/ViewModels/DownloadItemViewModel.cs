using System.Collections.ObjectModel;
using AriaDownloader.App.Helpers;
using AriaDownloader.Core.Downloads;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace AriaDownloader.App.ViewModels;

public sealed partial class DownloadFileViewModel : ObservableObject
{
    public int Index { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Path { get; init; } = string.Empty;
    public string SizeText { get; init; } = string.Empty;
    public string ProgressText { get; init; } = string.Empty;
    public double ProgressPercent { get; init; }

    [ObservableProperty] private bool _isSelected;
}

public sealed partial class DownloadItemViewModel : ObservableObject
{
    private static readonly SolidColorBrush ActiveBrush = new(Color.FromArgb(255, 0x3F, 0xB9, 0x7F));
    private static readonly SolidColorBrush WaitingBrush = new(Color.FromArgb(255, 0x8A, 0x8A, 0x8A));
    private static readonly SolidColorBrush PausedBrush = new(Color.FromArgb(255, 0xE0, 0xA0, 0x30));
    private static readonly SolidColorBrush CompleteBrush = new(Color.FromArgb(255, 0x4C, 0x8D, 0xFF));
    private static readonly SolidColorBrush ErrorBrush = new(Color.FromArgb(255, 0xE0, 0x5A, 0x5A));
    private static readonly SolidColorBrush RemovedBrush = new(Color.FromArgb(255, 0x77, 0x77, 0x77));

    private string _filesSignature = string.Empty;
    private string _trackersSignature = string.Empty;
    private bool _initialized;

    public DownloadItemViewModel(string gid)
    {
        Gid = gid;
    }

    public string Gid { get; }

    public DownloadSnapshot? Snapshot { get; private set; }

    public ObservableCollection<DownloadFileViewModel> Files { get; } = new();

    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _kind = "HTTP";
    [ObservableProperty] private DownloadPhase _phase;
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private string _progressText = string.Empty;
    [ObservableProperty] private string _sizeText = string.Empty;
    [ObservableProperty] private string _speedText = string.Empty;
    [ObservableProperty] private string _etaText = string.Empty;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private string _peersText = string.Empty;
    [ObservableProperty] private string _detailSizeText = string.Empty;
    [ObservableProperty] private string _detailSpeedText = string.Empty;
    [ObservableProperty] private string _errorDetail = string.Empty;
    [ObservableProperty] private string _trackersText = string.Empty;
    [ObservableProperty] private string _filesNote = string.Empty;
    [ObservableProperty] private string _directory = string.Empty;
    [ObservableProperty] private string _infoHash = string.Empty;
    [ObservableProperty] private bool _isIndeterminate;
    [ObservableProperty] private Visibility _pauseVisibility = Visibility.Collapsed;
    [ObservableProperty] private Visibility _resumeVisibility = Visibility.Collapsed;
    [ObservableProperty] private Visibility _errorVisibility = Visibility.Collapsed;
    [ObservableProperty] private Visibility _filesVisibility = Visibility.Collapsed;
    [ObservableProperty] private Visibility _trackersVisibility = Visibility.Collapsed;
    [ObservableProperty] private Visibility _infoHashVisibility = Visibility.Collapsed;
    [ObservableProperty] private Visibility _peersVisibility = Visibility.Collapsed;
    [ObservableProperty] private Visibility _selectionButtonVisibility = Visibility.Collapsed;
    [ObservableProperty] private Brush _statusBrush = WaitingBrush;

    public string? FirstUri { get; private set; }

    public string Tooltip => $"{Name}\n{Gid}";

    public void Update(DownloadSnapshot snapshot)
    {
        Snapshot = snapshot;

        Name = string.IsNullOrWhiteSpace(snapshot.Name) ? snapshot.Gid : snapshot.Name;
        Kind = snapshot.Kind;
        Phase = snapshot.Phase;
        ProgressPercent = snapshot.Progress;
        IsIndeterminate = snapshot.Phase == DownloadPhase.Active &&
                          snapshot.TotalLength <= 0 &&
                          snapshot.MediaProgress is null;

        ProgressText = snapshot.Phase switch
        {
            DownloadPhase.Complete => "100%",
            DownloadPhase.Error => Humanize.Percent(snapshot.Progress),
            _ when snapshot.TotalLength > 0 => Humanize.Percent(snapshot.Progress),
            _ when snapshot.MediaProgress is > 0 => Humanize.Percent(snapshot.MediaProgress.Value * 100),
            _ => "准备中"
        };

        SizeText = snapshot.TotalLength > 0
            ? $"{Humanize.Size(snapshot.CompletedLength)} / {Humanize.Size(snapshot.TotalLength)}"
            : Humanize.Size(snapshot.CompletedLength);

        DetailSizeText = snapshot.TotalLength > 0
            ? $"{Humanize.Size(snapshot.CompletedLength)} / {Humanize.Size(snapshot.TotalLength)}（{Humanize.Percent(snapshot.Progress)}）"
            : $"{Humanize.Size(snapshot.CompletedLength)}（大小未知）";

        SpeedText = snapshot.DownloadSpeed > 0
            ? "↓ " + Humanize.Speed(snapshot.DownloadSpeed)
            : snapshot.UploadSpeed > 0
                ? "↑ " + Humanize.Speed(snapshot.UploadSpeed)
                : "—";

        DetailSpeedText = snapshot.DownloadSpeed > 0 || snapshot.UploadSpeed > 0
            ? $"↓ {Humanize.Speed(snapshot.DownloadSpeed)}   ↑ {Humanize.Speed(snapshot.UploadSpeed)}"
            : "无传输";

        EtaText = snapshot.Phase switch
        {
            DownloadPhase.Complete => "已完成",
            DownloadPhase.Error => "已停止",
            DownloadPhase.Paused => "已暂停",
            _ => Humanize.Eta(snapshot.Eta)
        };

        StatusText = snapshot.Phase switch
        {
            DownloadPhase.Active => snapshot.Seeder ? "做种中" : "下载中",
            DownloadPhase.Waiting => "等待中",
            DownloadPhase.Paused => "已暂停",
            DownloadPhase.Complete => "已完成",
            DownloadPhase.Error => "出错 · " + ErrorCodeMap.Describe(snapshot.ErrorCode),
            DownloadPhase.Removed => "已删除",
            _ => snapshot.RawStatus
        };

        ErrorDetail = snapshot.Phase == DownloadPhase.Error
            ? ErrorCodeMap.Describe(snapshot.ErrorCode, snapshot.ErrorMessage)
            : string.Empty;

        PeersText = snapshot.Kind switch
        {
            "BT" => $"连接 {snapshot.Connections} · 种子 {snapshot.Seeders}",
            "ED2K" =>
                $"来源 {snapshot.Ed2kPeerCount} · 服务器 {snapshot.Ed2kConnectedServerCount}/{snapshot.Ed2kServerCount} · Kad {snapshot.Ed2kKadNodeCount}",
            _ => $"连接 {snapshot.Connections}"
        };

        Directory = snapshot.Directory;
        InfoHash = snapshot.InfoHash;
        FirstUri = snapshot.Files.SelectMany(file => file.Uris).FirstOrDefault();

        PauseVisibility = snapshot.CanPause ? Visibility.Visible : Visibility.Collapsed;
        ResumeVisibility = snapshot.CanResume ? Visibility.Visible : Visibility.Collapsed;
        ErrorVisibility = snapshot.Phase == DownloadPhase.Error ? Visibility.Visible : Visibility.Collapsed;
        InfoHashVisibility = string.IsNullOrWhiteSpace(snapshot.InfoHash) ? Visibility.Collapsed : Visibility.Visible;
        PeersVisibility = snapshot.Kind is "BT" or "ED2K" ? Visibility.Visible : Visibility.Collapsed;
        StatusBrush = snapshot.Phase switch
        {
            DownloadPhase.Active => ActiveBrush,
            DownloadPhase.Waiting => WaitingBrush,
            DownloadPhase.Paused => PausedBrush,
            DownloadPhase.Complete => CompleteBrush,
            DownloadPhase.Error => ErrorBrush,
            _ => RemovedBrush
        };

        UpdateFiles(snapshot);
        UpdateTrackers(snapshot);

        SelectionButtonVisibility = snapshot.Files.Count > 1 && snapshot.Phase == DownloadPhase.Paused
            ? Visibility.Visible
            : Visibility.Collapsed;

        _initialized = true;
    }

    private void UpdateFiles(DownloadSnapshot snapshot)
    {
        var signature = string.Join('|', snapshot.Files.Select(file =>
            $"{file.Index}:{file.CompletedLength}:{file.Length}:{file.Selected}"));
        if (signature == _filesSignature && _initialized)
        {
            return;
        }

        _filesSignature = signature;
        Files.Clear();
        foreach (var file in snapshot.Files.Take(200))
        {
            Files.Add(new DownloadFileViewModel
            {
                Index = file.Index,
                Name = file.FileName,
                Path = file.Path,
                SizeText = Humanize.Size(file.Length),
                ProgressText = Humanize.Percent(file.Progress),
                ProgressPercent = file.Progress,
                IsSelected = file.Selected
            });
        }

        FilesNote = snapshot.Files.Count > 200 ? $"仅显示前 200 个文件（共 {snapshot.Files.Count} 个）" : string.Empty;
        FilesVisibility = Files.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateTrackers(DownloadSnapshot snapshot)
    {
        var signature = string.Join('|', snapshot.Trackers);
        if (signature == _trackersSignature && _initialized)
        {
            return;
        }

        _trackersSignature = signature;

        TrackersText = snapshot.Trackers.Count == 0
            ? string.Empty
            : string.Join(Environment.NewLine, snapshot.Trackers.Take(8));
        TrackersVisibility = snapshot.Trackers.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
