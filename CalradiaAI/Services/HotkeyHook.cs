using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CalradiaAI.Services;

// Windows low-level hook: doesn't require Bannerlord to be focused in our app.
// It never consumes input: F8 still reaches the game.
internal sealed class HotkeyHook : IDisposable
{
    private const int WhKeyboardLl = 13, WmKeyDown = 0x100, WmKeyUp = 0x101;
    private const int WmSysKeyDown = 0x104, WmSysKeyUp = 0x105, VkF8 = 0x77;
    private readonly HookProc _proc;
    private IntPtr _hook;
    private bool _pressed;
    public event Action<WindowSnapshot, long>? KeyDown;
    public event Action<WindowSnapshot, long>? KeyUp;

    public bool IsHeld => _pressed && GetAsyncKeyState(VkF8) < 0;

    // Recover after a desktop switch or a key-up that the hook did not receive.
    public void ResetIfReleased()
    {
        if (!IsHeld) _pressed = false;
    }

    public HotkeyHook()
    {
        _proc = HookCallback;
        _hook = SetWindowsHookEx(WhKeyboardLl, _proc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(),
                "F8 klavye kancası yüklenemedi");
    }

    private IntPtr HookCallback(int code, IntPtr msg, IntPtr data)
    {
        if (code >= 0 && Marshal.ReadInt32(data) == VkF8)
        {
            var type = msg.ToInt32();
            if (type is WmKeyDown or WmSysKeyDown)
            {
                if (!_pressed)
                {
                    _pressed = true;
                    var time = Stopwatch.GetTimestamp();
                    KeyDown?.Invoke(ScreenReader.ReadForeground(), time);
                }
            }
            else if (type is WmKeyUp or WmSysKeyUp)
            {
                _pressed = false;
                var time = Stopwatch.GetTimestamp();
                KeyUp?.Invoke(ScreenReader.ReadForeground(), time);
            }
        }
        return CallNextHookEx(_hook, code, msg, data);
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    private delegate IntPtr HookProc(int code, IntPtr msg, IntPtr data);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc proc, IntPtr mod, uint threadId);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr msg, IntPtr data);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);
}
