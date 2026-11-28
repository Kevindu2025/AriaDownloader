using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using AriaDownloader.Core.Downloads;
using AriaDownloader.Core.Engine;
using AriaDownloader.Core.Settings;

// End-to-end smoke test: serve a local file over HTTP with range support,
// let aria2-next download it through the RPC API, verify the bytes and shut down.

if (Environment.GetEnvironmentVariable("ARIA2_RPC_PROBE_PORT") is { Length: > 0 } probePort)
{
    using var probe = new AriaDownloader.Core.Rpc.AriaRpcClient(
        int.Parse(probePort),
        Environment.GetEnvironmentVariable("ARIA2_RPC_PROBE_SECRET") ?? "test123");
    try
    {
        var info = await probe.GetVersionAsync(CancellationToken.None);
        Console.WriteLine($"PROBE OK: {info.Product} {info.Version} endpoint={probe.Endpoint}");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"PROBE FAIL: {ex}");
    }

    return 0;
}

var root = Path.Combine(Path.GetTempPath(), "aria2next_smoke_" + Guid.NewGuid().ToString("N"));
var downloadDir = Path.Combine(root, "downloads");
var stateDir = Path.Combine(root, "state");
var logsDir = Path.Combine(root, "logs");
Directory.CreateDirectory(downloadDir);
Directory.CreateDirectory(stateDir);
Directory.CreateDirectory(logsDir);

var payload = RandomNumberGenerator.GetBytes(3 * 1024 * 1024 + 12345);
var expectedHash = Convert.ToHexString(SHA256.HashData(payload));

var listener = new HttpListener();
var httpPort = GetFreePort();
listener.Prefixes.Add($"http://127.0.0.1:{httpPort}/");
listener.Start();

var serveTask = Task.Run(async () =>
{
    while (listener.IsListening)
    {
        HttpListenerContext context;
        try
        {
            context = await listener.GetContextAsync();
        }
        catch
        {
            break;
        }

        _ = Task.Run(() => Serve(context, payload, context.Request.Url?.AbsolutePath.Contains("slow", StringComparison.Ordinal) == true));
    }
});

var enginePort = GetFreePort();
var settings = new AppSettings
{
    DownloadDirectory = downloadDir,
    RpcToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(),
    MaxConcurrentDownloads = 4,
    Split = 4,
    MaxConnectionPerServer = 4,
    AutoResumeSession = false
};

var options = new EngineOptions
{
    ExecutablePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "engine", "aria2-next.exe")),
    Port = enginePort,
    Secret = settings.RpcToken,
    DownloadDirectory = downloadDir,
    StateDirectory = stateDir,
    SessionFile = Path.Combine(stateDir, "session.txt"),
    LogFile = Path.Combine(logsDir, "engine.log"),
    Split = 4,
    MaxConnectionPerServer = 4,
    MaxConcurrentDownloads = 4,
    ResumeSession = false
};

await using var engine = new EngineProcess(options);
var exitTcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
engine.Exited += (_, args) => exitTcs.TrySetResult(args.ExitCode);

var sw = Stopwatch.StartNew();
await engine.StartAsync();
Console.WriteLine($"engine: {engine.Version?.Product} {engine.Version?.Version} on port {enginePort} ({sw.ElapsedMilliseconds} ms)");

var downloads = engine.Downloads!;
var url = $"http://127.0.0.1:{httpPort}/payload.bin";
var gid = await downloads.AddUriAsync(new[] { url }, new AddDownloadOptions
{
    Directory = downloadDir,
    Split = 4,
    MaxConnectionPerServer = 4
}, CancellationToken.None);
Console.WriteLine($"added gid={gid}");

DownloadSnapshot? final = null;
var deadline = DateTime.UtcNow.AddSeconds(60);
while (DateTime.UtcNow < deadline)
{
    await Task.Delay(300);
    var all = await downloads.GetAllAsync(CancellationToken.None);
    var item = all.FirstOrDefault(d => d.Gid == gid);
    if (item is not null)
    {
        Console.WriteLine($"  {item.Phase,-8} {item.Progress,6:0.0}%  {item.CompletedLength}/{item.TotalLength}  {item.DownloadSpeed / 1024.0:0.0} KiB/s  {item.Kind}");
        if (item.Phase is DownloadPhase.Complete or DownloadPhase.Error)
        {
            final = item;
            break;
        }
    }
}

