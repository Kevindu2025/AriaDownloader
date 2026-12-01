using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AriaDownloader.Core.Settings;

/// <summary>User settings persisted as JSON below %LOCALAPPDATA%\AriaDownloader.</summary>
public sealed class AppSettings
{
    public const string ApplicationName = "AriaDownloader";

    public const string ProxyNone = "none";
    public const string ProxyHttp = "http";
    public const string ProxySocks5 = "socks5";

    public const string ExitTray = "tray";
    public const string ExitDetach = "detach";
    public const string ExitStop = "stop";

    /// <summary>
    /// File format version. Version 1 introduced <see cref="BtTrackers"/>; it is
    /// also the marker used to move the old default split from 16 to 64.
    /// </summary>
    public const int CurrentSettingsVersion = 1;

    /// <summary>
    /// Public trackers appended to every new torrent. A magnet without
    /// <c>tr=</c> otherwise relies on DHT alone, which is very slow on most
    /// networks. Users can edit this in settings.json; an empty value disables
    /// the extra trackers.
    /// </summary>
    public const string DefaultBtTrackers =
        "udp://tracker.opentrackr.org:1337/announce," +
        "udp://open.stealth.si:80/announce," +
        "udp://tracker.torrent.eu.org:451/announce," +
        "udp://exodus.desync.com:6969/announce," +
        "udp://tracker.openbittorrent.com:6969/announce," +
        "udp://explodie.org:6969/announce," +
        "udp://tracker.tiny-vps.com:6969/announce," +
        "udp://tracker.dler.org:6969/announce";

