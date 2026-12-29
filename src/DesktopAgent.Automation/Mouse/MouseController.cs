using DesktopAgent.Automation.Win32;

namespace DesktopAgent.Automation.Mouse;

public sealed class MouseController
{
    private bool _leftDown;

    public void ClickAt(int x, int y)
    {
        MoveAbsolute(x, y);
        LeftDown();
        LeftUp();
    }

    public void ClickAtPreservingUserCursor(int x, int y)
    {
        GetCursorPos(out var user);
        try
        {
            if (!ClickThroughWindowMessage(x, y))
            {
                ClickAt(x, y);
            }
        }
        finally
        {
            SetCursorPos(user.X, user.Y);
        }
    }

    private static bool ClickThroughWindowMessage(int x, int y)
    {
        var point = new POINT { X = x, Y = y };
        var hwnd = WindowFromPoint(point);
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        ScreenToClient(hwnd, ref point);
        var lParam = (IntPtr)((point.Y << 16) | (point.X & 0xFFFF));
        PostMessage(hwnd, 0x0200, IntPtr.Zero, lParam); // WM_MOUSEMOVE
        PostMessage(hwnd, 0x0201, (IntPtr)1, lParam); // WM_LBUTTONDOWN
        PostMessage(hwnd, 0x0202, IntPtr.Zero, lParam); // WM_LBUTTONUP
        return true;
    }

    public void Scroll(int delta)
    {
        var input = new NativeMethods.INPUT
        {
            type = NativeMethods.INPUT_MOUSE,
            U = new NativeMethods.InputUnion
            {
                mi = new NativeMethods.MOUSEINPUT
                {
                    mouseData = unchecked((uint)(delta * 120)),
                    dwFlags = NativeMethods.MOUSEEVENTF_WHEEL
                }
            }
        };
        NativeMethods.SendInput(1, [input], System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.INPUT>());
    }

    public void ReleaseAll()
    {
        if (_leftDown)
        {
            LeftUp();
        }
    }

    private void MoveAbsolute(int x, int y)
    {
        var screenWidth = Math.Max(1, GetSystemMetrics(0));
        var screenHeight = Math.Max(1, GetSystemMetrics(1));
        var absX = (int)Math.Round(x * 65535.0 / (screenWidth - 1));
        var absY = (int)Math.Round(y * 65535.0 / (screenHeight - 1));
        var input = new NativeMethods.INPUT
        {
            type = NativeMethods.INPUT_MOUSE,
            U = new NativeMethods.InputUnion
            {
                mi = new NativeMethods.MOUSEINPUT
                {
                    dx = absX,
                    dy = absY,
                    dwFlags = NativeMethods.MOUSEEVENTF_MOVE | NativeMethods.MOUSEEVENTF_ABSOLUTE
                }
            }
        };
        NativeMethods.SendInput(1, [input], System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.INPUT>());
    }

    private void LeftDown()
    {
        SendMouse(NativeMethods.MOUSEEVENTF_LEFTDOWN);
        _leftDown = true;
    }

    private void LeftUp()
    {
        SendMouse(NativeMethods.MOUSEEVENTF_LEFTUP);
        _leftDown = false;
    }

    private static void SendMouse(uint flags)
    {
        var input = new NativeMethods.INPUT
        {
            type = NativeMethods.INPUT_MOUSE,
            U = new NativeMethods.InputUnion
            {
                mi = new NativeMethods.MOUSEINPUT { dwFlags = flags }
            }
        };
        NativeMethods.SendInput(1, [input], System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.INPUT>());
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT point);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }
}
