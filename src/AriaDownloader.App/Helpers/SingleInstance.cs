using System.IO.Pipes;
using AriaDownloader.Core.Diagnostics;

namespace AriaDownloader.App.Helpers;

/// <summary>
/// Keeps a single UI process. The first instance owns a mutex and listens on a
/// named pipe; a second launch sends one byte over that pipe (so the running
/// window can be brought to the front) and exits instead of starting a second
/// engine.
/// </summary>
public static class SingleInstance
{
    private const string MutexName = @"Local\AriaDownloader.SingleInstance";
    private const string PipeName = "AriaDownloader.Activate";
    private const byte ActivateMessage = 1;

    private static Mutex? _mutex;
    private static CancellationTokenSource? _lifetime;

    /// <summary>Returns true when this process is the first instance.</summary>
    public static bool TryAcquire()
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        return createdNew;
    }

    /// <summary>Best-effort notification to the running instance.</summary>
    public static void SignalExisting()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(2000);
            client.WriteByte(ActivateMessage);
            client.Flush();
        }
        catch (Exception ex)
        {
            // A stale pipe is harmless: the mutex already decided to exit.
            AppLog.Warn("无法通知已在运行的实例", ex);
        }
    }

    /// <summary>Starts the listener thread. <paramref name="activate"/> runs on a worker thread.</summary>
    public static void StartListening(Action activate)
    {
        _lifetime = new CancellationTokenSource();
        var token = _lifetime.Token;

        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(
                        PipeName,
                        PipeDirection.In,
                        maxNumberOfServerInstances: 1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(token).ConfigureAwait(false);

                    var buffer = new byte[1];
                    if (await server.ReadAsync(buffer, token).ConfigureAwait(false) == 1)
                    {
                        activate();
                    }
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    AppLog.Warn("单实例管道异常", ex);
                    try
                    {
                        await Task.Delay(500, token).ConfigureAwait(false);
                    }
                    catch
                    {
                        return;
                    }
                }
            }
        });
    }

    public static void StopListening()
    {
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = null;
    }
}
