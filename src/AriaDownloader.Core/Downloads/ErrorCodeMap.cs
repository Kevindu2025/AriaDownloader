namespace AriaDownloader.Core.Downloads;

/// <summary>Maps aria2 exit codes to user facing Chinese descriptions.</summary>
public static class ErrorCodeMap
{
    private static readonly Dictionary<int, string> Messages = new()
    {
        [1] = "未知错误",
        [2] = "操作超时",
        [3] = "资源不存在（HTTP 404 等）",
        [4] = "达到 --max-file-not-found 限制",
        [5] = "下载速度过慢，连接被放弃",
        [6] = "网络问题（DNS、连接被重置等）",
        [7] = "还有未完成的下载",
        [8] = "服务器不支持断点续传",
        [9] = "磁盘空间不足",
        [10] = "分片大小与已有文件不一致",
        [11] = "重复下载同一文件",
        [12] = "重复的 BT info hash",
        [13] = "文件已存在",
        [14] = "文件重命名失败",
        [15] = "无法打开已存在的文件",
        [16] = "无法创建或截断文件",
        [17] = "文件系统错误",
        [18] = "无法创建目录",
        [19] = "域名解析失败",
        [20] = "Metalink 解析失败",
        [21] = "FTP 命令失败",
        [22] = "HTTP 响应头异常",
        [23] = "重定向次数过多",
        [24] = "HTTP 认证失败",
        [25] = "种子文件解析失败",
        [26] = "种子文件损坏或缺少年信息",
        [27] = "磁力链接格式错误",
        [28] = "无法识别的选项",
        [29] = "服务器暂时无法处理请求",
        [30] = "JSON-RPC 请求解析失败",
        [31] = "保留错误码",
        [32] = "校验和不匹配"
    };

    public static string Describe(int code) => Messages.TryGetValue(code, out var text) ? text : $"未知错误（{code}）";

    public static string Describe(int code, string? remoteMessage)
    {
        var local = Describe(code);
        return string.IsNullOrWhiteSpace(remoteMessage) ? local : $"{local}：{remoteMessage}";
    }
}
