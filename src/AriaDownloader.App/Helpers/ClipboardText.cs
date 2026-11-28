using System.Runtime.InteropServices;

namespace AriaDownloader.App.Helpers;

/// <summary>
/// Reads the Unicode text currently on the clipboard. WinUI's
/// <c>Windows.ApplicationModel.DataTransfer.Clipboard</c> needs package
/// identity in some Windows builds, so this goes straight to the Win32
/// clipboard, retrying briefly while another process holds the lock.
/// </summary>
public static class ClipboardText
{
    private const uint CF_UNICODETEXT = 13;
    private const int MaxAttempts = 5;
    private const int RetryDelayMilliseconds = 20;

    public static string? TryRead()
    {
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            if (!OpenClipboard(IntPtr.Zero))
            {
                Thread.Sleep(RetryDelayMilliseconds);
                continue;
            }

            try
            {
                var handle = GetClipboardData(CF_UNICODETEXT);
                if (handle == IntPtr.Zero)
                {
                    return null;
                }

                var pointer = GlobalLock(handle);
                if (pointer == IntPtr.Zero)
                {
                    return null;
                }

                try
                {
                    return Marshal.PtrToStringUni(pointer);
                }
                finally
                {
                    GlobalUnlock(handle);
                }
            }
            finally
            {
                CloseClipboard();
            }
        }

        return null;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetClipboardData(uint uFormat);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalUnlock(IntPtr hMem);
}
