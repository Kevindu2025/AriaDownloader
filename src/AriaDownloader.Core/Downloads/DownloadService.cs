using System.Text.Json;
using AriaDownloader.Core.Rpc;

namespace AriaDownloader.Core.Downloads;

public sealed class AddDownloadOptions
{
    public string? Directory { get; init; }
    public string? FileName { get; init; }
    public int? Split { get; init; }
    public int? MaxConnectionPerServer { get; init; }
    public long? MaxDownloadLimit { get; init; }
    public int? SeedTimeMinutes { get; init; }
    public bool PauseMetadata { get; init; }
    public string? Referer { get; init; }
    public string? UserAgent { get; init; }
    public IReadOnlyList<string>? Headers { get; init; }
    public bool Paused { get; init; }

    /// <summary>
    /// Per-task proxy override. <c>null</c> inherits the global proxy, an empty
    /// string disables it for this task, anything else is a proxy URI.
    /// </summary>
    public string? ProxyUri { get; init; }
    public string? ProxyUsername { get; init; }
    public string? ProxyPassword { get; init; }

    internal Dictionary<string, string> ToRpcOptions()
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);

        if (!string.IsNullOrWhiteSpace(Directory)) options["dir"] = Directory!;
        if (!string.IsNullOrWhiteSpace(FileName)) options["out"] = FileName!;
        if (Split is > 0) options["split"] = Split.Value.ToString();
        if (MaxConnectionPerServer is > 0) options["max-connection-per-server"] = MaxConnectionPerServer.Value.ToString();
        if (MaxDownloadLimit is > 0) options["max-download-limit"] = MaxDownloadLimit.Value.ToString();
        if (SeedTimeMinutes is >= 0) options["seed-time"] = SeedTimeMinutes.Value.ToString();
        if (PauseMetadata) options["pause-metadata"] = "true";
        if (Paused) options["pause"] = "true";
        if (!string.IsNullOrWhiteSpace(Referer)) options["referer"] = Referer!;
        if (!string.IsNullOrWhiteSpace(UserAgent)) options["user-agent"] = UserAgent!;
        if (Headers is { Count: > 0 }) options["header"] = string.Join("\r\n", Headers);

        if (ProxyUri is not null)
        {
            options["all-proxy"] = ProxyUri;
            if (ProxyUri.Length > 0)
            {
                if (!string.IsNullOrWhiteSpace(ProxyUsername)) options["all-proxy-user"] = ProxyUsername!;
                if (!string.IsNullOrWhiteSpace(ProxyPassword)) options["all-proxy-passwd"] = ProxyPassword!;
            }
        }

        return options;
    }
}

public sealed class DownloadService
{
    private readonly AriaRpcClient _rpc;

    public DownloadService(AriaRpcClient rpc) => _rpc = rpc;

    public async Task<IReadOnlyList<DownloadSnapshot>> GetAllAsync(CancellationToken ct)
    {
        var activeTask = _rpc.CallAsync("aria2.tellActive", ct);
        var waitingTask = _rpc.CallAsync("aria2.tellWaiting", ct, 0, 1000);
        var stoppedTask = _rpc.CallAsync("aria2.tellStopped", ct, 0, 1000);

        await Task.WhenAll(activeTask, waitingTask, stoppedTask).ConfigureAwait(false);

        var all = new List<AriaStatus>();
        all.AddRange(ParseStatuses(await activeTask.ConfigureAwait(false)));
        all.AddRange(ParseStatuses(await waitingTask.ConfigureAwait(false)));
        all.AddRange(ParseStatuses(await stoppedTask.ConfigureAwait(false)));

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<DownloadSnapshot>(all.Count);
        foreach (var status in all)
        {
            if (string.IsNullOrEmpty(status.Gid) || !seen.Add(status.Gid))
            {
                continue;
            }

            result.Add(Map(status));
        }

        return result;
    }

    public async Task<AriaGlobalStat> GetGlobalStatAsync(CancellationToken ct)
        => await _rpc.GetGlobalStatAsync(ct).ConfigureAwait(false);

