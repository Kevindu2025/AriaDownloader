using System.Globalization;

namespace AriaDownloader.App.Helpers;

public static class Humanize
{
    private static readonly string[] Units = { "B", "KB", "MB", "GB", "TB", "PB" };

    public static string Size(long bytes)
    {
        if (bytes <= 0)
        {
            return "0 B";
        }

        var value = (double)bytes;
        var unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        var format = value >= 100 || unit == 0 ? "0" : value >= 10 ? "0.0" : "0.00";
        return value.ToString(format, CultureInfo.CurrentCulture) + " " + Units[unit];
    }

    public static string Speed(long bytesPerSecond)
        => bytesPerSecond <= 0 ? "—" : Size(bytesPerSecond) + "/s";

    public static string Eta(TimeSpan? eta)
    {
        if (eta is null)
        {
            return string.Empty;
        }

        if (eta.Value <= TimeSpan.Zero)
        {
            return "已完成";
        }

        if (eta.Value.TotalDays >= 2)
        {
            return $"剩余 {eta.Value.TotalDays:0} 天";
        }

        if (eta.Value.TotalHours >= 1)
        {
            return $"剩余 {(int)eta.Value.TotalHours} 小时 {eta.Value.Minutes} 分";
        }

        return $"剩余 {eta.Value.Minutes} 分 {eta.Value.Seconds:00} 秒";
    }

    public static string Percent(double value)
    {
        if (value <= 0)
        {
            return "0%";
        }

        return value >= 100 ? "100%" : value.ToString("0.0", CultureInfo.CurrentCulture) + "%";
    }
}
