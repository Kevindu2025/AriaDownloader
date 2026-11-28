using System.Globalization;
using System.Text.Json.Serialization;

namespace AriaDownloader.Core.Rpc;

public sealed class AriaVersionInfo
{
    [JsonPropertyName("version")] public string Version { get; set; } = string.Empty;
    [JsonPropertyName("product")] public string? Product { get; set; }
    [JsonPropertyName("enabledFeatures")] public string[]? EnabledFeatures { get; set; }
}

public sealed class AriaGlobalStat
{
    [JsonPropertyName("downloadSpeed")] public string? DownloadSpeed { get; set; }
    [JsonPropertyName("uploadSpeed")] public string? UploadSpeed { get; set; }
    [JsonPropertyName("numActive")] public string? NumActive { get; set; }
    [JsonPropertyName("numWaiting")] public string? NumWaiting { get; set; }
    [JsonPropertyName("numStopped")] public string? NumStopped { get; set; }
    [JsonPropertyName("numStoppedTotal")] public string? NumStoppedTotal { get; set; }

    public long DownloadSpeedValue => RpcNumbers.ToLong(DownloadSpeed);
    public long UploadSpeedValue => RpcNumbers.ToLong(UploadSpeed);
    public int ActiveCount => (int)RpcNumbers.ToLong(NumActive);
    public int WaitingCount => (int)RpcNumbers.ToLong(NumWaiting);
    public int StoppedCount => (int)RpcNumbers.ToLong(NumStopped);
}

public sealed class AriaStatus
{
    [JsonPropertyName("gid")] public string Gid { get; set; } = string.Empty;
    [JsonPropertyName("status")] public string Status { get; set; } = string.Empty;
    [JsonPropertyName("totalLength")] public string? TotalLength { get; set; }
    [JsonPropertyName("completedLength")] public string? CompletedLength { get; set; }
    [JsonPropertyName("uploadLength")] public string? UploadLength { get; set; }
    [JsonPropertyName("downloadSpeed")] public string? DownloadSpeed { get; set; }
    [JsonPropertyName("uploadSpeed")] public string? UploadSpeed { get; set; }
    [JsonPropertyName("connections")] public string? Connections { get; set; }
    [JsonPropertyName("numSeeders")] public string? NumSeeders { get; set; }
    [JsonPropertyName("seeder")] public string? Seeder { get; set; }
    [JsonPropertyName("dir")] public string? Dir { get; set; }
    [JsonPropertyName("errorCode")] public string? ErrorCode { get; set; }
    [JsonPropertyName("errorMessage")] public string? ErrorMessage { get; set; }
    [JsonPropertyName("infoHash")] public string? InfoHash { get; set; }
    [JsonPropertyName("followedBy")] public string[]? FollowedBy { get; set; }
    [JsonPropertyName("belongsTo")] public string? BelongsTo { get; set; }
    [JsonPropertyName("bitfield")] public string? Bitfield { get; set; }
    [JsonPropertyName("numPieces")] public string? NumPieces { get; set; }
    [JsonPropertyName("pieceLength")] public string? PieceLength { get; set; }
    [JsonPropertyName("files")] public List<AriaFile>? Files { get; set; }
    [JsonPropertyName("bittorrent")] public AriaBittorrent? BitTorrent { get; set; }
    [JsonPropertyName("ed2k")] public AriaEd2k? Ed2k { get; set; }
    [JsonPropertyName("media")] public AriaMedia? Media { get; set; }
}

public sealed class AriaFile
{
    [JsonPropertyName("index")] public string? Index { get; set; }
    [JsonPropertyName("path")] public string? Path { get; set; }
    [JsonPropertyName("length")] public string? Length { get; set; }
    [JsonPropertyName("completedLength")] public string? CompletedLength { get; set; }
    [JsonPropertyName("selected")] public string? Selected { get; set; }
    [JsonPropertyName("uris")] public List<AriaUri>? Uris { get; set; }
}

public sealed class AriaUri
{
    [JsonPropertyName("uri")] public string? Uri { get; set; }
    [JsonPropertyName("status")] public string? Status { get; set; }
}

public sealed class AriaBittorrent
{
    [JsonPropertyName("announceList")] public List<List<string>>? AnnounceList { get; set; }
    [JsonPropertyName("comment")] public string? Comment { get; set; }
    [JsonPropertyName("creationDate")] public string? CreationDate { get; set; }
    [JsonPropertyName("mode")] public string? Mode { get; set; }
    [JsonPropertyName("infoHash")] public string? InfoHash { get; set; }
    [JsonPropertyName("magnetLink")] public string? MagnetLink { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
}

public sealed class AriaEd2k
{
    [JsonPropertyName("serverCount")] public string? ServerCount { get; set; }
    [JsonPropertyName("connectedServerCount")] public string? ConnectedServerCount { get; set; }
    [JsonPropertyName("peerCount")] public string? PeerCount { get; set; }
    [JsonPropertyName("kadNodeCount")] public string? KadNodeCount { get; set; }
    [JsonPropertyName("lowIdPeerCount")] public string? LowIdPeerCount { get; set; }
    [JsonPropertyName("searchActive")] public bool? SearchActive { get; set; }
}

public sealed class AriaMedia
{
    [JsonPropertyName("state")] public string? State { get; set; }
    [JsonPropertyName("protocol")] public string? Protocol { get; set; }
    [JsonPropertyName("progress")] public double? Progress { get; set; }
    [JsonPropertyName("downloadedLength")] public string? DownloadedLength { get; set; }
    [JsonPropertyName("duration")] public long? Duration { get; set; }
    [JsonPropertyName("completedDuration")] public long? CompletedDuration { get; set; }
    [JsonPropertyName("live")] public bool? Live { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
}

public sealed class AriaProbeResult
{
    [JsonPropertyName("status")] public int? Status { get; set; }
    [JsonPropertyName("finalUrl")] public string? FinalUrl { get; set; }
    [JsonPropertyName("contentType")] public string? ContentType { get; set; }
    [JsonPropertyName("filename")] public string? Filename { get; set; }
    [JsonPropertyName("totalLength")] public string? TotalLength { get; set; }
    [JsonPropertyName("resumable")] public bool? Resumable { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
}

public static class RpcNumbers
{
    public static long ToLong(string? value)
        => long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;

    public static int ToInt(string? value) => (int)ToLong(value);

    public static double ToDouble(string? value)
        => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;

    public static bool ToBool(string? value)
        => string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) || value == "1";
}
