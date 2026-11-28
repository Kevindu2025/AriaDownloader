using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using AriaDownloader.Core.Diagnostics;

namespace AriaDownloader.Core.Rpc;

/// <summary>Minimal aria2 JSON-RPC client: HTTP for calls, WebSocket for notifications.</summary>
public sealed class AriaRpcClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _secret;
    private readonly string _endpoint;
    private long _nextId;

    public AriaRpcClient(int port, string secret, HttpMessageHandler? handler = null)
    {
        _endpoint = $"http://127.0.0.1:{port}/jsonrpc";
        _secret = secret ?? string.Empty;
        // Loopback traffic must never go through a system proxy: a proxy would
        // turn the request target into an absolute URI and aria2 answers 404.
        _http = handler is null
            ? new HttpClient(new SocketsHttpHandler
            {
                UseProxy = false,
                ConnectTimeout = TimeSpan.FromSeconds(5),
                PooledConnectionLifetime = TimeSpan.FromMinutes(10)
            })
            : new HttpClient(handler, disposeHandler: false);
        _http.Timeout = TimeSpan.FromSeconds(60);
    }

    public string Endpoint => _endpoint;

    public string WebSocketEndpoint =>
        _endpoint.Replace("http://", "ws://", StringComparison.Ordinal);

    public async Task<JsonElement> CallAsync(string method, CancellationToken ct, params object?[] args)
    {
        var parameters = new List<object?>();
        if (!method.StartsWith("system.", StringComparison.Ordinal) && _secret.Length > 0)
        {
            parameters.Add("token:" + _secret);
        }

        parameters.AddRange(args);

        var payload = new Dictionary<string, object?>
        {
            ["jsonrpc"] = "2.0",
            ["id"] = Interlocked.Increment(ref _nextId).ToString(),
            ["method"] = method,
            ["params"] = parameters
        };

        using var response = await _http
            .PostAsJsonAsync(_endpoint, payload, ct)
            .ConfigureAwait(false);

        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new AriaRpcException((int)response.StatusCode, body, method);
        }

        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;

        if (root.TryGetProperty("error", out var error))
        {
            var code = error.TryGetProperty("code", out var codeElement) && codeElement.TryGetInt32(out var parsed)
                ? parsed
                : -1;
            var message = error.TryGetProperty("message", out var messageElement)
                ? messageElement.GetString() ?? string.Empty
                : "unknown error";
            throw new AriaRpcException(code, message, method);
        }

        if (!root.TryGetProperty("result", out var result))
        {
            throw new AriaRpcException(-1, "响应缺少 result 字段", method);
        }

        return result.Clone();
    }

    public async Task<T?> CallAsync<T>(string method, CancellationToken ct, params object?[] args)
    {
        var element = await CallAsync(method, ct, args).ConfigureAwait(false);
        return element.ValueKind == JsonValueKind.Null
            ? default
            : JsonSerializer.Deserialize<T>(element.GetRawText(), JsonOptions);
    }

    public async Task<AriaVersionInfo> GetVersionAsync(CancellationToken ct)
    {
        var info = await CallAsync<AriaVersionInfo>("aria2.getVersion", ct).ConfigureAwait(false);
        return info ?? throw new AriaRpcException(-1, "getVersion 返回空对象", "aria2.getVersion");
    }

    public async Task<AriaGlobalStat> GetGlobalStatAsync(CancellationToken ct)
    {
        var stat = await CallAsync<AriaGlobalStat>("aria2.getGlobalStat", ct).ConfigureAwait(false);
        return stat ?? new AriaGlobalStat();
    }

    /// <summary>
    /// Maintains a WebSocket connection and invokes <paramref name="handler"/> for every
    /// notification. Reconnects until the token is cancelled.
    /// </summary>
    public async Task RunNotificationLoopAsync(
        Func<AriaNotification, Task> handler,
        CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var socket = new ClientWebSocket();
                // Same rule as the HTTP client: loopback WebSocket traffic must
                // not go through a system proxy, or the upgrade request is sent
                // as an absolute-form URI and the engine refuses it.
                using var invoker = new HttpMessageInvoker(new SocketsHttpHandler
                {
                    UseProxy = false,
                    ConnectTimeout = TimeSpan.FromSeconds(5)
                });
                await socket.ConnectAsync(new Uri(WebSocketEndpoint), invoker, ct).ConfigureAwait(false);
                AppLog.Info("RPC 通知 WebSocket 已连接");

                while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    using var message = new MemoryStream();
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await socket
                            .ReceiveAsync(new ArraySegment<byte>(buffer), ct)
                            .ConfigureAwait(false);
                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            break;
                        }

                        message.Write(buffer, 0, result.Count);
                    }
                    while (!result.EndOfMessage);

                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        break;
                    }

                    if (message.Length == 0)
                    {
                        continue;
                    }

                    try
                    {
                        using var document = JsonDocument.Parse(message.ToArray());
                        var root = document.RootElement;
                        if (!root.TryGetProperty("method", out var methodElement))
                        {
                            continue;
                        }

                        var method = methodElement.GetString() ?? string.Empty;
                        var gid = string.Empty;
                        if (root.TryGetProperty("params", out var parameters) &&
                            parameters.ValueKind == JsonValueKind.Array &&
                            parameters.GetArrayLength() > 0 &&
                            parameters[0].TryGetProperty("gid", out var gidElement))
                        {
                            gid = gidElement.GetString() ?? string.Empty;
                        }

                        await handler(new AriaNotification(method, gid)).ConfigureAwait(false);
                    }
                    catch (JsonException ex)
                    {
                        AppLog.Warn("无法解析 RPC 通知", ex);
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested)
                {
                    break;
                }

                AppLog.Warn("RPC 通知连接中断，2 秒后重连", ex);
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    public void Dispose() => _http.Dispose();

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString
    };
}

public sealed record AriaNotification(string Method, string Gid);
