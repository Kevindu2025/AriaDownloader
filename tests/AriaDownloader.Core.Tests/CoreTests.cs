namespace AriaDownloader.Core.Tests;

using AriaDownloader.Core.Downloads;
using AriaDownloader.Core.Engine;
using AriaDownloader.Core.Rpc;
using AriaDownloader.Core.Settings;

public class EngineOptionsTests
{
    private static EngineOptions Options(
        int port = 6800,
        string? sessionFile = null,
        long downloadLimit = 0,
        long uploadLimit = 0,
        string userAgent = "UA/1",
        string proxyUri = "",
        string proxyUser = "",
        string proxyPassword = "",
        string proxyBypass = "",
        bool stopWithProcess = true,
        string btTrackers = "",
        string ed2kServerList = "",
        string ed2kNodeList = "")
        => new()
        {
            ExecutablePath = @"C:\x\aria2-next.exe",
            Port = port,
            Secret = "s3cret",
            DownloadDirectory = @"C:\downloads",
            StateDirectory = @"C:\state",
            SessionFile = sessionFile ?? Path.Combine(Path.GetTempPath(), "no-such-session-" + Guid.NewGuid().ToString("N") + ".txt"),
            LogFile = @"C:\logs\engine.log",
            UserAgent = userAgent,
            MaxOverallDownloadLimit = downloadLimit,
            MaxOverallUploadLimit = uploadLimit,
            MaxConcurrentDownloads = 0,
            Split = 1000,
            MaxConnectionPerServer = 0,
            ProxyUri = proxyUri,
            ProxyUsername = proxyUser,
            ProxyPassword = proxyPassword,
            ProxyBypass = proxyBypass,
            StopWithProcess = stopWithProcess,
            BtTrackers = btTrackers,
            Ed2kServerListPath = ed2kServerList,
            Ed2kNodeListPath = ed2kNodeList
        };

    [Fact]
    public void BuildArguments_ContainsCoreRpcSettings()
    {
        var args = Options(port: 64789).BuildArguments();

        Assert.Contains("--enable-rpc", args);
        Assert.Contains("--rpc-listen-port=64789", args);
        Assert.Contains("--rpc-secret=s3cret", args);
        Assert.Contains(@"--dir=C:\downloads", args);
        Assert.Contains(@"--log=C:\logs\engine.log", args);
        Assert.Contains("--continue=true", args);
    }

    [Fact]
    public void BuildArguments_ClampsNumbersAndUsesInvariantCulture()
    {
        var args = Options().BuildArguments();

        Assert.Contains("--max-concurrent-downloads=1", args);
        Assert.Contains("--split=64", args);
        Assert.Contains("--max-connection-per-server=1", args);
    }

