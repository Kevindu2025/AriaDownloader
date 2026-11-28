namespace AriaDownloader.Core.Rpc;

/// <summary>An error returned by aria2's JSON-RPC endpoint.</summary>
public sealed class AriaRpcException : Exception
{
    public AriaRpcException(int code, string message, string method)
        : base($"{method} 失败（错误码 {code}）：{message}")
    {
        Code = code;
        Method = method;
        RpcMessage = message;
    }

    public int Code { get; }

    public string Method { get; }

    public string RpcMessage { get; }
}
