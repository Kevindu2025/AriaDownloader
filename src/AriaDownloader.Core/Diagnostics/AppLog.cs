using System.Text;

namespace AriaDownloader.Core.Diagnostics;

/// <summary>Very small rolling file logger. Keeps the last two 4 MB files.</summary>
public static class AppLog
{
    private const long MaxBytes = 4 * 1024 * 1024;
    private static readonly object Gate = new();
    private static string _directory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AriaDownloader", "logs");

    public static string DirectoryPath => _directory;

    public static void Configure(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        lock (Gate)
        {
            _directory = directory;
            try { Directory.CreateDirectory(_directory); } catch { /* logging must never throw */ }
        }
    }

    public static void Info(string message) => Write("INFO", message, null);

    public static void Warn(string message, Exception? ex = null) => Write("WARN", message, ex);

    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private static void Write(string level, string message, Exception? ex)
    {
        var sb = new StringBuilder();
        sb.Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz"))
          .Append(" [").Append(level).Append("] ").Append(message);
        if (ex is not null)
        {
            sb.AppendLine().Append(ex);
        }

        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(_directory);
                var path = Path.Combine(_directory, "app.log");
                var info = new FileInfo(path);
                if (info.Exists && info.Length > MaxBytes)
                {
                    var previous = Path.Combine(_directory, "app.1.log");
                    File.Delete(previous);
                    File.Move(path, previous);
                }

                File.AppendAllText(path, sb.ToString() + Environment.NewLine, Encoding.UTF8);
            }
            catch
            {
                // Never let logging break the application.
            }
        }
    }
}
