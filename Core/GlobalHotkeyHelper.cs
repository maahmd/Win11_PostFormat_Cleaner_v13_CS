using System.Runtime.InteropServices;
using System.Windows.Input;

namespace Win11Cleaner.Core;

/// <summary>
/// System-wide Win32 RegisterHotKey helper for toggling the FPS &amp; Thermal HUD
/// from anywhere in Windows (including while inside borderless/windowed games).
/// </summary>
public static class GlobalHotkeyHelper
{
    public const int WM_HOTKEY = 0x0312;
    public const int HotkeyIdHudToggle = 0x574D; // "WM" for WinMax

    public const uint MOD_ALT = 0x0001u;
    public const uint MOD_CONTROL = 0x0002u;
    public const uint MOD_SHIFT = 0x0004u;
    public const uint MOD_WIN = 0x0008u;
    public const uint MOD_NOREPEAT = 0x4000u;

    public const uint DefaultModifiers = MOD_CONTROL | MOD_ALT;
    public const int DefaultVirtualKey = 0x46; // 'F' -> Ctrl + Alt + F

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public static bool Register(IntPtr hwnd, uint mods, int vk)
    {
        if (hwnd == IntPtr.Zero || vk <= 0) return false;
        Unregister(hwnd);
        return RegisterHotKey(hwnd, HotkeyIdHudToggle, mods | MOD_NOREPEAT, (uint)vk);
    }

    public static void Unregister(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        try { UnregisterHotKey(hwnd, HotkeyIdHudToggle); } catch { }
    }

    public static uint GetModifiersFromKeyboard(ModifierKeys keys)
    {
        uint mods = 0;
        if (keys.HasFlag(ModifierKeys.Control)) mods |= MOD_CONTROL;
        if (keys.HasFlag(ModifierKeys.Alt)) mods |= MOD_ALT;
        if (keys.HasFlag(ModifierKeys.Shift)) mods |= MOD_SHIFT;
        if (keys.HasFlag(ModifierKeys.Windows)) mods |= MOD_WIN;
        return mods;
    }

    public static bool IsModifierKey(Key key) => key is
        Key.LeftCtrl or Key.RightCtrl or
        Key.LeftAlt or Key.RightAlt or
        Key.LeftShift or Key.RightShift or
        Key.LWin or Key.RWin or
        Key.System;

    public static bool IsValidCombo(uint mods, Key key)
    {
        if (key is Key.None or Key.Escape or Key.Tab or Key.Enter or Key.Return or Key.Space)
            return false;
        if (IsModifierKey(key))
            return false;
        if (mods != 0)
            return KeyInterop.VirtualKeyFromKey(key) > 0;

        // Allow safe standalone navigation/function keys without modifiers
        return (key >= Key.F1 && key <= Key.F24) ||
               key is Key.Pause or Key.Scroll or Key.Insert or Key.Home or Key.End or Key.PageUp or Key.PageDown ||
               (key >= Key.NumPad0 && key <= Key.Divide);
    }

    public static string FormatHotkey(uint mods, int vk)
    {
        if (vk <= 0) return L.T("غير مضبوط", "Unset");
        var parts = new List<string>(5);
        if ((mods & MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((mods & MOD_ALT) != 0) parts.Add("Alt");
        if ((mods & MOD_SHIFT) != 0) parts.Add("Shift");
        if ((mods & MOD_WIN) != 0) parts.Add("Win");
        parts.Add(FormatVirtualKey(vk));
        return string.Join(" + ", parts);
    }

    private static string FormatVirtualKey(int vk)
    {
        try
        {
            var key = KeyInterop.KeyFromVirtualKey(vk);
            return key switch
            {
                Key.OemTilde => "`",
                Key.OemMinus => "-",
                Key.OemPlus => "=",
                Key.OemOpenBrackets => "[",
                Key.OemCloseBrackets => "]",
                Key.OemPipe => "\\",
                Key.OemSemicolon => ";",
                Key.OemQuotes => "'",
                Key.OemComma => ",",
                Key.OemPeriod => ".",
                Key.OemQuestion => "/",
                >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
                Key.None => $"VK 0x{vk:X2}",
                _ => key.ToString()
            };
        }
        catch
        {
            return $"VK 0x{vk:X2}";
        }
    }
}
