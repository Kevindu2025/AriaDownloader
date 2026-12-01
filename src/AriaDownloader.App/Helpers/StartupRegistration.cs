using AriaDownloader.Core.Diagnostics;
using Microsoft.Win32;
using Windows.ApplicationModel;

namespace AriaDownloader.App.Helpers;

/// <summary>
/// Registers AriaDownloader to start at Windows logon. The startup launch adds
/// <c>--minimized</c> (packaged builds get the StartupTask activation kind), so
/// the window stays in the tray while the engine is brought up immediately.
///
/// Packaged builds must declare <c>windows.startupTask</c> in
/// Package.appxmanifest; if it is missing <see cref="EnableAsync"/> reports
/// failure instead of throwing. Unpackaged builds fall back to the per-user Run
/// key, which needs no administrator rights.
/// </summary>
public static class StartupRegistration
{
    public const string TaskId = "AriaDownloaderStartup";

    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "AriaDownloader";

    public static bool IsPackaged { get; } = DetectPackaged();

    private static bool DetectPackaged()
    {
        try
        {
            _ = Package.Current.Id.Name;
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Human readable state for the log; never throws.</summary>
    public static async Task<string> DescribeStateAsync()
    {
        if (!IsPackaged)
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
            return key?.GetValue(RunValueName) is string ? "unpackaged:RunKey" : "unpackaged:none";
        }

        try
        {
            var task = await StartupTask.GetAsync(TaskId);
            return task.State.ToString();
        }
        catch (Exception ex)
        {
            return "error:" + ex.GetType().Name;
        }
    }

    /// <summary>
    /// Turns auto-start on. Returns false when Windows refuses (for example
    /// <c>DisabledByUser</c> after the user turned it off in Task Manager) or
    /// when the manifest task is missing.
    /// </summary>
    public static async Task<bool> EnableAsync()
    {
        if (IsPackaged)
        {
            try
            {
                var task = await StartupTask.GetAsync(TaskId);
                if (task.State is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy)
                {
                    RemoveRunValue();
                    return true;
                }

                if (task.State is StartupTaskState.DisabledByUser or StartupTaskState.DisabledByPolicy)
                {
                    return false;
                }

                var state = await task.RequestEnableAsync();
                if (state is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy)
                {
                    RemoveRunValue();
                    return true;
                }

                return false;
            }
            catch (Exception ex)
            {
                AppLog.Warn("启用开机启动失败", ex);
                return false;
            }
        }

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, true);
            var exe = Environment.ProcessPath ??
                      Path.Combine(AppContext.BaseDirectory, "AriaDownloader.exe");
            key.SetValue(RunValueName, $"\"{exe}\" --minimized");
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("写入开机启动注册表失败", ex);
            return false;
        }
    }

    public static async Task<bool> DisableAsync()
    {
        if (IsPackaged)
        {
            try
            {
                var task = await StartupTask.GetAsync(TaskId);
                if (task.State != StartupTaskState.Disabled)
                {
                    task.Disable();
                }

                RemoveRunValue();
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Warn("关闭开机启动失败", ex);
                return false;
            }
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
            key?.DeleteValue(RunValueName, false);
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("删除开机启动注册表失败", ex);
            return false;
        }
    }

    /// <summary>
    /// Called on every launch when the setting is on: repairs a deleted Run key
    /// and completes the first enable. A user who disabled the task in Task
    /// Manager (<c>DisabledByUser</c>) is left alone.
    /// </summary>
    public static async Task<bool> EnsureEnabledAsync()
    {
        if (!IsPackaged)
        {
            return await EnableAsync();
        }

        try
        {
            var task = await StartupTask.GetAsync(TaskId);
            if (task.State is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy)
            {
                RemoveRunValue();
                return true;
            }

            if (task.State == StartupTaskState.Disabled)
            {
                var state = await task.RequestEnableAsync();
                if (state is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy)
                {
                    RemoveRunValue();
                    return true;
                }
            }

            return false;
        }
        catch (Exception ex)
        {
            AppLog.Warn("检查开机启动失败", ex);
            return false;
        }
    }

    /// <summary>
    /// Deletes a Run entry left behind by an unpackaged build, so an installed
    /// package is not launched twice at logon.
    /// </summary>
    private static void RemoveRunValue()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
            key?.DeleteValue(RunValueName, false);
        }
        catch (Exception ex)
        {
            AppLog.Warn("清理开机启动注册表失败", ex);
        }
    }
}
