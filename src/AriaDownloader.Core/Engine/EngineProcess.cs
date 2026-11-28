using System.Diagnostics;
using AriaDownloader.Core.Diagnostics;
using AriaDownloader.Core.Downloads;
using AriaDownloader.Core.Rpc;

namespace AriaDownloader.Core.Engine;

public sealed class EngineExitedEventArgs : EventArgs
{
    public int ExitCode { get; init; }
    public bool WasExpected { get; init; }
    public string StderrTail { get; init; } = string.Empty;
}

public sealed class EngineStartException : Exception
{
    public EngineStartException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}

/// <summary>
/// Owns the aria2-next child process. It is the only place that starts, watches
/// and stops the engine.
/// </summary>
public sealed class EngineProcess : IAsyncDisposable
{
    private readonly EngineOptions _options;
    private readonly object _gate = new();
    private readonly Queue<string> _stderrTail = new();
    private Process? _process;
    private CancellationTokenSource? _notificationCts;
    private Task? _notificationTask;
    private int _port;
    private string _secret = string.Empty;
    private bool _expectedExit;
    private bool _detached;
    private bool _disposed;

    public EngineProcess(EngineOptions options) => _options = options;

    public AriaRpcClient? Rpc { get; private set; }

    public DownloadService? Downloads { get; private set; }

    public AriaVersionInfo? Version { get; private set; }

    public EngineOptions Options => _options;

    /// <summary>The port the active engine actually listens on (may differ from Options.Port when adopted).</summary>
    public int Port => _port;

    /// <summary>PID of the active engine, or 0 before one is started/adopted.</summary>
    public int ProcessId => _process?.Id ?? 0;

    /// <summary>True when this object attached to an engine that outlived a previous UI process.</summary>
    public bool WasAdopted { get; private set; }

    public bool IsRunning
    {
        get
        {
            try
            {
                return _process is { HasExited: false };
            }
            catch
            {
                return false;
            }
        }
    }

    public event EventHandler<EngineExitedEventArgs>? Exited;

    public event EventHandler<AriaNotification>? Notification;

    public async Task StartAsync(TimeSpan? timeout = null, CancellationToken ct = default)
    {
        if (IsRunning)
        {
            return;
        }

        if (!File.Exists(_options.ExecutablePath))
        {
            throw new EngineStartException(
                $"找不到下载引擎：{_options.ExecutablePath}\n请把 aria2-next.exe 放到应用的 engine 目录，或在设置中指定路径。");
        }

        Directory.CreateDirectory(_options.StateDirectory);
        Directory.CreateDirectory(_options.DownloadDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(_options.LogFile)!);

        // A detached engine must outlive the UI, so its stdio cannot be piped
        // to us: the pipes would close with the UI process.
        var captureOutput = _options.StopWithProcess;

        var startInfo = new ProcessStartInfo
        {
            FileName = _options.ExecutablePath,
            WorkingDirectory = Path.GetDirectoryName(_options.ExecutablePath)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = captureOutput,
            RedirectStandardError = captureOutput,
            StandardOutputEncoding = captureOutput ? System.Text.Encoding.UTF8 : null,
            StandardErrorEncoding = captureOutput ? System.Text.Encoding.UTF8 : null
        };

        foreach (var argument in _options.BuildArguments())
        {
            startInfo.ArgumentList.Add(argument);
        }

        var process = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = true
        };
        process.Exited += OnProcessExited;
        if (captureOutput)
        {
            process.OutputDataReceived += OnOutputData;
            process.ErrorDataReceived += OnErrorData;
        }

        try
        {
            if (!process.Start())
            {
                throw new EngineStartException("无法启动 aria2-next 进程。");
            }
        }
        catch (Exception ex) when (ex is not EngineStartException)
        {
            throw new EngineStartException($"启动 aria2-next 失败：{ex.Message}", ex);
        }

        _process = process;
        _detached = false;
        WasAdopted = false;
        _port = _options.Port;
        _secret = _options.Secret;

        if (captureOutput)
        {
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }

        if (_options.StopWithProcess)
        {
            AppDomain.CurrentDomain.ProcessExit += OnHostProcessExit;
        }

        AppLog.Info($"已启动 aria2-next，PID={process.Id}，端口={_port}");