if (final is null)
{
    throw new Exception("download did not finish in time");
}

if (final.Phase != DownloadPhase.Complete)
{
    throw new Exception($"download failed: {ErrorCodeMap.Describe(final.ErrorCode, final.ErrorMessage)}");
}

var file = Directory.GetFiles(downloadDir, "*", SearchOption.AllDirectories).FirstOrDefault()
           ?? throw new Exception("downloaded file not found");
var actualHash = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(file)));
Console.WriteLine($"file: {file} ({new FileInfo(file).Length} bytes)");
Console.WriteLine($"sha256: {(actualHash == expectedHash ? "OK" : "MISMATCH " + actualHash)}");
if (actualHash != expectedHash)
{
    throw new Exception("checksum mismatch");
}

var stat = await downloads.GetGlobalStatAsync(CancellationToken.None);
Console.WriteLine($"global: active={stat.ActiveCount} waiting={stat.WaitingCount} stopped={stat.StoppedCount}");

// --- files / options / pause-resume ------------------------------------------------
var files = await downloads.GetFilesAsync(gid, CancellationToken.None);
Assert(files.Count == 1, $"expected 1 file, got {files.Count}");
Assert(files[0].Index == 1 && files[0].Selected, "file index/selection wrong");
Console.WriteLine($"files: {files[0].FileName} ({files[0].Length} bytes, selected={files[0].Selected})");

await downloads.SetGlobalLimitsAsync(1024 * 1024, 512 * 1024, CancellationToken.None);
var limited = await downloads.GetGlobalStatAsync(CancellationToken.None);
Assert(limited.DownloadSpeedValue >= 0, "global stat broken");
await downloads.SetGlobalLimitsAsync(0, 0, CancellationToken.None);
await downloads.SetMaxConcurrentDownloadsAsync(3, CancellationToken.None);
Console.WriteLine("global limits applied and cleared");

// --- proxy: live update, bypass and per-task override ------------------------------
var deadProxyPort = GetFreePort(); // nothing listens there
var proxyUri = $"http://127.0.0.1:{deadProxyPort}";
await downloads.SetProxyAsync(proxyUri, string.Empty, string.Empty, "localhost", CancellationToken.None);

using (var rpc = new AriaDownloader.Core.Rpc.AriaRpcClient(enginePort, settings.RpcToken))
{
    var option = await rpc.CallAsync("aria2.getGlobalOption", CancellationToken.None);
    Assert(option.GetProperty("all-proxy").GetString() == proxyUri, "global proxy was not stored");
    Assert(option.GetProperty("no-proxy").GetString() == "localhost", "proxy bypass was not stored");
}
Console.WriteLine($"global proxy set to {proxyUri}");

var proxiedGid = await downloads.AddUriAsync(new[] { $"http://127.0.0.1:{httpPort}/proxied.bin" }, new AddDownloadOptions
{
    Directory = Path.Combine(downloadDir, "proxy"),
    Split = 1,
    MaxConnectionPerServer = 1
}, CancellationToken.None);

var proxied = await WaitForAsync(
    downloads, proxiedGid,
    s => s.Phase is DownloadPhase.Error or DownloadPhase.Complete,
    TimeSpan.FromSeconds(30));
Assert(proxied is not null, "task with a dead proxy did not settle");
Assert(proxied!.Phase == DownloadPhase.Error,
    "download bypassed the unreachable global proxy");
Console.WriteLine($"proxy is in effect: task failed with {ErrorCodeMap.Describe(proxied.ErrorCode)}");
await downloads.RemoveCompletelyAsync(proxiedGid, CancellationToken.None);

// An empty per-task all-proxy must win over the dead global proxy.
var directGid = await downloads.AddUriAsync(new[] { url }, new AddDownloadOptions
{
    Directory = Path.Combine(downloadDir, "direct"),
    Split = 2,
    MaxConnectionPerServer = 2,
    ProxyUri = string.Empty
}, CancellationToken.None);
var direct = await WaitForAsync(
    downloads, directGid,
    s => s.Phase is DownloadPhase.Complete or DownloadPhase.Error,
    TimeSpan.FromSeconds(60));
Assert(direct is not null && direct.Phase == DownloadPhase.Complete,
    "per-task direct connection did not bypass the global proxy");
Console.WriteLine("per-task direct proxy OK");
await downloads.RemoveCompletelyAsync(directGid, CancellationToken.None);

