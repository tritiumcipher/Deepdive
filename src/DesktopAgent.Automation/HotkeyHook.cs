using System.Windows.Interop;
using DesktopAgent.Automation.Win32;

namespace DesktopAgent.Automation;

public sealed class HotkeyHook : IDisposable
{
    public const int HotkeyId = 0x4F44;
    private HwndSource? _source;
    private IntPtr _handle;
    private int _id = HotkeyId;
    private bool _registered;

    public event EventHandler? Pressed;

    public void Attach(IntPtr windowHandle, string hotkey, int id = HotkeyId)
    {
        Detach();
        _id = id;
        _handle = windowHandle;
        _source = HwndSource.FromHwnd(windowHandle);
        _source?.AddHook(WndProc);
        Parse(hotkey, out var modifiers, out var vk);
        _registered = NativeMethods.RegisterHotKey(windowHandle, _id, modifiers, vk);
        if (!_registered)
        {
            throw new InvalidOperationException($"The hotkey '{hotkey}' could not be registered.");
        }
    }

    public void Dispose() => Detach();

    private void Detach()
    {
        if (_registered && _handle != IntPtr.Zero)
        {
            NativeMethods.UnregisterHotKey(_handle, _id);
        }

        _source?.RemoveHook(WndProc);
        _registered = false;
        _source = null;
        _handle = IntPtr.Zero;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == _id)
        {
            handled = true;
            Pressed?.Invoke(this, EventArgs.Empty);
        }

        return IntPtr.Zero;
    }

    public static void Parse(string hotkey, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0x7B;
        foreach (var part in hotkey.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (part.ToUpperInvariant())
            {
                case "CTRL":
                case "CONTROL":
                    modifiers |= NativeMethods.MOD_CONTROL;
                    break;
                case "ALT":
                    modifiers |= NativeMethods.MOD_ALT;
                    break;
                case "SHIFT":
                    modifiers |= NativeMethods.MOD_SHIFT;
                    break;
                case "WIN":
                    modifiers |= NativeMethods.MOD_WIN;
                    break;
                case "F12":
                    vk = 0x7B;
                    break;
                case "PAUSE":
                    vk = 0x13;
                    break;
                case "SPACE":
                    vk = 0x20;
                    break;
                case "ESC":
                case "ESCAPE":
                    vk = 0x1B;
                    break;
                default:
                    if (part.Length == 1)
                    {
                        vk = char.ToUpperInvariant(part[0]);
                    }
                    break;
            }
        }
    }
}
