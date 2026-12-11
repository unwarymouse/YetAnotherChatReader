using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace Yacr.App;

/// <summary>Text form of a key combination, e.g. "Ctrl+Shift+F8".</summary>
internal static class HotkeyText
{
    public static bool IsModifierKey(Key key) => key is
        Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
        Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System;

    /// <summary>Keys other programs rarely need, so they are safe as a
    /// global hotkey on their own (or with just Shift). Not Home/End/
    /// PageUp/PageDown/Insert: taking those breaks text editing everywhere.</summary>
    public static bool IsStandaloneKey(Key key) =>
        key is >= Key.F1 and <= Key.F24
            or Key.Pause or Key.Scroll
            or Key.MediaNextTrack or Key.MediaPreviousTrack or Key.MediaPlayPause or Key.MediaStop;

    /// <summary>The rule the capture box applies: a key that types
    /// something needs Ctrl, Alt or Win, or it could no longer be typed
    /// anywhere. Only standalone keys may go without (or with just Shift).</summary>
    public static bool IsAllowedCombination(ModifierKeys modifiers, Key key) =>
        (modifiers & ~ModifierKeys.Shift) != ModifierKeys.None || IsStandaloneKey(key);

    public static string Format(ModifierKeys modifiers, Key key)
    {
        var parts = new List<string>();
        if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(key.ToString());
        return string.Join("+", parts);
    }

    public static bool TryParse(string text, out ModifierKeys modifiers, out Key key)
    {
        modifiers = ModifierKeys.None;
        key = Key.None;
        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return false;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "ctrl": modifiers |= ModifierKeys.Control; break;
                case "alt": modifiers |= ModifierKeys.Alt; break;
                case "shift": modifiers |= ModifierKeys.Shift; break;
                case "win": case "meta": modifiers |= ModifierKeys.Windows; break;
                default: return false;
            }
        }
        // Only a key name: Enum.TryParse also takes numbers ("Ctrl+1" would
        // be Key value 1, i.e. Cancel / Ctrl+Break) and "A,B" flag lists.
        string name = parts[^1];
        if (!char.IsAsciiLetter(name[0]) || !name.All(char.IsAsciiLetterOrDigit)) return false;
        // Imported or hand-edited settings get the capture box's rule too:
        // a bare "A" would take that letter from every program.
        return Enum.TryParse(name, ignoreCase: true, out key) && key != Key.None && !IsModifierKey(key)
            && IsAllowedCombination(modifiers, key);
    }
}

/// <summary>One system-wide hotkey via Win32 <c>RegisterHotKey</c>, so
/// the skip key works while a game has focus. (Unlike the Python app's
/// keyboard hook, a registered hotkey is consumed: the key press does
/// not also reach the focused program.)</summary>
internal sealed class HotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const int HotkeyId = 0x5943;
    private const uint ModNoRepeat = 0x4000;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private HwndSource? _source;
    private bool _registered;
    private string _current = "";

    public event Action? Pressed;

    public void Attach(Window window)
    {
        _source = HwndSource.FromHwnd(new WindowInteropHelper(window).EnsureHandle());
        _source?.AddHook(WndProc);
    }

    /// <summary>Register <paramref name="text"/> (replacing any previous
    /// hotkey). Blank text just unregisters and succeeds. On failure the
    /// previous hotkey stays registered.</summary>
    public bool Register(string text, out string error)
    {
        string previous = _current;
        if (TryRegister(text, out error)) return true;
        if (previous.Length > 0) TryRegister(previous, out _);
        return false;
    }

    private bool TryRegister(string text, out string error)
    {
        error = "";
        Unregister();
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (_source is null)
        {
            error = "window not ready";
            return false;
        }
        if (!HotkeyText.TryParse(text, out var modifiers, out var key))
        {
            error = "unrecognized key, or a key that types text without Ctrl, Alt or Win";
            return false;
        }
        uint mods = ModNoRepeat;
        if (modifiers.HasFlag(ModifierKeys.Alt)) mods |= 0x1;
        if (modifiers.HasFlag(ModifierKeys.Control)) mods |= 0x2;
        if (modifiers.HasFlag(ModifierKeys.Shift)) mods |= 0x4;
        if (modifiers.HasFlag(ModifierKeys.Windows)) mods |= 0x8;
        if (!RegisterHotKey(_source.Handle, HotkeyId, mods, (uint)KeyInterop.VirtualKeyFromKey(key)))
        {
            error = $"Win32 error {Marshal.GetLastWin32Error()} (the key may be in use by another program)";
            return false;
        }
        _registered = true;
        _current = text;
        return true;
    }

    public void Unregister()
    {
        if (_registered && _source != null) UnregisterHotKey(_source.Handle, HotkeyId);
        _registered = false;
        _current = "";
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            Pressed?.Invoke();
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        _source?.RemoveHook(WndProc);
        _source = null;
    }
}