await downloads.SetProxyAsync(string.Empty, string.Empty, string.Empty, string.Empty, CancellationToken.None);
using (var rpc = new AriaDownloader.Core.Rpc.AriaRpcClient(enginePort, settings.RpcToken))
{
    var option = await rpc.CallAsync("aria2.getGlobalOption", CancellationToken.None);
    // aria2 omits options that are empty, so "missing" means "cleared".
    var cleared = !option.TryGetProperty("all-proxy", out var value) ||
                  string.IsNullOrEmpty(value.GetString());
    Assert(cleared, "global proxy was not cleared");
}
Console.WriteLine("global proxy cleared");

var slowGid = await downloads.AddUriAsync(new[] { $"http://127.0.0.1:{httpPort}/slow.bin" }, new AddDownloadOptions
{
    Directory = downloadDir,
    Split = 1,
    MaxConnectionPerServer = 1
}, CancellationToken.None);

await Task.Delay(1200);
await downloads.PauseAsync(slowGid, CancellationToken.None);
var paused = await WaitForAsync(downloads, slowGid, s => s.Phase == DownloadPhase.Paused, TimeSpan.FromSeconds(10));
Assert(paused is not null, "task did not reach the paused state");
Console.WriteLine($"paused at {paused!.Progress:0.0}% ({paused.CompletedLength} bytes)");

await downloads.ChangeOptionAsync(slowGid,
    new Dictionary<string, string> { ["max-download-limit"] = "65536" }, CancellationToken.None);
await downloads.UnpauseAsync(slowGid, CancellationToken.None);
var resumed = await WaitForAsync(downloads, slowGid, s => s.Phase == DownloadPhase.Active, TimeSpan.FromSeconds(10));
Assert(resumed is not null, "task did not resume");
Console.WriteLine($"resumed, speed {resumed!.DownloadSpeed / 1024.0:0.0} KiB/s");

await downloads.RemoveCompletelyAsync(slowGid, CancellationToken.None);
Assert(await WaitForAsync(downloads, slowGid, _ => true, TimeSpan.FromSeconds(5), requireAbsent: true) is null,
    "removed task is still listed");
Console.WriteLine("pause / change-option / resume / remove OK");

// --- error path + retry ------------------------------------------------------------
var badGid = await downloads.AddUriAsync(new[] { $"http://127.0.0.1:{httpPort}/missing" }, new AddDownloadOptions
{
    Directory = downloadDir
}, CancellationToken.None);

var failed = await WaitForAsync(downloads, badGid, s => s.Phase == DownloadPhase.Error, TimeSpan.FromSeconds(30));
Assert(failed is not null, "404 task did not fail");
Assert(failed!.ErrorCode != 0, "error code missing");
Console.WriteLine($"404 -> {ErrorCodeMap.Describe(failed.ErrorCode)}");

var retriedGid = await downloads.RetryAsync(failed, CancellationToken.None);
Assert(!string.IsNullOrEmpty(retriedGid) && retriedGid != badGid, "retry did not create a new gid");
await downloads.RemoveCompletelyAsync(retriedGid, CancellationToken.None);
await downloads.RemoveCompletelyAsync(badGid, CancellationToken.None);
Console.WriteLine($"retry -> new gid {retriedGid}");

// --- .torrent (no peers, metadata only) --------------------------------------------
var torrentPayload = RandomNumberGenerator.GetBytes(200 * 1024);
var torrentPath = Path.Combine(root, "sample.torrent");
await File.WriteAllBytesAsync(torrentPath,
    BuildTorrent("sample.bin", torrentPayload, 16 * 1024));

var torrentGid = await downloads.AddTorrentAsync(torrentPath, new AddDownloadOptions
{
    Directory = Path.Combine(downloadDir, "torrent")
}, CancellationToken.None);
Console.WriteLine($"torrent gid={torrentGid}");

var torrentTask = await WaitForAsync(downloads, torrentGid, s => s.Files.Count > 0, TimeSpan.FromSeconds(20));
Assert(torrentTask is not null, "torrent metadata never appeared");
Assert(torrentTask!.Kind == "BT", $"torrent kind was {torrentTask.Kind}");
Assert(torrentTask.TotalLength == torrentPayload.Length,
    $"torrent length {torrentTask.TotalLength} != {torrentPayload.Length}");
