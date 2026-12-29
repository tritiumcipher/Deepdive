using DesktopAgent.Automation.Win32;

namespace DesktopAgent.Automation.Keyboard;

public sealed class KeyboardController
{
    private readonly HashSet<ushort> _heldKeys = [];
    private readonly object _gate = new();

    public void EnterText(string text)
    {
        foreach (var ch in text)
        {
            SendUnicode(ch, keyUp: false);
            SendUnicode(ch, keyUp: true);
        }
    }

    public void PressShortcut(string shortcut)
    {
        var parts = shortcut.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            throw new ArgumentException("Key is required.");
        }

        var keys = parts.Select(ParseKey).ToList();
        foreach (var key in keys)
        {
            KeyDown(key);
        }

        for (var i = keys.Count - 1; i >= 0; i--)
        {
            KeyUp(keys[i]);
        }
    }

    public void ReleaseAll()
    {
        ushort[] snapshot;
        lock (_gate)
        {
            snapshot = [.. _heldKeys];
        }

        foreach (var key in snapshot)
        {
            KeyUp(key);
        }
    }

    private void KeyDown(ushort vk)
    {
        SendVirtual(vk, keyUp: false);
        lock (_gate)
        {
            _heldKeys.Add(vk);
        }
    }

    private void KeyUp(ushort vk)
    {
        SendVirtual(vk, keyUp: true);
        lock (_gate)
        {
            _heldKeys.Remove(vk);
        }
    }

    private static void SendVirtual(ushort vk, bool keyUp)
    {
        var input = new NativeMethods.INPUT
        {
            type = NativeMethods.INPUT_KEYBOARD,
            U = new NativeMethods.InputUnion
            {
                ki = new NativeMethods.KEYBDINPUT
                {
                    wVk = vk,
                    dwFlags = keyUp ? NativeMethods.KEYEVENTF_KEYUP : 0
                }
            }
        };
        NativeMethods.SendInput(1, [input], MarshalSize());
    }

    private static void SendUnicode(char ch, bool keyUp)
    {
        var input = new NativeMethods.INPUT
        {
            type = NativeMethods.INPUT_KEYBOARD,
            U = new NativeMethods.InputUnion
            {
                ki = new NativeMethods.KEYBDINPUT
                {
                    wScan = ch,
                    dwFlags = NativeMethods.KEYEVENTF_UNICODE | (keyUp ? NativeMethods.KEYEVENTF_KEYUP : 0)
                }
            }
        };
        NativeMethods.SendInput(1, [input], MarshalSize());
    }

    private static int MarshalSize() => System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.INPUT>();

    private static ushort ParseKey(string token)
    {
        var key = token.Trim().ToUpperInvariant();
        return key switch
        {
            "CTRL" or "CONTROL" => 0x11,
            "ALT" => 0x12,
            "SHIFT" => 0x10,
            "WIN" or "WINDOWS" => 0x5B,
            "ENTER" or "RETURN" => 0x0D,
            "TAB" => 0x09,
            "ESC" or "ESCAPE" => 0x1B,
            "SPACE" => 0x20,
            "BACKSPACE" or "BACK" => 0x08,
            "DELETE" or "DEL" => 0x2E,
            "HOME" => 0x24,
            "END" => 0x23,
            "LEFT" => 0x25,
            "UP" => 0x26,
            "RIGHT" => 0x27,
            "DOWN" => 0x28,
            "F1" => 0x70,
            "F2" => 0x71,
            "F3" => 0x72,
            "F4" => 0x73,
            "F5" => 0x74,
            "F6" => 0x75,
            "F7" => 0x76,
            "F8" => 0x77,
            "F9" => 0x78,
            "F10" => 0x79,
            "F11" => 0x7A,
            "F12" => 0x7B,
            _ when key.Length == 1 => (ushort)char.ToUpperInvariant(key[0]),
            _ => throw new ArgumentException($"Unsupported key '{token}'.")
        };
    }
}