    public async Task<string> AddUriAsync(IReadOnlyList<string> uris, AddDownloadOptions options, CancellationToken ct)
    {
        if (uris.Count == 0)
        {
            throw new ArgumentException("至少需要一个链接", nameof(uris));
        }

        var result = await _rpc
            .CallAsync<JsonElement>("aria2.addUri", ct, uris.ToArray(), options.ToRpcOptions())
            .ConfigureAwait(false);
        return result.ValueKind == JsonValueKind.String ? result.GetString() ?? string.Empty : result.ToString();
    }

    public async Task<string> AddTorrentAsync(string torrentPath, AddDownloadOptions options, CancellationToken ct)
    {
        var bytes = await File.ReadAllBytesAsync(torrentPath, ct).ConfigureAwait(false);
        var base64 = Convert.ToBase64String(bytes);
        var result = await _rpc
            .CallAsync<JsonElement>("aria2.addTorrent", ct, base64, Array.Empty<string>(), options.ToRpcOptions())
            .ConfigureAwait(false);
        return result.ValueKind == JsonValueKind.String ? result.GetString() ?? string.Empty : result.ToString();
    }

    public Task PauseAsync(string gid, CancellationToken ct)
        => _rpc.CallAsync("aria2.pause", ct, gid);

    public Task UnpauseAsync(string gid, CancellationToken ct)
        => _rpc.CallAsync("aria2.unpause", ct, gid);

    public Task PauseAllAsync(CancellationToken ct)
        => _rpc.CallAsync("aria2.pauseAll", ct);

    public Task UnpauseAllAsync(CancellationToken ct)
        => _rpc.CallAsync("aria2.unpauseAll", ct);

    public Task RemoveAsync(string gid, CancellationToken ct)
        => _rpc.CallAsync("aria2.remove", ct, gid);

    /// <summary>
    /// Removes a task and its stopped-list entry. aria2 only accepts
    /// <c>removeDownloadResult</c> after the task has actually moved into the
    /// stopped list, which happens asynchronously, so this retries briefly.
    /// </summary>
    public async Task RemoveCompletelyAsync(string gid, CancellationToken ct)
    {
        try
        {
            await RemoveAsync(gid, ct).ConfigureAwait(false);
        }
        catch (AriaRpcException)
        {
            // Already queued for removal or finished; the result is what is left.
        }

        for (var attempt = 0; attempt < 25; attempt++)
        {
            try
            {
                await RemoveResultAsync(gid, ct).ConfigureAwait(false);
                return;
            }
            catch (AriaRpcException)
            {
                await Task.Delay(120, ct).ConfigureAwait(false);
            }
        }
    }

    public Task RemoveResultAsync(string gid, CancellationToken ct)
        => _rpc.CallAsync("aria2.removeDownloadResult", ct, gid);

    public Task PurgeResultsAsync(CancellationToken ct)
        => _rpc.CallAsync("aria2.purgeDownloadResult", ct);

    public Task ChangeOptionAsync(string gid, IReadOnlyDictionary<string, string> options, CancellationToken ct)
        => _rpc.CallAsync("aria2.changeOption", ct, gid, options);

    public Task ChangeGlobalOptionAsync(IReadOnlyDictionary<string, string> options, CancellationToken ct)
        => _rpc.CallAsync("aria2.changeGlobalOption", ct, options);

    public Task ChangePositionAsync(string gid, int position, string how, CancellationToken ct)
        => _rpc.CallAsync("aria2.changePosition", ct, gid, position, how);

    public async Task SetGlobalLimitsAsync(long downloadBytesPerSecond, long uploadBytesPerSecond, CancellationToken ct)
    {
        var options = new Dictionary<string, string>
        {
            ["max-overall-download-limit"] = Math.Max(0, downloadBytesPerSecond).ToString(),
            ["max-overall-upload-limit"] = Math.Max(0, uploadBytesPerSecond).ToString()
        };
        await ChangeGlobalOptionAsync(options, ct).ConfigureAwait(false);
    }

