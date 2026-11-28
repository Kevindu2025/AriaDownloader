using AriaDownloader.Core.Diagnostics;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace AriaDownloader.App.Helpers;

/// <summary>
/// Thin wrapper over the Windows App SDK app notifications so that a failed
/// registration (for instance when notifications are disabled by policy) can
/// never take the download loop down with it.
/// </summary>
public static class NotificationService
{
    private static bool _registered;
    private static bool _registrationFailed;

    public static void TryRegister()
    {
        if (_registered || _registrationFailed)
        {
            return;
        }

        try
        {
            AppNotificationManager.Default.Register();
            _registered = true;
            AppLog.Info("系统通知已注册");
        }
        catch (Exception ex)
        {
            _registrationFailed = true;
            AppLog.Warn("无法注册系统通知，仅使用应用内提示", ex);
        }
    }

    public static void Show(string title, string body)
    {
        if (!_registered)
        {
            return;
        }

        try
        {
            var notification = new AppNotificationBuilder()
                .AddText(title)
                .AddText(body)
                .BuildNotification();

            AppNotificationManager.Default.Show(notification);
        }
        catch (Exception ex)
        {
            AppLog.Warn("显示系统通知失败", ex);
        }
    }
}
