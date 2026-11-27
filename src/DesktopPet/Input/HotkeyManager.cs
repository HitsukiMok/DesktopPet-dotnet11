using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DesktopPet.Input;

/// <summary>A single global hotkey (default Ctrl+Alt+Space) via RegisterHotKey.</summary>
public sealed class HotkeyManager : IDisposable
{
    const int WM_HOTKEY = 0x0312;
    const int HotkeyId = 0x7E10;
    public const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_NOREPEAT = 0x4000;
    public const uint VK_SPACE = 0x20;

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    HwndSource? _source;
    IntPtr _hwnd;

    public event Action? Pressed;

    /// <summary>Returns false if another app already owns the hotkey.</summary>
    public bool Register(Window window, uint modifiers = MOD_CONTROL | MOD_ALT, uint key = VK_SPACE)
    {
        if (_source == null)
        {
            _hwnd = new WindowInteropHelper(window).Handle;
            _source = HwndSource.FromHwnd(_hwnd);
            _source?.AddHook(WndProc);
        }
        return RegisterHotKey(_hwnd, HotkeyId, modifiers | MOD_NOREPEAT, key);
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            Pressed?.Invoke();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_hwnd != IntPtr.Zero) UnregisterHotKey(_hwnd, HotkeyId);
        _source?.RemoveHook(WndProc);
        _hwnd = IntPtr.Zero;
    }
}