    public async Task SetMaxConcurrentDownloadsAsync(int count, CancellationToken ct)
    {
        var options = new Dictionary<string, string>
        {
            ["max-concurrent-downloads"] = Math.Clamp(count, 1, 64).ToString()
        };
        await ChangeGlobalOptionAsync(options, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Applies a proxy change to a running engine. aria2 accepts
    /// <c>all-proxy</c> in <c>changeGlobalOption</c>, so no restart is needed;
    /// an empty URI clears the proxy.
    /// </summary>
    public Task SetProxyAsync(string proxyUri, string username, string password, string bypass, CancellationToken ct)
    {
        var enabled = !string.IsNullOrWhiteSpace(proxyUri);
        var options = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["all-proxy"] = enabled ? proxyUri : string.Empty,
            ["all-proxy-user"] = enabled ? username ?? string.Empty : string.Empty,
            ["all-proxy-passwd"] = enabled ? password ?? string.Empty : string.Empty,
            ["no-proxy"] = enabled ? bypass ?? string.Empty : string.Empty
        };

        return ChangeGlobalOptionAsync(options, ct);
    }

    public async Task<IReadOnlyList<DownloadFileInfo>> GetFilesAsync(string gid, CancellationToken ct)
    {
        var files = await _rpc
            .CallAsync<List<AriaFile>>("aria2.getFiles", ct, gid)
            .ConfigureAwait(false);

        return files is null ? Array.Empty<DownloadFileInfo>() : files.Select(MapFile).ToArray();
    }

    /// <summary>Selects files by their 1-based aria2 index; an empty list selects none.</summary>
    public Task SelectFilesAsync(string gid, IEnumerable<int> fileIndexes, CancellationToken ct)
    {
        var value = string.Join(',', fileIndexes.Distinct().OrderBy(index => index));
        return ChangeOptionAsync(gid, new Dictionary<string, string> { ["select-file"] = value }, ct);
    }

    public async Task<AriaProbeResult?> ProbeAsync(string uri, AddDownloadOptions options, CancellationToken ct)
    {
        var result = await _rpc
            .CallAsync<AriaProbeResult>("aria2.probe", ct, uri, options.ToRpcOptions())
            .ConfigureAwait(false);
        return result;
    }

    public async Task<IReadOnlyList<string>> GetPeersAsync(string gid, CancellationToken ct)
    {
        var peers = await _rpc
            .CallAsync<List<JsonElement>>("aria2.getPeers", ct, gid)
            .ConfigureAwait(false);

        if (peers is null)
        {
            return Array.Empty<string>();
        }

        return peers
            .Select(peer => peer.TryGetProperty("ip", out var ip) && peer.TryGetProperty("port", out var port)
                ? $"{ip.GetString()}:{port.GetString()}"
                : "?")
            .ToArray();
    }

    public async Task<string> RetryAsync(DownloadSnapshot snapshot, CancellationToken ct)
    {
        var options = new AddDownloadOptions { Directory = snapshot.Directory };

        if (snapshot.Kind == "BT" && !string.IsNullOrWhiteSpace(snapshot.MagnetLink))
        {
            return await AddUriAsync(new[] { snapshot.MagnetLink }, options, ct).ConfigureAwait(false);
        }

        var uris = snapshot.Files.SelectMany(file => file.Uris).Distinct(StringComparer.Ordinal).ToArray();
        if (uris.Length == 0)
        {
            throw new InvalidOperationException("无法重试：该任务没有保存原始链接。");
        }

        return await AddUriAsync(uris, options, ct).ConfigureAwait(false);
    }

    private static List<AriaStatus> ParseStatuses(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Array)
        {
            return new List<AriaStatus>();
        }

        return JsonSerializer.Deserialize<List<AriaStatus>>(element.GetRawText(), AriaRpcClient.JsonOptions)
               ?? new List<AriaStatus>();
    }

