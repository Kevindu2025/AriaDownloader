using System.Globalization;
using AriaDownloader.Core.Settings;

namespace AriaDownloader.Core.Engine;

/// <summary>Everything needed to spawn one aria2-next RPC instance.</summary>
public sealed class EngineOptions
{
    public required string ExecutablePath { get; init; }
    public required int Port { get; init; }
    public required string Secret { get; init; }
    public required string DownloadDirectory { get; init; }
    public required string StateDirectory { get; init; }
    public required string SessionFile { get; init; }
    public required string LogFile { get; init; }
    public string UserAgent { get; init; } = "AriaDownloader/0.1";
    public int MaxConcurrentDownloads { get; init; } = 5;
    public int Split { get; init; } = 64;
    public int MaxConnectionPerServer { get; init; } = 64;
    public long MaxOverallDownloadLimit { get; init; }
    public long MaxOverallUploadLimit { get; init; }
    public int SeedTimeMinutes { get; init; }
    public bool ResumeSession { get; init; } = true;

    /// <summary>
    /// Extra trackers appended to every torrent (comma separated). Magnets
    /// without <c>tr=</c> otherwise find peers through DHT only.
    /// </summary>
    public string BtTrackers { get; init; } = string.Empty;

    /// <summary>ED2K <c>server.met</c> path; ignored when the file is missing.</summary>
    public string Ed2kServerListPath { get; init; } = string.Empty;

    /// <summary>ED2K Kad <c>nodes.dat</c> path; ignored when the file is missing.</summary>
    public string Ed2kNodeListPath { get; init; } = string.Empty;

    /// <summary>
    /// True (default) adds <c>--stop-with-process</c> so the engine dies with
    /// the UI. The "leave it downloading" exit mode turns this off.
    /// </summary>
    public bool StopWithProcess { get; init; } = true;

    /// <summary>Empty means "connect directly". Built by <see cref="AppSettings.EffectiveProxyUri"/>.</summary>
    public string ProxyUri { get; init; } = string.Empty;
    public string ProxyUsername { get; init; } = string.Empty;
    public string ProxyPassword { get; init; } = string.Empty;
    public string ProxyBypass { get; init; } = string.Empty;

    public IReadOnlyList<string> BuildArguments()
    {
        var args = new List<string>
        {
            "--enable-rpc",
            "--rpc-listen-all=false",
            $"--rpc-listen-port={Port.ToString(CultureInfo.InvariantCulture)}",
            $"--rpc-secret={Secret}",
            "--rpc-max-request-size=16M",
            "--no-conf",
            $"--dir={DownloadDirectory}",
            $"--state-dir={StateDirectory}",
            $"--save-session={SessionFile}",
            "--save-session-interval=30",
            "--continue=true",
            "--file-allocation=none",
            "--summary-interval=0",
            "--quiet",
            "--log-level=warn",
            $"--log={LogFile}",
            "--auto-file-renaming=true",
            $"--max-concurrent-downloads={Math.Clamp(MaxConcurrentDownloads, 1, 64).ToString(CultureInfo.InvariantCulture)}",
            $"--split={Math.Clamp(Split, 1, 64).ToString(CultureInfo.InvariantCulture)}",
            $"--max-connection-per-server={Math.Clamp(MaxConnectionPerServer, 1, 64).ToString(CultureInfo.InvariantCulture)}",
            $"--user-agent={UserAgent}",
            "--seed-time=" + Math.Max(0, SeedTimeMinutes).ToString(CultureInfo.InvariantCulture)
        };

        var trackers = NormalizeList(BtTrackers);
        if (trackers.Length > 0)
        {
            args.Add($"--bt-tracker={trackers}");
        }

        if (File.Exists(Ed2kServerListPath))
        {
            args.Add($"--ed2k-server-list={Ed2kServerListPath}");
        }

        if (File.Exists(Ed2kNodeListPath))
        {
            args.Add($"--ed2k-node-list={Ed2kNodeListPath}");
        }

        if (StopWithProcess)
        {
            // Let the engine die with the UI even if the UI is killed from Task Manager.
            args.Add($"--stop-with-process={Environment.ProcessId.ToString(CultureInfo.InvariantCulture)}");
        }

        if (MaxOverallDownloadLimit > 0)
        {
            args.Add($"--max-overall-download-limit={MaxOverallDownloadLimit.ToString(CultureInfo.InvariantCulture)}");
        }

        if (MaxOverallUploadLimit > 0)
        {
            args.Add($"--max-overall-upload-limit={MaxOverallUploadLimit.ToString(CultureInfo.InvariantCulture)}");
        }

        if (!string.IsNullOrWhiteSpace(ProxyUri))
        {
            args.Add($"--all-proxy={ProxyUri}");
            if (!string.IsNullOrWhiteSpace(ProxyUsername))
            {
                args.Add($"--all-proxy-user={ProxyUsername}");
            }

            if (!string.IsNullOrWhiteSpace(ProxyPassword))
            {
                args.Add($"--all-proxy-passwd={ProxyPassword}");
            }

            if (!string.IsNullOrWhiteSpace(ProxyBypass))
            {
                args.Add($"--no-proxy={ProxyBypass}");
            }
        }

        if (ResumeSession && File.Exists(SessionFile))
        {
            args.Add($"--input-file={SessionFile}");
        }

        return args;
    }

    public static EngineOptions FromSettings(AppSettings settings, string executablePath, int port)
    {
        Directory.CreateDirectory(settings.EngineStateDirectory);
        Directory.CreateDirectory(settings.DownloadDirectory);
        Directory.CreateDirectory(settings.LogsDirectory);

        var ed2k = Ed2kBootstrap.DirectoryFor(settings.EngineStateDirectory);

        return new EngineOptions
        {
            ExecutablePath = executablePath,
            Port = port,
            Secret = settings.RpcToken,
            DownloadDirectory = settings.DownloadDirectory,
            StateDirectory = settings.EngineStateDirectory,
            SessionFile = Path.Combine(settings.EngineStateDirectory, "session.txt"),
            LogFile = Path.Combine(settings.LogsDirectory, "engine.log"),
            UserAgent = settings.UserAgent,
            MaxConcurrentDownloads = settings.MaxConcurrentDownloads,
            Split = settings.Split,
            MaxConnectionPerServer = settings.MaxConnectionPerServer,
            MaxOverallDownloadLimit = settings.MaxOverallDownloadLimit,
            MaxOverallUploadLimit = settings.MaxOverallUploadLimit,
            SeedTimeMinutes = settings.SeedTimeMinutes,
            ResumeSession = settings.AutoResumeSession,
            StopWithProcess = settings.ExitBehavior != AppSettings.ExitDetach,
            BtTrackers = settings.BtTrackers,
            Ed2kServerListPath = Path.Combine(ed2k, Ed2kBootstrap.ServerListFileName),
            Ed2kNodeListPath = Path.Combine(ed2k, Ed2kBootstrap.NodeListFileName),
            ProxyUri = settings.EffectiveProxyUri,
            ProxyUsername = settings.ProxyUsername,
            ProxyPassword = settings.ProxyPassword,
            ProxyBypass = settings.ProxyBypass
        };
    }

    /// <summary>Splits on commas, semicolons and newlines and removes duplicates.</summary>
    internal static string NormalizeList(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return string.Join(',', value
            .Split(new[] { ',', ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase));
    }
}
