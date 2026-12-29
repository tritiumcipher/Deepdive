using System.Runtime.InteropServices;
using DesktopAgent.Core.Interfaces;

namespace DesktopAgent.Automation;

public sealed class TakeoverMonitor : ITakeoverMonitor, IDisposable
{
    private const int WhMouseLl = 14;
    private const int WhKeyboardLl = 13;
    private const int WmMouseMove = 0x0200;
    private const int WmKeyDown = 0x0100;
    private const int VkEscape = 0x1B;

    private readonly LowLevelProc _mouseProc;
    private readonly LowLevelProc _keyboardProc;
    private IntPtr _mouseHook;
    private IntPtr _keyboardHook;
    private POINT _lastPoint;
    private DateTime _lastAutomatedUtc = DateTime.MinValue;
    private DateTime _lastEscapeUtc = DateTime.MinValue;
    private bool _running;

    public TakeoverMonitor()
    {
        _mouseProc = MouseHook;
        _keyboardProc = KeyboardHook;
    }

    public event EventHandler? UserTookOver;
    public event EventHandler? EscapeTwice;

    public void NotifyAutomatedInput() => _lastAutomatedUtc = DateTime.UtcNow;

    public void Start()
    {
        if (_running)
        {
            return;
        }

        GetCursorPos(out _lastPoint);
        _mouseHook = SetWindowsHookEx(WhMouseLl, _mouseProc, GetModuleHandle(null), 0);
        _keyboardHook = SetWindowsHookEx(WhKeyboardLl, _keyboardProc, GetModuleHandle(null), 0);
        _running = true;
    }

    public void Stop()
    {
        if (_mouseHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }

        if (_keyboardHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = IntPtr.Zero;
        }

        _running = false;
    }

    public void Dispose() => Stop();

    private IntPtr MouseHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && wParam == (IntPtr)WmMouseMove && GetCursorPos(out var point))
        {
            var dx = Math.Abs(point.X - _lastPoint.X);
            var dy = Math.Abs(point.Y - _lastPoint.Y);
            _lastPoint = point;
            if ((dx > 10 || dy > 10) && DateTime.UtcNow - _lastAutomatedUtc > TimeSpan.FromMilliseconds(400))
            {
                UserTookOver?.Invoke(this, EventArgs.Empty);
            }
        }

        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private IntPtr KeyboardHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && wParam == (IntPtr)WmKeyDown)
        {
            var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            if (info.vkCode == VkEscape)
            {
                var now = DateTime.UtcNow;
                if (now - _lastEscapeUtc <= TimeSpan.FromSeconds(1))
                {
                    EscapeTwice?.Invoke(this, EventArgs.Empty);
                    _lastEscapeUtc = DateTime.MinValue;
                }
                else
                {
                    _lastEscapeUtc = now;
                }
            }
        }

        return CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }

    private delegate IntPtr LowLevelProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public int vkCode;
        public int scanCode;
        public int flags;
        public int time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
}