    private static DownloadSnapshot Map(AriaStatus status)
    {
        var files = status.Files?.Select(MapFile).ToArray() ?? Array.Empty<DownloadFileInfo>();
        var phase = status.Status switch
        {
            "active" => DownloadPhase.Active,
            "waiting" => DownloadPhase.Waiting,
            "paused" => DownloadPhase.Paused,
            "complete" => DownloadPhase.Complete,
            "error" => DownloadPhase.Error,
            "removed" => DownloadPhase.Removed,
            _ => DownloadPhase.Waiting
        };

        var kind = "HTTP";
        if (status.Media is not null)
        {
            kind = string.IsNullOrWhiteSpace(status.Media.Protocol)
                ? "媒体"
                : status.Media.Protocol!.ToUpperInvariant();
        }
        else if (status.BitTorrent is not null || !string.IsNullOrWhiteSpace(status.InfoHash))
        {
            kind = "BT";
        }
        else if (files.Any(file => file.Uris.Any(uri =>
                     uri.StartsWith("ed2k:", StringComparison.OrdinalIgnoreCase))))
        {
            kind = "ED2K";
        }
        else if (files.Any(file => file.Uris.Any(uri =>
                     uri.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase))))
        {
            kind = "BT";
        }

        var trackers = status.BitTorrent?.AnnounceList?
            .SelectMany(list => list)
            .Where(url => !string.IsNullOrWhiteSpace(url))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray() ?? Array.Empty<string>();

        return new DownloadSnapshot
        {
            Gid = status.Gid,
            Phase = phase,
            RawStatus = status.Status,
            Name = ResolveName(status, files),
            Directory = status.Dir ?? string.Empty,
            TotalLength = RpcNumbers.ToLong(status.TotalLength),
            CompletedLength = RpcNumbers.ToLong(status.CompletedLength),
            UploadLength = RpcNumbers.ToLong(status.UploadLength),
            DownloadSpeed = RpcNumbers.ToLong(status.DownloadSpeed),
            UploadSpeed = RpcNumbers.ToLong(status.UploadSpeed),
            Connections = RpcNumbers.ToInt(status.Connections),
            Seeders = RpcNumbers.ToInt(status.NumSeeders),
            Seeder = RpcNumbers.ToBool(status.Seeder),
            ErrorCode = RpcNumbers.ToInt(status.ErrorCode),
            ErrorMessage = status.ErrorMessage ?? string.Empty,
            InfoHash = status.InfoHash ?? status.BitTorrent?.InfoHash ?? string.Empty,
            MagnetLink = status.BitTorrent?.MagnetLink ?? string.Empty,
            Kind = kind,
            Files = files,
            MediaState = status.Media?.State,
            MediaProtocol = status.Media?.Protocol,
            MediaProgress = status.Media?.Progress,
            IsLive = status.Media?.Live == true,
            Comment = status.BitTorrent?.Comment,
            Trackers = trackers,
            Ed2kPeerCount = RpcNumbers.ToInt(status.Ed2k?.PeerCount),
            Ed2kServerCount = RpcNumbers.ToInt(status.Ed2k?.ServerCount),
            Ed2kConnectedServerCount = RpcNumbers.ToInt(status.Ed2k?.ConnectedServerCount),
            Ed2kKadNodeCount = RpcNumbers.ToInt(status.Ed2k?.KadNodeCount)
        };
    }

    private static DownloadFileInfo MapFile(AriaFile file) => new()
    {
        Index = RpcNumbers.ToInt(file.Index),
        Path = file.Path ?? string.Empty,
        Length = RpcNumbers.ToLong(file.Length),
        CompletedLength = RpcNumbers.ToLong(file.CompletedLength),
        Selected = RpcNumbers.ToBool(file.Selected),
        Uris = file.Uris?.Select(uri => uri.Uri ?? string.Empty).Where(uri => uri.Length > 0).ToArray()
               ?? Array.Empty<string>()
    };

    private static string ResolveName(AriaStatus status, IReadOnlyList<DownloadFileInfo> files)
    {
        if (!string.IsNullOrWhiteSpace(status.BitTorrent?.Name))
        {
            return status.BitTorrent!.Name!;
        }

        if (files.Count == 1)
        {
            return files[0].FileName;
        }

        if (files.Count > 1)
        {
            var roots = files
                .Select(file => Path.GetDirectoryName(file.Path) ?? string.Empty)
                .Where(root => root.Length > 0)
                .ToArray();

            if (roots.Length > 0 && roots.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1)
            {
                var root = roots[0];
                var name = Path.GetFileName(root);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    return name;
                }
            }

            return $"{files.Count} 个文件";
        }

        return string.IsNullOrWhiteSpace(status.InfoHash) ? status.Gid : status.InfoHash!.ToUpperInvariant();
    }
}
