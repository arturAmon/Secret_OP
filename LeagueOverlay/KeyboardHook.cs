using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Threading;

namespace LeagueOverlay;

/// <summary>
/// Global hotkeys through a low-level keyboard hook (WH_KEYBOARD_LL).
/// RegisterHotKey doesn't fire while League has focus: games that read the keyboard as raw input with
/// RIDEV_NOHOTKEYS switch off registered hotkeys. A low-level hook sees each key before the game does.
/// Keys are only observed, never swallowed, so the game still gets them.
/// <para>
/// Windows holds every key press (in every program, the game included) until the hook's thread has looked at it, and
/// that thread looks only when it pumps messages. So the hook lives on its own thread, which does nothing else and
/// runs at top priority: key presses never wait for the window being redrawn or anything else the app is busy with.
/// Hotkey actions are handed to the UI thread.
/// </para>
/// </summary>
internal sealed unsafe class KeyboardHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;
    private const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C;

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public nuint dwExtraInfo; }

    private static KeyboardHook? _instance; // the hook callback is static (UnmanagedCallersOnly)

    private readonly Dispatcher _dispatcher;
    private readonly Thread _thread;
    private uint _threadId;
    // Replaced whole (never changed in place) from the UI thread, read on the hook thread.
    private volatile (Hotkey Key, Action Action)[] _bindings = [];
    private volatile bool _enabled = true;
    private uint _heldVk; // hook thread only: the key that last fired, until released, so auto-repeat doesn't fire it again

    /// <summary>Off while the Settings window is capturing new keys.</summary>
    public bool Enabled { get => _enabled; set => _enabled = value; }

    public KeyboardHook()
    {
        _dispatcher = Dispatcher.CurrentDispatcher; // actions run on the UI thread
        _instance = this;
        using var ready = new ManualResetEventSlim();
        Exception? failure = null;
        _thread = new Thread(() =>
        {
            Native.SetThreadPriority(Native.GetCurrentThread(), Native.THREAD_PRIORITY_TIME_CRITICAL);
            _threadId = Native.GetCurrentThreadId();
            nint hook = Native.SetWindowsHookEx(WH_KEYBOARD_LL, &HookProc, Native.GetModuleHandle(null), 0);
            if (hook == 0) failure = new Win32Exception(Marshal.GetLastPInvokeError(), "Could not install the keyboard hook");
            ready.Set();
            if (hook == 0) return;
            // Hook calls are delivered while this waits for messages; WM_QUIT (from Dispose) ends it.
            while (Native.GetMessage(out _, 0, 0, 0) > 0) { }
            Native.UnhookWindowsHookEx(hook);
        })
        { IsBackground = true, Name = "Keyboard hook" };
        _thread.Start();
        ready.Wait();
        if (failure is not null) throw failure;
    }

    public void SetBindings(IEnumerable<(Hotkey Key, Action Action)> bindings) => _bindings = bindings.ToArray();

    public void Dispose()
    {
        if (_threadId != 0 && Native.PostThreadMessage(_threadId, Native.WM_QUIT, 0, 0)) _thread.Join(TimeSpan.FromSeconds(1));
        _threadId = 0;
        if (_instance == this) _instance = null;
    }

    [UnmanagedCallersOnly]
    private static nint HookProc(int code, nint wParam, nint lParam)
    {
        if (code >= 0 && _instance is { } hook)
        {
            try { hook.OnKey((int)wParam, ((KBDLLHOOKSTRUCT*)lParam)->vkCode); }
            catch { /* never let an exception cross into Windows */ }
        }
        return Native.CallNextHookEx(0, code, wParam, lParam);
    }

    // Runs on the hook thread for every key press anywhere: must stay tiny. Actions run later on the UI thread.
    private void OnKey(int message, uint vk)
    {
        if (message is WM_KEYUP or WM_SYSKEYUP)
        {
            if (vk == _heldVk) _heldVk = 0;
            return;
        }
        if (message is not (WM_KEYDOWN or WM_SYSKEYDOWN) || !_enabled || vk == _heldVk) return;

        var bindings = _bindings;
        if (!bindings.Any(b => b.Key.VirtualKey == vk)) return; // most keys: done without reading the modifiers

        var mods = ModifierKeys.None;
        if (Down(VK_CONTROL)) mods |= ModifierKeys.Control;
        if (Down(VK_MENU)) mods |= ModifierKeys.Alt;
        if (Down(VK_SHIFT)) mods |= ModifierKeys.Shift;
        if (Down(VK_LWIN) || Down(VK_RWIN)) mods |= ModifierKeys.Windows;

        foreach (var (key, action) in bindings)
        {
            if (key.VirtualKey != vk || key.Modifiers != mods) continue;
            _heldVk = vk;
            _dispatcher.BeginInvoke(action);
            return;
        }
    }

    private static bool Down(int vk) => (Native.GetAsyncKeyState(vk) & 0x8000) != 0;
}