        Rpc = new AriaRpcClient(_port, _secret);
        Downloads = new DownloadService(Rpc);

        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(25));
        Exception? lastError = null;

        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();

            if (process.HasExited)
            {
                throw new EngineStartException(
                    $"aria2-next 启动后立即退出（退出码 {process.ExitCode}）。\n{GetStderrTail()}");
            }

            try
            {
                Version = await Rpc.GetVersionAsync(ct).ConfigureAwait(false);
                break;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastError = ex;
            }

            await Task.Delay(250, ct).ConfigureAwait(false);
        }

        if (Version is null)
        {
            throw new EngineStartException(
                $"aria2-next 在 {timeout?.TotalSeconds ?? 25:0} 秒内没有响应 RPC。\n{GetStderrTail()}",
                lastError);
        }

        if (!string.Equals(Version.Product, "aria2-next", StringComparison.OrdinalIgnoreCase))
        {
            AppLog.Warn($"RPC 引擎的 product 字段为 '{Version.Product}'，预期为 aria2-next。");
        }

        AppLog.Info($"引擎就绪：{Version.Product ?? "aria2"} {Version.Version}");

        WriteRuntimeState();
        StartNotificationLoop();
    }

    public async Task StopAsync(TimeSpan? timeout = null)
    {
        _expectedExit = true;
        _notificationCts?.Cancel();

        var process = _process;
        if (process is not null && !process.HasExited)
        {
            try
            {
                if (Rpc is not null)
                {
                    using var shutdownCts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                    await Rpc.CallAsync("aria2.shutdown", shutdownCts.Token).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("aria2.shutdown 调用失败，将直接结束进程", ex);
            }

            using var waitCts = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(8));
            try
            {
                await process.WaitForExitAsync(waitCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                AppLog.Warn("引擎未在超时内退出，强制结束。");
                KillProcessTree(process);
            }
        }

        EngineRuntimeState.Delete(_options.StateDirectory);
        AppDomain.CurrentDomain.ProcessExit -= OnHostProcessExit;
        AppLog.Info("aria2-next 已停止。");
    }

    /// <summary>
    /// Attaches to an engine left running by a previous UI instance, using the
    /// endpoint recorded in <c>runtime.json</c>. Returns false (and removes the
    /// stale file) when the recorded process is gone or is not our engine.
    /// </summary>
    public async Task<bool> TryAdoptAsync(TimeSpan? timeout = null, CancellationToken ct = default)
    {
        if (IsRunning)
        {
            return true;
        }

        var state = EngineRuntimeState.TryRead(_options.StateDirectory);
        if (state is null)
        {
            return false;
        }

        Process? process = null;
        try
        {
            process = Process.GetProcessById(state.Pid);
            if (process.HasExited || !LooksLikeEngine(process))
            {
                process.Dispose();
                EngineRuntimeState.Delete(_options.StateDirectory);
                return false;
            }
        }
        catch (Exception ex)
        {
            process?.Dispose();
            AppLog.Info($"未找到可接管的后台引擎（PID={state.Pid}）：{ex.Message}");
            EngineRuntimeState.Delete(_options.StateDirectory);
            return false;
        }

        var rpc = new AriaRpcClient(state.Port, state.Secret);
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(8));
        Exception? lastError = null;

        try
        {
            AriaVersionInfo? version = null;
            while (DateTime.UtcNow < deadline)
            {
                ct.ThrowIfCancellationRequested();
                if (process.HasExited)
                {
                    break;
                }

                try
                {
                    version = await rpc.GetVersionAsync(ct).ConfigureAwait(false);
                    break;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    lastError = ex;
                }

                await Task.Delay(250, ct).ConfigureAwait(false);
            }

            if (version is null)
            {
                throw new EngineStartException(
                    $"后台引擎（PID={state.Pid}，端口={state.Port}）没有响应 RPC。", lastError);
            }

            _process = process;
            process.EnableRaisingEvents = true;
            process.Exited += OnProcessExited;

            _port = state.Port;
            _secret = state.Secret;
            WasAdopted = true;
            _detached = false;
            Version = version;
            Rpc = rpc;
            Downloads = new DownloadService(rpc);

            if (_options.StopWithProcess)
            {
                AppDomain.CurrentDomain.ProcessExit += OnHostProcessExit;
            }

            StartNotificationLoop();
            AppLog.Info($"已接管后台引擎：{version.Product ?? "aria2"} {version.Version}，PID={state.Pid}，端口={_port}");
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            rpc.Dispose();
            process.Dispose();
            EngineRuntimeState.Delete(_options.StateDirectory);
            AppLog.Warn($"接管后台引擎失败，将重新启动：{ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Releases the process without stopping it and without deleting
    /// <c>runtime.json</c>, so the next UI launch can take over again.
    /// </summary>
    public async Task DetachAsync()
    {
        if (_detached)
        {
            return;
        }

        _detached = true;
        _expectedExit = true;
        _notificationCts?.Cancel();

        var task = _notificationTask;
        if (task is not null)
        {
            try
            {
                await task.ConfigureAwait(false);
            }
            catch
            {
                // The loop only ends with cancellation.
            }
        }

        var process = _process;
        if (process is not null)
        {
            try
            {
                process.EnableRaisingEvents = false;
                process.Exited -= OnProcessExited;
            }
            catch
            {
                // Already gone.
            }
        }

        AppDomain.CurrentDomain.ProcessExit -= OnHostProcessExit;
        AppLog.Info($"已与后台引擎分离（PID={process?.Id}，端口={_port}），应用退出后继续下载。");
    }

    private void StartNotificationLoop()
    {
        _notificationCts = new CancellationTokenSource();
        _notificationTask = Task.Run(async () =>
        {
            try
            {
                await Rpc!.RunNotificationLoopAsync(
                    notification =>
                    {
                        Notification?.Invoke(this, notification);
                        return Task.CompletedTask;
                    },
                    _notificationCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Normal shutdown.
            }
        });
    }

    private void WriteRuntimeState()
    {
        try
        {
            new EngineRuntimeState
            {
                Pid = _process?.Id ?? 0,
                Port = _port,
                Secret = _secret,
                StartedAt = DateTimeOffset.UtcNow
            }.Write(_options.StateDirectory);
        }
        catch (Exception ex)
        {
            // Adoption is a convenience; never fail startup over it.
            AppLog.Warn("无法写入后台引擎状态文件", ex);
        }
    }

    private static bool LooksLikeEngine(Process process)
    {
        try
        {
            return process.ProcessName.StartsWith("aria2", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Stops then starts the engine with the same options.</summary>
    public async Task RestartAsync(CancellationToken ct = default)
    {
        await StopAsync().ConfigureAwait(false);
        Rpc?.Dispose();
        Rpc = null;
        Downloads = null;
        Version = null;
        _expectedExit = false;
        _detached = false;
        await StartAsync(ct: ct).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (!_detached)
        {
            await StopAsync().ConfigureAwait(false);
        }
        else
        {
            // Detached on purpose: only release our handle, keep the engine.
            _process?.Dispose();
        }

        _notificationCts?.Dispose();
        Rpc?.Dispose();
    }

    private void OnHostProcessExit(object? sender, EventArgs e)
    {
        if (_process is { HasExited: false })
        {
            KillProcessTree(_process);
        }
    }

    private static void KillProcessTree(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch
        {
            // The process may already be gone.
        }
    }

    private void OnOutputData(object? sender, DataReceivedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(e.Data))
        {
            AppLog.Info("[engine] " + e.Data);
        }
    }

    private void OnErrorData(object? sender, DataReceivedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(e.Data))
        {
            return;
        }

        lock (_gate)
        {
            _stderrTail.Enqueue(e.Data);
            while (_stderrTail.Count > 40)
            {
                _stderrTail.Dequeue();
            }
        }

        AppLog.Warn("[engine] " + e.Data);
    }

    private string GetStderrTail()
    {
        lock (_gate)
        {
            return _stderrTail.Count == 0
                ? "（引擎没有输出错误信息）"
                : string.Join(Environment.NewLine, _stderrTail);
        }
    }

    private void OnProcessExited(object? sender, EventArgs e)
    {
        if (_detached)
        {
            return;
        }

        var process = _process;
        if (process is null)
        {
            return;
        }

        int exitCode;
        try
        {
            exitCode = process.ExitCode;
        }
        catch
        {
            exitCode = -1;
        }

        var expected = _expectedExit;
        AppLog.Info($"aria2-next 已退出，退出码={exitCode}，预期={expected}");

        if (!expected)
        {
            Exited?.Invoke(this, new EngineExitedEventArgs
            {
                ExitCode = exitCode,
                WasExpected = false,
                StderrTail = GetStderrTail()
            });
        }
    }
}