Console.WriteLine($"torrent: {torrentTask.Name} {torrentTask.TotalLength} bytes, {torrentTask.Files.Count} file(s), infoHash={torrentTask.InfoHash[..Math.Min(12, torrentTask.InfoHash.Length)]}…");

await downloads.PauseAsync(torrentGid, CancellationToken.None);
await downloads.SelectFilesAsync(torrentGid, new[] { 1 }, CancellationToken.None);
await downloads.UnpauseAsync(torrentGid, CancellationToken.None);
await downloads.RemoveCompletelyAsync(torrentGid, CancellationToken.None);
Console.WriteLine("torrent pause / select-file / resume / remove OK");

// --- detached engine: outlive the UI, adopt it, then stop it -----------------------
var detachRoot = Path.Combine(root, "detach");
var detachStateDir = Path.Combine(detachRoot, "state");
var detachDownloadDir = Path.Combine(detachRoot, "downloads");
Directory.CreateDirectory(detachStateDir);
Directory.CreateDirectory(detachDownloadDir);

var detachPort = GetFreePort();
var detachSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
var detachOptions = new EngineOptions
{
    ExecutablePath = options.ExecutablePath,
    Port = detachPort,
    Secret = detachSecret,
    DownloadDirectory = detachDownloadDir,
    StateDirectory = detachStateDir,
    SessionFile = Path.Combine(detachStateDir, "session.txt"),
    LogFile = Path.Combine(detachRoot, "engine.log"),
    Split = 2,
    MaxConnectionPerServer = 2,
    MaxConcurrentDownloads = 2,
    ResumeSession = false,
    StopWithProcess = false
};

var runtimePath = EngineRuntimeState.PathFor(detachStateDir);
await using var detached = new EngineProcess(detachOptions);
await detached.StartAsync();
Assert(File.Exists(runtimePath), "runtime.json was not written after start");

var recorded = EngineRuntimeState.TryRead(detachStateDir);
Assert(recorded is not null, "runtime.json could not be read back");
Assert(recorded!.Pid == detached.ProcessId, "runtime.json holds the wrong pid");
Assert(recorded.Port == detachPort && recorded.Secret == detachSecret, "runtime.json holds the wrong endpoint");

var adoptionOptions = new EngineOptions
{
    ExecutablePath = options.ExecutablePath,
    Port = GetFreePort(), // deliberately different from the running engine
    Secret = "wrong-secret",
    DownloadDirectory = detachDownloadDir,
    StateDirectory = detachStateDir,
    SessionFile = Path.Combine(detachStateDir, "session.txt"),
    LogFile = Path.Combine(detachRoot, "engine.log"),
    ResumeSession = false,
    StopWithProcess = false
};

var adoptedSw = Stopwatch.StartNew();
await using (var adopted = new EngineProcess(adoptionOptions))
{
    Assert(await adopted.TryAdoptAsync(), "TryAdoptAsync did not find the running engine");
    Assert(adopted.WasAdopted, "WasAdopted was false");
    Assert(adopted.Port == detachPort, $"adopted port {adopted.Port} != {detachPort}");
    var adoptedStat = await adopted.Downloads!.GetGlobalStatAsync(CancellationToken.None);
    Console.WriteLine($"adopted engine PID={adopted.ProcessId} port={adopted.Port} ({adoptedSw.ElapsedMilliseconds} ms, active={adoptedStat.ActiveCount})");

    await adopted.DetachAsync();
}

Assert(detached.IsRunning, "DetachAsync stopped the engine");
Assert(File.Exists(runtimePath), "DetachAsync deleted runtime.json");
var stillReachable = await detached.Downloads!.GetGlobalStatAsync(CancellationToken.None);
Console.WriteLine($"detached engine still reachable (active={stillReachable.ActiveCount})");

await detached.StopAsync();
Assert(!File.Exists(runtimePath), "StopAsync did not delete runtime.json");

await using (var stale = new EngineProcess(adoptionOptions))
{
    Assert(!await stale.TryAdoptAsync(TimeSpan.FromSeconds(2)), "adopted an engine that was already stopped");
}

Console.WriteLine("detach / adopt / stop OK");

await downloads.RemoveCompletelyAsync(gid, CancellationToken.None);
await engine.StopAsync();
listener.Stop();
Console.WriteLine("smoke test passed");

