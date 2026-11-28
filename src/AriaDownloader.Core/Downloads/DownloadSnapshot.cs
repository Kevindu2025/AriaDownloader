namespace AriaDownloader.Core.Downloads;

public enum DownloadPhase
{
    Active,
    Waiting,
    Paused,
    Complete,
    Error,
    Removed
}

public sealed class DownloadFileInfo
{
    public int Index { get; init; }
    public string Path { get; init; } = string.Empty;
    public long Length { get; init; }
    public long CompletedLength { get; init; }
    public bool Selected { get; init; }
    public IReadOnlyList<string> Uris { get; init; } = Array.Empty<string>();

    public string FileName => System.IO.Path.GetFileName(Path);

    public double Progress => Length > 0 ? Math.Clamp(CompletedLength * 100.0 / Length, 0, 100) : 0;
}

/// <summary>A UI friendly, immutable view of one aria2 task.</summary>
public sealed class DownloadSnapshot
{
    public string Gid { get; init; } = string.Empty;
    public DownloadPhase Phase { get; init; }
    public string RawStatus { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Directory { get; init; } = string.Empty;
    public long TotalLength { get; init; }
    public long CompletedLength { get; init; }
    public long UploadLength { get; init; }
    public long DownloadSpeed { get; init; }
    public long UploadSpeed { get; init; }
    public int Connections { get; init; }
    public int Seeders { get; init; }
    public bool Seeder { get; init; }
    public int ErrorCode { get; init; }
    public string ErrorMessage { get; init; } = string.Empty;
    public string InfoHash { get; init; } = string.Empty;
    public string MagnetLink { get; init; } = string.Empty;
    public string Kind { get; init; } = "HTTP";
    public IReadOnlyList<DownloadFileInfo> Files { get; init; } = Array.Empty<DownloadFileInfo>();
    public string? MediaState { get; init; }
    public string? MediaProtocol { get; init; }
    public double? MediaProgress { get; init; }
    public bool IsLive { get; init; }
    public string? Comment { get; init; }
    public IReadOnlyList<string> Trackers { get; init; } = Array.Empty<string>();

    /// <summary>ED2K source and bootstrap counters; all zero for other kinds.</summary>
    public int Ed2kPeerCount { get; init; }
    public int Ed2kServerCount { get; init; }
    public int Ed2kConnectedServerCount { get; init; }
    public int Ed2kKadNodeCount { get; init; }

    public double Progress
    {
        get
        {
            if (TotalLength <= 0)
            {
                return MediaProgress is > 0 ? Math.Clamp(MediaProgress.Value * 100.0, 0, 100) : 0;
            }

            return Math.Clamp(CompletedLength * 100.0 / TotalLength, 0, 100);
        }
    }

    public long RemainingLength => Math.Max(0, TotalLength - CompletedLength);

    public TimeSpan? Eta
    {
        get
        {
            if (DownloadSpeed <= 0 || RemainingLength <= 0)
            {
                return RemainingLength == 0 ? TimeSpan.Zero : null;
            }

            var seconds = RemainingLength / (double)DownloadSpeed;
            return seconds > TimeSpan.MaxValue.TotalSeconds ? null : TimeSpan.FromSeconds(seconds);
        }
    }

    public bool IsFinished => Phase is DownloadPhase.Complete or DownloadPhase.Error or DownloadPhase.Removed;

    public bool CanPause => Phase is DownloadPhase.Active or DownloadPhase.Waiting;

    public bool CanResume => Phase is DownloadPhase.Paused;
}