    [JsonIgnore]
    public static string DataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ApplicationName);

    [JsonIgnore]
    public static string SettingsPath { get; } = Path.Combine(DataDirectory, "settings.json");

    [JsonIgnore]
    public string EngineStateDirectory => Path.Combine(DataDirectory, "engine");

    [JsonIgnore]
    public string LogsDirectory => Path.Combine(DataDirectory, "logs");

    public string DownloadDirectory { get; set; } = DefaultDownloadDirectory();

    /// <summary>Optional explicit path to aria2-next.exe. Empty means auto-detect.</summary>
    public string EnginePath { get; set; } = string.Empty;

    /// <summary>Random RPC token; generated on first run.</summary>
    public string RpcToken { get; set; } = string.Empty;

    public int MaxConcurrentDownloads { get; set; } = 5;

    /// <summary>Connections used for one download (aria2 <c>--split</c>).</summary>
    public int Split { get; set; } = 64;

    public int MaxConnectionPerServer { get; set; } = 64;

    /// <summary>Comma separated trackers added to every torrent; empty disables them.</summary>
    public string BtTrackers { get; set; } = DefaultBtTrackers;

    /// <summary>Written on save; absent in files from before the 64-split default.</summary>
    public int SettingsVersion { get; set; } = CurrentSettingsVersion;

    /// <summary>Bytes per second; 0 means unlimited.</summary>
    public long MaxOverallDownloadLimit { get; set; }

    /// <summary>Bytes per second; 0 means unlimited.</summary>
    public long MaxOverallUploadLimit { get; set; }

    /// <summary>Minutes to seed after a torrent completes; 0 stops immediately.</summary>
    public int SeedTimeMinutes { get; set; }

    public string Theme { get; set; } = "Default";

    /// <summary>
    /// Legacy switch kept so old settings.json files still load. New code uses
    /// <see cref="ExitBehavior"/>; this property is rewritten from it on save.
    /// </summary>
    public bool CloseToTray { get; set; }

    /// <summary>
    /// What closing the main window does: <see cref="ExitTray"/> keeps the app
    /// running in the tray, <see cref="ExitDetach"/> exits the UI but leaves the
    /// engine downloading, <see cref="ExitStop"/> stops both.
    /// </summary>
    public string ExitBehavior { get; set; } = ExitStop;

    public bool AutoResumeSession { get; set; } = true;

    /// <summary>
    /// Start the app at Windows logon, minimized to the tray, so the download
    /// engine is already running before the user opens the window. Packaged
    /// builds use the manifest startup task; unpackaged builds use
    /// <c>HKCU\...\Run</c>.
    /// </summary>
    public bool StartWithWindows { get; set; }

    public bool PauseMetadata { get; set; }

    public bool NotifyOnComplete { get; set; } = true;

    public string UserAgent { get; set; } = "AriaDownloader/0.1";

    /// <summary>Proxy scheme: none, http or socks5. Applied to every protocol.</summary>
    public string ProxyType { get; set; } = ProxyNone;

    /// <summary>Proxy host, optionally including a port (or a full proxy URI).</summary>
    public string ProxyHost { get; set; } = string.Empty;

    public int ProxyPort { get; set; } = 8080;

    public string ProxyUsername { get; set; } = string.Empty;

    /// <summary>
    /// Stored in plain text: aria2 needs the raw value and settings.json is
    /// already readable by the current user only.
    /// </summary>
    public string ProxyPassword { get; set; } = string.Empty;

    /// <summary>Comma separated hosts/domains that skip the proxy.</summary>
    public string ProxyBypass { get; set; } = string.Empty;

    /// <summary>
    /// The <c>--all-proxy</c> value derived from the fields above, or an empty
    /// string when no proxy is configured. Kept as one place so the engine
    /// arguments, the live RPC update and the UI agree.
    /// </summary>
    [JsonIgnore]
    public string EffectiveProxyUri => BuildProxyUri(ProxyType, ProxyHost, ProxyPort);

    public static string BuildProxyUri(string? type, string? host, int port)
    {
        var scheme = (type ?? string.Empty).Trim().ToLowerInvariant();
        if (scheme is not (ProxyHttp or ProxySocks5))
        {
            return string.Empty;
        }

        var raw = (host ?? string.Empty).Trim();
        if (raw.Length == 0)
        {
            return string.Empty;
        }

        string hostName;
        if (raw.Contains("://", StringComparison.Ordinal))
        {
            // A pasted URL wins over the separate host/port fields.
            if (!Uri.TryCreate(raw, UriKind.Absolute, out var parsed) ||
                string.IsNullOrWhiteSpace(parsed.Host))
            {
                return string.Empty;
            }

            hostName = parsed.Host;
            if (!parsed.IsDefaultPort)
            {
                port = parsed.Port;
            }
        }
        else
        {
            hostName = raw;

            if (hostName.StartsWith('['))
            {
                // "[::1]:9050" or "[::1]"
                var close = hostName.IndexOf(']');
                if (close < 0)
                {
                    return string.Empty;
                }

                var after = hostName[(close + 1)..];
                hostName = hostName[1..close];
                if (after.StartsWith(':') &&
                    int.TryParse(after[1..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var bracketPort))
                {
                    port = bracketPort;
                }
            }
            else
            {
                // "proxy.local:3128" with exactly one colon is host + port; a
                // bare IPv6 address has several colons and keeps them.
                var colon = hostName.LastIndexOf(':');
                if (colon > 0 && hostName.IndexOf(':') == colon &&
                    int.TryParse(hostName[(colon + 1)..], NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out var explicitPort))
                {
                    hostName = hostName[..colon];
                    port = explicitPort;
                }
            }
        }

        // Trim a trailing dot so "proxy.local." does not end up in the URI.
        hostName = hostName.TrimEnd('.');
        if (hostName.Length == 0)
        {
            return string.Empty;
        }

        if (port is <= 0 or > 65535)
        {
            port = scheme == ProxySocks5 ? 1080 : 8080;
        }

        var literal = hostName.Contains(':') ? $"[{hostName}]" : hostName;
        return $"{scheme}://{literal}:{port.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>Global option values that mirror this proxy configuration.</summary>
    public Dictionary<string, string> BuildProxyRpcOptions()
    {
        var uri = EffectiveProxyUri;
        var enabled = uri.Length > 0;
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["all-proxy"] = uri,
            ["all-proxy-user"] = enabled ? ProxyUsername.Trim() : string.Empty,
            ["all-proxy-passwd"] = enabled ? ProxyPassword : string.Empty,
            ["no-proxy"] = enabled ? ProxyBypass.Trim() : string.Empty
        };
    }

    private static void NormalizeProxy(AppSettings settings)
    {
        var type = (settings.ProxyType ?? string.Empty).Trim().ToLowerInvariant();
        settings.ProxyType = type is ProxyHttp or ProxySocks5 ? type : ProxyNone;
        settings.ProxyHost = (settings.ProxyHost ?? string.Empty).Trim();
        settings.ProxyUsername = (settings.ProxyUsername ?? string.Empty).Trim();
        settings.ProxyBypass = (settings.ProxyBypass ?? string.Empty).Trim();
        if (settings.ProxyPort is <= 0 or > 65535)
        {
            settings.ProxyPort = settings.ProxyType == ProxySocks5 ? 1080 : 8080;
        }
    }

    private static void NormalizeExitBehavior(AppSettings settings)
    {
        var value = (settings.ExitBehavior ?? string.Empty).Trim().ToLowerInvariant();
        settings.ExitBehavior = value is ExitTray or ExitDetach or ExitStop ? value : ExitStop;

        // Keep the legacy flag meaningful for anything still reading it.
        settings.CloseToTray = settings.ExitBehavior == ExitTray;
    }

    /// <summary>
    /// Deserializes settings and migrates the old <c>CloseToTray</c> boolean to
    /// <see cref="ExitBehavior"/> when the new property is absent. Internal so
    /// the settings tests can exercise the migration without touching disk.
    /// </summary>
    internal static AppSettings Parse(string json)
    {
        bool hasExitBehavior;
        bool hasVersion;
        bool closeToTray;

        using (var document = JsonDocument.Parse(json))
        {
            var root = document.RootElement;
            hasExitBehavior = HasProperty(root, nameof(ExitBehavior));
            hasVersion = HasProperty(root, nameof(SettingsVersion));
            closeToTray = GetBoolean(root, nameof(CloseToTray));
        }

        var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        if (!hasExitBehavior)
        {
            // Old builds only had "关闭窗口时最小化到托盘".
            settings.ExitBehavior = closeToTray ? ExitTray : ExitStop;
        }

        if (!hasVersion)
        {
            // Files written before this version store the old defaults, 16 and
            // 16. Move only those exact values so a deliberate 8 or 32 stays.
            if (settings.Split == 16)
            {
                settings.Split = 64;
            }

            if (settings.MaxConnectionPerServer == 16)
            {
                settings.MaxConnectionPerServer = 64;
            }
        }

        settings.SettingsVersion = CurrentSettingsVersion;
        settings.Split = Math.Clamp(settings.Split, 1, 64);
        settings.MaxConnectionPerServer = Math.Clamp(settings.MaxConnectionPerServer, 1, 64);

        NormalizeExitBehavior(settings);
        return settings;
    }

    private static bool HasProperty(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        foreach (var property in root.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool GetBoolean(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        foreach (var property in root.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value.ValueKind == JsonValueKind.True;
            }
        }

        return false;
    }

    public static string DefaultDownloadDirectory() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "AriaDownloader");

    public static AppSettings Load()
    {
        Directory.CreateDirectory(DataDirectory);
        AppSettings settings;
        var migrated = false;
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                settings = Parse(json);
                migrated = !json.Contains("\"SettingsVersion\"", StringComparison.OrdinalIgnoreCase);
            }
            else
            {
                settings = new AppSettings();
            }
        }
        catch
        {
            settings = new AppSettings();
        }

        if (string.IsNullOrWhiteSpace(settings.RpcToken))
        {
            settings.RpcToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        }

        if (string.IsNullOrWhiteSpace(settings.DownloadDirectory))
        {
            settings.DownloadDirectory = DefaultDownloadDirectory();
        }

        NormalizeProxy(settings);
        NormalizeExitBehavior(settings);

        if (migrated)
        {
            try
            {
                // Persist the new split default once, so the file no longer
                // looks like an old build.
                settings.Save();
            }
            catch
            {
                // A read-only portable folder still works with in-memory settings.
            }
        }

        return settings;
    }

    public void Save()
    {
        NormalizeExitBehavior(this);
        Directory.CreateDirectory(DataDirectory);
        var json = JsonSerializer.Serialize(this, JsonOptions);
        var temp = SettingsPath + ".tmp";
        File.WriteAllText(temp, json);
        File.Move(temp, SettingsPath, overwrite: true);
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };
}