try
{
    Directory.Delete(root, recursive: true);
}
catch
{
    // The engine may still hold a log handle for a moment.
}

return 0;

static int GetFreePort()
{
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    return ((IPEndPoint)listener.LocalEndpoint).Port;
}

static void Assert(bool condition, string message)
{
    if (!condition)
    {
        throw new Exception("assertion failed: " + message);
    }
}

static async Task<DownloadSnapshot?> WaitForAsync(
    DownloadService downloads,
    string gid,
    Func<DownloadSnapshot, bool> predicate,
    TimeSpan timeout,
    bool requireAbsent = false)
{
    var deadline = DateTime.UtcNow + timeout;
    while (DateTime.UtcNow < deadline)
    {
        var all = await downloads.GetAllAsync(CancellationToken.None);
        var item = all.FirstOrDefault(d => d.Gid == gid);
        if (requireAbsent)
        {
            if (item is null)
            {
                return null;
            }
        }
        else if (item is not null && predicate(item))
        {
            return item;
        }

        await Task.Delay(200);
    }

    return null;
}

static byte[] BuildTorrent(string name, byte[] data, int pieceLength)
{
    using var pieces = new MemoryStream();
    for (var offset = 0; offset < data.Length; offset += pieceLength)
    {
        var length = Math.Min(pieceLength, data.Length - offset);
        pieces.Write(SHA1.HashData(data.AsSpan(offset, length)));
    }

    using var stream = new MemoryStream();

    void Text(string value)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(value);
        stream.Write(System.Text.Encoding.ASCII.GetBytes(bytes.Length + ":"));
        stream.Write(bytes);
    }

    void Bytes(byte[] value)
    {
        stream.Write(System.Text.Encoding.ASCII.GetBytes(value.Length + ":"));
        stream.Write(value);
    }

    void Integer(long value) => stream.Write(System.Text.Encoding.ASCII.GetBytes("i" + value + "e"));

    stream.Write("d8:announce"u8);
    Text("http://127.0.0.1:1/announce");
    stream.Write("4:infod"u8);
    stream.Write("6:length"u8);
    Integer(data.Length);
    stream.Write("4:name"u8);
    Text(name);
    stream.Write("12:piece length"u8);
    Integer(pieceLength);
    stream.Write("6:pieces"u8);
    Bytes(pieces.ToArray());
    stream.Write("ee"u8);
    return stream.ToArray();
}

static async Task Serve(HttpListenerContext context, byte[] payload, bool slow)
{
    try
    {
        var request = context.Request;
        var response = context.Response;
        response.Headers["Accept-Ranges"] = "bytes";
        response.ContentType = "application/octet-stream";

        if (request.Url?.AbsolutePath.EndsWith("/missing", StringComparison.Ordinal) == true)
        {
            response.StatusCode = 404;
            var body = "not found"u8.ToArray();
            response.ContentLength64 = body.Length;
            await response.OutputStream.WriteAsync(body);
            response.Close();
            return;
        }

        if (slow)
        {
            response.StatusCode = 200;
            response.ContentLength64 = payload.Length;
            const int chunk = 64 * 1024;
            for (var offset = 0; offset < payload.Length; offset += chunk)
            {
                var length = Math.Min(chunk, payload.Length - offset);
                await response.OutputStream.WriteAsync(payload.AsMemory(offset, length));
                await response.OutputStream.FlushAsync();
                await Task.Delay(120);
            }

            response.Close();
            return;
        }

        var range = request.Headers["Range"];
        if (!string.IsNullOrEmpty(range) && range.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
        {
            var spec = range["bytes=".Length..];
            var parts = spec.Split('-');
            var start = long.Parse(parts[0]);
            var end = parts.Length > 1 && parts[1].Length > 0 ? long.Parse(parts[1]) : payload.Length - 1;
            end = Math.Min(end, payload.Length - 1);
            var length = (int)Math.Max(0, end - start + 1);

            response.StatusCode = 206;
            response.Headers["Content-Range"] = $"bytes {start}-{end}/{payload.Length}";
            response.ContentLength64 = length;
            await response.OutputStream.WriteAsync(payload.AsMemory((int)start, length));
        }
        else
        {
            response.StatusCode = 200;
            response.ContentLength64 = payload.Length;
            await response.OutputStream.WriteAsync(payload);
        }

        response.Close();
    }
    catch
    {
        try { context.Response.Abort(); } catch { }
    }
}