    [Fact]
    public void BuildArguments_OmitsZeroLimits()
    {
        var args = Options().BuildArguments();

        Assert.DoesNotContain(args, arg => arg.StartsWith("--max-overall-download-limit", StringComparison.Ordinal));
        Assert.DoesNotContain(args, arg => arg.StartsWith("--max-overall-upload-limit", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildArguments_AddsLimitsWhenPositive()
    {
        var args = Options(downloadLimit: 1048576, uploadLimit: 524288).BuildArguments();

        Assert.Contains("--max-overall-download-limit=1048576", args);
        Assert.Contains("--max-overall-upload-limit=524288", args);
    }

    [Fact]
    public void BuildArguments_ResumesOnlyWhenSessionFileExists()
    {
        using var temp = new TempDirectory();
        var session = Path.Combine(temp.Path, "session.txt");

        Assert.DoesNotContain(Options(sessionFile: session).BuildArguments(),
            arg => arg.StartsWith("--input-file=", StringComparison.Ordinal));

        File.WriteAllText(session, "http://example.com/a\n");
        Assert.Contains($"--input-file={session}", Options(sessionFile: session).BuildArguments());
    }

    [Fact]
    public void BuildArguments_OmitsProxyByDefault()
    {
        var args = Options().BuildArguments();

        Assert.DoesNotContain(args, arg => arg.StartsWith("--all-proxy", StringComparison.Ordinal));
        Assert.DoesNotContain(args, arg => arg.StartsWith("--no-proxy", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildArguments_AddsProxyAndCredentials()
    {
        var args = Options(
            proxyUri: "socks5://proxy.local:1080",
            proxyUser: "alice",
            proxyPassword: "s3cr3t",
            proxyBypass: "localhost,*.local").BuildArguments();

        Assert.Contains("--all-proxy=socks5://proxy.local:1080", args);
        Assert.Contains("--all-proxy-user=alice", args);
        Assert.Contains("--all-proxy-passwd=s3cr3t", args);
        Assert.Contains("--no-proxy=localhost,*.local", args);
    }

    [Fact]
    public void BuildArguments_AddsProxyWithoutOptionalParts()
    {
        var args = Options(proxyUri: "http://10.0.0.1:3128").BuildArguments();

        Assert.Contains("--all-proxy=http://10.0.0.1:3128", args);
        Assert.DoesNotContain(args, arg => arg.StartsWith("--all-proxy-user", StringComparison.Ordinal));
        Assert.DoesNotContain(args, arg => arg.StartsWith("--all-proxy-passwd", StringComparison.Ordinal));
        Assert.DoesNotContain(args, arg => arg.StartsWith("--no-proxy", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildArguments_StopsWithProcessByDefault()
    {
        var args = Options().BuildArguments();

        Assert.Contains(args, arg => arg.StartsWith("--stop-with-process=", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildArguments_OmitsStopWithProcessWhenDetached()
    {
        var args = Options(stopWithProcess: false).BuildArguments();

        Assert.DoesNotContain(args, arg => arg.StartsWith("--stop-with-process", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildArguments_NormalizesAndDeduplicatesTrackers()
    {
        var args = Options(btTrackers:
            " udp://a.example:1/announce; udp://b.example:2/announce,\r\nudp://A.example:1/announce ").BuildArguments();

        Assert.Contains("--bt-tracker=udp://a.example:1/announce,udp://b.example:2/announce", args);
    }

    [Fact]
    public void BuildArguments_OmitsEmptyTrackers()
    {
        var args = Options(btTrackers: " , ; ").BuildArguments();

        Assert.DoesNotContain(args, arg => arg.StartsWith("--bt-tracker", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildArguments_AddsEd2kListsOnlyWhenTheFilesExist()
    {
        using var temp = new TempDirectory();
        var serverList = Path.Combine(temp.Path, "server.met");
        var nodeList = Path.Combine(temp.Path, "nodes.dat");
        File.WriteAllText(serverList, "met");
        File.WriteAllText(nodeList, "nodes");

        var args = Options(ed2kServerList: serverList, ed2kNodeList: nodeList).BuildArguments();
        Assert.Contains($"--ed2k-server-list={serverList}", args);
        Assert.Contains($"--ed2k-node-list={nodeList}", args);

        var missing = Options(
            ed2kServerList: Path.Combine(temp.Path, "missing.met"),
            ed2kNodeList: Path.Combine(temp.Path, "missing.dat")).BuildArguments();
        Assert.DoesNotContain(missing, arg => arg.StartsWith("--ed2k-", StringComparison.Ordinal));
    }
}

public class DownloadSnapshotTests
{
    [Fact]
    public void ProgressAndEta_AreDerivedFromByteCounts()
    {
        var snapshot = new DownloadSnapshot
        {
            TotalLength = 1000,
            CompletedLength = 250,
            DownloadSpeed = 100
        };

        Assert.Equal(25, snapshot.Progress, 3);
        Assert.Equal(750, snapshot.RemainingLength);
        Assert.Equal(TimeSpan.FromSeconds(7.5), snapshot.Eta);
    }

    [Fact]
    public void Eta_IsNullWithoutSpeed_AndZeroWhenFinished()
    {
        Assert.Null(new DownloadSnapshot { TotalLength = 10, CompletedLength = 5 }.Eta);
        Assert.Equal(TimeSpan.Zero, new DownloadSnapshot { TotalLength = 10, CompletedLength = 10 }.Eta);
    }

    [Fact]
    public void Progress_FallsBackToMediaProgressWhenLengthUnknown()
    {
        var snapshot = new DownloadSnapshot { MediaProgress = 0.4 };

        Assert.Equal(40, snapshot.Progress, 3);
    }

    [Fact]
    public void Progress_IsClampedToBounds()
    {
        Assert.Equal(100, new DownloadSnapshot { TotalLength = 10, CompletedLength = 30 }.Progress);
        Assert.Equal(0, new DownloadSnapshot { TotalLength = 0, CompletedLength = 5, MediaProgress = -1 }.Progress);
    }

    [Theory]
    [InlineData(DownloadPhase.Active, true, false, false)]
    [InlineData(DownloadPhase.Waiting, true, false, false)]
    [InlineData(DownloadPhase.Paused, false, true, false)]
    [InlineData(DownloadPhase.Complete, false, false, true)]
    [InlineData(DownloadPhase.Error, false, false, true)]
    public void PhaseCapabilities(DownloadPhase phase, bool canPause, bool canResume, bool finished)
    {
        var snapshot = new DownloadSnapshot { Phase = phase };

        Assert.Equal(canPause, snapshot.CanPause);
        Assert.Equal(canResume, snapshot.CanResume);
        Assert.Equal(finished, snapshot.IsFinished);
    }

    [Fact]
    public void FileInfo_ComputesProgressAndName()
    {
        var file = new DownloadFileInfo
        {
            Path = @"C:\downloads\dir\movie.mkv",
            Length = 400,
            CompletedLength = 100
        };

        Assert.Equal("movie.mkv", file.FileName);
        Assert.Equal(25, file.Progress, 3);
        Assert.Equal(0, new DownloadFileInfo { Length = 0, CompletedLength = 10 }.Progress);
    }
}

public class RpcNumbersTests
{
    [Theory]
    [InlineData("123", 123L)]
    [InlineData("-5", -5L)]
    [InlineData("", 0L)]
    [InlineData(null, 0L)]
    [InlineData("12.5", 0L)]
    [InlineData("abc", 0L)]
    public void ToLong(string? input, long expected) => Assert.Equal(expected, RpcNumbers.ToLong(input));

    [Fact]
    public void ToInt_Truncates()
    {
        Assert.Equal(7, RpcNumbers.ToInt("7"));
        Assert.Equal(0, RpcNumbers.ToInt(null));
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("TRUE", true)]
    [InlineData("1", true)]
    [InlineData("false", false)]
    [InlineData(null, false)]
    public void ToBool(string? input, bool expected) => Assert.Equal(expected, RpcNumbers.ToBool(input));

    [Fact]
    public void ToDouble_UsesInvariantCulture()
    {
        Assert.Equal(1.5, RpcNumbers.ToDouble("1.5"), 6);
        Assert.Equal(0, RpcNumbers.ToDouble("1,5"));
    }
}

public class ErrorCodeMapTests
{
    [Fact]
    public void KnownCodes_HaveChineseText()
    {
        Assert.Equal("资源不存在（HTTP 404 等）", ErrorCodeMap.Describe(3));
        Assert.Equal("磁盘空间不足", ErrorCodeMap.Describe(9));
        Assert.Equal("磁力链接格式错误", ErrorCodeMap.Describe(27));
    }

    [Fact]
    public void UnknownCode_IncludesTheNumber()
    {
        Assert.Equal("未知错误（999）", ErrorCodeMap.Describe(999));
        Assert.Equal("未知错误（0）", ErrorCodeMap.Describe(0));
    }

    [Fact]
    public void RemoteMessage_IsAppendedOnlyWhenPresent()
    {
        Assert.Equal("磁盘空间不足", ErrorCodeMap.Describe(9, "  "));
        Assert.Equal("磁盘空间不足：No space left", ErrorCodeMap.Describe(9, "No space left"));
    }
}

public class AppSettingsTests
{
    [Fact]
    public void Defaults_AreSane()
    {
        var settings = new AppSettings();

        Assert.Equal(5, settings.MaxConcurrentDownloads);
        Assert.Equal(64, settings.Split);
        Assert.Equal(64, settings.MaxConnectionPerServer);
        Assert.False(string.IsNullOrWhiteSpace(settings.BtTrackers));
        Assert.Equal(0, settings.MaxOverallDownloadLimit);
        Assert.True(settings.NotifyOnComplete);
        Assert.True(settings.AutoResumeSession);
        Assert.False(settings.PauseMetadata);
        Assert.Equal("Default", settings.Theme);
        Assert.Equal(AppSettings.ExitStop, settings.ExitBehavior);
        Assert.False(settings.CloseToTray);
    }

    [Fact]
    public void DefaultDownloadDirectory_IsUnderUserProfile()
    {
        var expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "AriaDownloader");

        Assert.Equal(expected, AppSettings.DefaultDownloadDirectory());
    }

    [Fact]
    public void Paths_AreUnderLocalAppData()
    {
        var root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            AppSettings.ApplicationName);

        Assert.Equal(root, AppSettings.DataDirectory);
        Assert.Equal(Path.Combine(root, "settings.json"), AppSettings.SettingsPath);
        Assert.Equal(Path.Combine(root, "engine"), new AppSettings().EngineStateDirectory);
        Assert.Equal(Path.Combine(root, "logs"), new AppSettings().LogsDirectory);
    }

    [Fact]
    public void SettingsSerializeRoundTrip()
    {
        var original = new AppSettings
        {
            DownloadDirectory = @"D:\dl",
            MaxConcurrentDownloads = 3,
            Split = 8,
            SeedTimeMinutes = 30,
            MaxOverallDownloadLimit = 123456,
            Theme = "Dark",
            PauseMetadata = true,
            ExitBehavior = AppSettings.ExitDetach,
            ProxyType = AppSettings.ProxySocks5,
            ProxyHost = "proxy.local",
            ProxyPort = 1080,
            ProxyUsername = "alice",
            ProxyPassword = "s3cr3t",
            ProxyBypass = "localhost"
        };

        var json = System.Text.Json.JsonSerializer.Serialize(original);
        var restored = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json)!;

        Assert.Equal(original.DownloadDirectory, restored.DownloadDirectory);
        Assert.Equal(original.MaxConcurrentDownloads, restored.MaxConcurrentDownloads);
        Assert.Equal(original.Split, restored.Split);
        Assert.Equal(original.SeedTimeMinutes, restored.SeedTimeMinutes);
        Assert.Equal(original.MaxOverallDownloadLimit, restored.MaxOverallDownloadLimit);
        Assert.Equal(original.Theme, restored.Theme);
        Assert.Equal(original.PauseMetadata, restored.PauseMetadata);
        Assert.Equal(AppSettings.ExitDetach, restored.ExitBehavior);
        Assert.Equal(AppSettings.ProxySocks5, restored.ProxyType);
        Assert.Equal("proxy.local", restored.ProxyHost);
        Assert.Equal(1080, restored.ProxyPort);
        Assert.Equal("alice", restored.ProxyUsername);
        Assert.Equal("s3cr3t", restored.ProxyPassword);
        Assert.Equal("localhost", restored.ProxyBypass);
    }

    [Fact]
    public void ProxyDefaultsToDisabled()
    {
        var settings = new AppSettings();

        Assert.Equal(AppSettings.ProxyNone, settings.ProxyType);
        Assert.Equal(string.Empty, settings.EffectiveProxyUri);
        Assert.False(settings.BuildProxyRpcOptions().TryGetValue("all-proxy", out var uri) && uri.Length > 0);
    }

    [Theory]
    [InlineData(AppSettings.ProxyHttp, "127.0.0.1", 8080, "http://127.0.0.1:8080")]
    [InlineData(AppSettings.ProxyHttp, "proxy.local:3128", 8080, "http://proxy.local:3128")]
    [InlineData(AppSettings.ProxySocks5, "proxy.local", 0, "socks5://proxy.local:1080")]
    [InlineData(AppSettings.ProxySocks5, "::1", 1080, "socks5://[::1]:1080")]
    [InlineData(AppSettings.ProxySocks5, "[::1]:9050", 1, "socks5://[::1]:9050")]
    [InlineData(AppSettings.ProxyHttp, "http://proxy.local:8888", 1, "http://proxy.local:8888")]
    [InlineData(AppSettings.ProxySocks5, "http://user@proxy.local:1080", 1, "socks5://proxy.local:1080")]
    [InlineData(AppSettings.ProxyHttp, "://bad", 8080, "")]
    [InlineData(AppSettings.ProxyHttp, "", 8080, "")]
    [InlineData(AppSettings.ProxyNone, "proxy.local", 8080, "")]
    [InlineData("ftp", "proxy.local", 8080, "")]
    public void ProxyUri_IsBuiltFromTheFields(string type, string host, int port, string expected)
        => Assert.Equal(expected, AppSettings.BuildProxyUri(type, host, port));

    [Fact]
    public void ProxyRpcOptions_ClearCredentialsWhenDisabled()
    {
        var disabled = new AppSettings
        {
            ProxyType = AppSettings.ProxyNone,
            ProxyUsername = "stale",
            ProxyPassword = "stale"
        }.BuildProxyRpcOptions();

        Assert.Equal(string.Empty, disabled["all-proxy"]);
        Assert.Equal(string.Empty, disabled["all-proxy-user"]);
        Assert.Equal(string.Empty, disabled["all-proxy-passwd"]);
        Assert.Equal(string.Empty, disabled["no-proxy"]);
    }

    [Fact]
    public void ProxyRpcOptions_CarryCredentialsAndBypass()
    {
        var enabled = new AppSettings
        {
            ProxyType = AppSettings.ProxyHttp,
            ProxyHost = "proxy.local",
            ProxyPort = 3128,
            ProxyUsername = " alice ",
            ProxyPassword = "s3cr3t",
            ProxyBypass = " localhost,127.0.0.1 "
        }.BuildProxyRpcOptions();

        Assert.Equal("http://proxy.local:3128", enabled["all-proxy"]);
        Assert.Equal("alice", enabled["all-proxy-user"]);
        Assert.Equal("s3cr3t", enabled["all-proxy-passwd"]);
        Assert.Equal("localhost,127.0.0.1", enabled["no-proxy"]);
    }

    [Theory]
    [InlineData("{}", AppSettings.ExitStop)]
    [InlineData("""{"CloseToTray":true}""", AppSettings.ExitTray)]
    [InlineData("""{"CloseToTray":false}""", AppSettings.ExitStop)]
    [InlineData("""{"CloseToTray":true,"ExitBehavior":"detach"}""", AppSettings.ExitDetach)]
    [InlineData("""{"CloseToTray":true,"ExitBehavior":"stop"}""", AppSettings.ExitStop)]
    [InlineData("""{"ExitBehavior":"tray"}""", AppSettings.ExitTray)]
    [InlineData("""{"ExitBehavior":"nonsense"}""", AppSettings.ExitStop)]
    public void Parse_MigratesLegacyCloseToTrayAndNormalizes(string json, string expected)
    {
        var settings = AppSettings.Parse(json);

        Assert.Equal(expected, settings.ExitBehavior);
        // The legacy boolean always mirrors the new setting afterwards.
        Assert.Equal(expected == AppSettings.ExitTray, settings.CloseToTray);
    }

    [Fact]
    public void Parse_MovesTheOldSixteenSplitDefaultToSixtyFour()
    {
        var settings = AppSettings.Parse("""{"Split":16,"MaxConnectionPerServer":16}""");

        Assert.Equal(64, settings.Split);
        Assert.Equal(64, settings.MaxConnectionPerServer);
        Assert.Equal(AppSettings.CurrentSettingsVersion, settings.SettingsVersion);
    }

    [Fact]
    public void Parse_KeepsAConfiguredSplitFromOldFiles()
    {
        var settings = AppSettings.Parse("""{"Split":8,"MaxConnectionPerServer":12}""");

        Assert.Equal(8, settings.Split);
        Assert.Equal(12, settings.MaxConnectionPerServer);
    }

    [Fact]
    public void Parse_LeavesVersionedFilesAlone()
    {
        var settings = AppSettings.Parse(
            """{"SettingsVersion":1,"Split":16,"MaxConnectionPerServer":16}""");

        Assert.Equal(16, settings.Split);
        Assert.Equal(16, settings.MaxConnectionPerServer);
    }

    [Fact]
    public void Parse_ClampsOutOfRangeSplit()
    {
        Assert.Equal(64, AppSettings.Parse("""{"SettingsVersion":1,"Split":999}""").Split);
        Assert.Equal(1, AppSettings.Parse("""{"SettingsVersion":1,"Split":-5}""").Split);
    }
}

public class Ed2kBootstrapTests
{
    [Fact]
    public void EnsureInstalled_CopiesBundledListsAndKeepsUserReplacements()
    {
        using var bundled = new TempDirectory();
        using var state = new TempDirectory();
        File.WriteAllText(Path.Combine(bundled.Path, Ed2kBootstrap.ServerListFileName), "met");
        File.WriteAllText(Path.Combine(bundled.Path, Ed2kBootstrap.NodeListFileName), "nodes");

        var directory = Ed2kBootstrap.EnsureInstalled(bundled.Path, state.Path);

        Assert.Equal(Path.Combine(state.Path, "ed2k"), directory);
        Assert.Equal("met", File.ReadAllText(Path.Combine(directory, Ed2kBootstrap.ServerListFileName)));
        Assert.Equal("nodes", File.ReadAllText(Path.Combine(directory, Ed2kBootstrap.NodeListFileName)));

        // A fresher list the user dropped in must survive the next start.
        File.WriteAllText(Path.Combine(directory, Ed2kBootstrap.ServerListFileName), "custom");
        Ed2kBootstrap.EnsureInstalled(bundled.Path, state.Path);
        Assert.Equal("custom", File.ReadAllText(Path.Combine(directory, Ed2kBootstrap.ServerListFileName)));
    }

    [Fact]
    public void EnsureInstalled_ToleratesMissingBundledFiles()
    {
        using var bundled = new TempDirectory();
        using var state = new TempDirectory();

        var directory = Ed2kBootstrap.EnsureInstalled(bundled.Path, state.Path);

        Assert.True(Directory.Exists(directory));
        Assert.False(File.Exists(Path.Combine(directory, Ed2kBootstrap.ServerListFileName)));
    }
}

public class EngineRuntimeStateTests
{
    [Fact]
    public void WriteThenRead_RoundTripsAndDeleteRemovesTheFile()
    {
        using var temp = new TempDirectory();
        var startedAt = new DateTimeOffset(2026, 11, 27, 8, 30, 0, TimeSpan.Zero);
        new EngineRuntimeState
        {
            Pid = 4321,
            Port = 61234,
            Secret = "abc123",
            StartedAt = startedAt
        }.Write(temp.Path);

        var path = EngineRuntimeState.PathFor(temp.Path);
        Assert.True(File.Exists(path));

        var restored = EngineRuntimeState.TryRead(temp.Path);
        Assert.NotNull(restored);
        Assert.Equal(4321, restored!.Pid);
        Assert.Equal(61234, restored.Port);
        Assert.Equal("abc123", restored.Secret);
        Assert.Equal(startedAt, restored.StartedAt);

        EngineRuntimeState.Delete(temp.Path);
        Assert.False(File.Exists(path));
        Assert.Null(EngineRuntimeState.TryRead(temp.Path));
    }

    [Fact]
    public void TryRead_RejectsGarbageAndIncompleteFiles()
    {
        using var temp = new TempDirectory();
        var path = EngineRuntimeState.PathFor(temp.Path);

        File.WriteAllText(path, "{ this is not json");
        Assert.Null(EngineRuntimeState.TryRead(temp.Path));

        File.WriteAllText(path, """{"Pid":0,"Port":0,"Secret":""}""");
        Assert.Null(EngineRuntimeState.TryRead(temp.Path));
    }
}

public class AddDownloadOptionsTests
{
    [Fact]
    public void ProxyIsInheritedWhenNotSet()
    {
        var options = new AddDownloadOptions { Directory = @"C:\dl" }.ToRpcOptions();

        Assert.False(options.ContainsKey("all-proxy"));
    }

    [Fact]
    public void EmptyProxyDisablesTheGlobalProxy()
    {
        var options = new AddDownloadOptions { ProxyUri = string.Empty }.ToRpcOptions();

        Assert.Equal(string.Empty, options["all-proxy"]);
        Assert.False(options.ContainsKey("all-proxy-user"));
    }

    [Fact]
    public void CustomProxyCarriesItsCredentials()
    {
        var options = new AddDownloadOptions
        {
            ProxyUri = "http://proxy.local:3128",
            ProxyUsername = "alice",
            ProxyPassword = "s3cr3t"
        }.ToRpcOptions();

        Assert.Equal("http://proxy.local:3128", options["all-proxy"]);
        Assert.Equal("alice", options["all-proxy-user"]);
        Assert.Equal("s3cr3t", options["all-proxy-passwd"]);
    }
}

internal sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ariadl-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch
        {
            // Best effort, the temp folder is disposable anyway.
        }
    }
}
