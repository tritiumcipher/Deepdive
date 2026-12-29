using System.Diagnostics;
using System.Text;
using DesktopAgent.Automation.Win32;
using DesktopAgent.Core.Models;

namespace DesktopAgent.Automation.Windows;

public sealed class WindowEnumerator
{
    public WindowInfo? GetActiveWindow()
    {
        var handle = NativeMethods.GetForegroundWindow();
        return handle == IntPtr.Zero ? null : FromHandle(handle);
    }

    public IReadOnlyList<WindowInfo> ListOpenWindows()
    {
        var windows = new List<WindowInfo>();
        NativeMethods.EnumWindows((hWnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hWnd))
            {
                return true;
            }

            var info = FromHandle(hWnd);
            if (info is not null && !string.IsNullOrWhiteSpace(info.Title))
            {
                windows.Add(info);
            }

            return true;
        }, IntPtr.Zero);
        return windows;
    }

    public WindowInfo? FindByTitle(string titleContains)
    {
        return ListOpenWindows().FirstOrDefault(w =>
            w.Title.Contains(titleContains, StringComparison.OrdinalIgnoreCase));
    }

    public WindowInfo? FromHandle(IntPtr handle)
    {
        var length = NativeMethods.GetWindowTextLength(handle);
        var builder = new StringBuilder(Math.Max(length + 1, 2));
        NativeMethods.GetWindowText(handle, builder, builder.Capacity);
        NativeMethods.GetWindowThreadProcessId(handle, out var pid);
        NativeMethods.GetWindowRect(handle, out var rect);

        var processName = string.Empty;
        try
        {
            processName = Process.GetProcessById((int)pid).ProcessName;
        }
        catch (Exception)
        {
            processName = "unknown";
        }

        return new WindowInfo
        {
            Handle = handle.ToInt64(),
            Title = builder.ToString(),
            ProcessId = (int)pid,
            ProcessName = processName,
            IsVisible = NativeMethods.IsWindowVisible(handle),
            X = rect.Left,
            Y = rect.Top,
            Width = Math.Max(0, rect.Right - rect.Left),
            Height = Math.Max(0, rect.Bottom - rect.Top)
        };
    }

    public bool Activate(IntPtr handle)
    {
        NativeMethods.ShowWindow(handle, NativeMethods.SW_RESTORE);
        var foreground = NativeMethods.GetForegroundWindow();
        NativeMethods.GetWindowThreadProcessId(foreground, out _);
        var currentThread = NativeMethods.GetCurrentThreadId();
        var targetThread = NativeMethods.GetWindowThreadProcessId(handle, out _);
        var foregroundThread = NativeMethods.GetWindowThreadProcessId(foreground, out _);

        if (foregroundThread != 0 && foregroundThread != currentThread)
        {
            NativeMethods.AttachThreadInput(currentThread, foregroundThread, true);
        }

        if (targetThread != 0 && targetThread != currentThread)
        {
            NativeMethods.AttachThreadInput(currentThread, targetThread, true);
        }

        NativeMethods.keybd_event(0x12, 0, 0, UIntPtr.Zero);
        NativeMethods.BringWindowToTop(handle);
        var activated = NativeMethods.SetForegroundWindow(handle);
        NativeMethods.keybd_event(0x12, 0, NativeMethods.KEYEVENTF_KEYUP, UIntPtr.Zero);

        if (targetThread != 0 && targetThread != currentThread)
        {
            NativeMethods.AttachThreadInput(currentThread, targetThread, false);
        }

        if (foregroundThread != 0 && foregroundThread != currentThread)
        {
            NativeMethods.AttachThreadInput(currentThread, foregroundThread, false);
        }

        return activated || NativeMethods.GetForegroundWindow() == handle;
    }
}
