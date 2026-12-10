using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PdfShow.Services;

/// <summary>
/// Optional low-level keyboard hook so a presentation clicker (which sends PageDown/PageUp)
/// keeps working when another app has focus. Only PageUp/PageDown are captured, and only when
/// PDFSHOW is NOT the foreground app (otherwise the windows handle keys themselves).
/// The key is swallowed so it doesn't scroll whatever else is focused.
/// </summary>
public sealed class GlobalClickerHook : IDisposable
{
    private IntPtr _hook;
    private HookProc? _proc;
    private readonly Action<RemoteCommand> _onCommand;

    public GlobalClickerHook(Action<RemoteCommand> onCommand) => _onCommand = onCommand;

    public bool Enabled => _hook != IntPtr.Zero;

    public void Enable()
    {
        if (_hook != IntPtr.Zero) return;
        _proc = Callback;
        using var mod = Process.GetCurrentProcess().MainModule;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(mod?.ModuleName), 0);
        if (_hook == IntPtr.Zero) Log.Warn("Global clicker hook failed");
    }

    public void Disable()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    private IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0 && (wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN) && !OurAppIsForeground())
            {
                int vk = Marshal.ReadInt32(lParam);
                if (vk == VK_NEXT) { _onCommand(RemoteCommand.Next); return (IntPtr)1; }
                if (vk == VK_PRIOR) { _onCommand(RemoteCommand.Prev); return (IntPtr)1; }
            }
        }
        catch (Exception ex) { Log.Error("Keyboard hook", ex); }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private static bool OurAppIsForeground()
    {
        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        GetWindowThreadProcessId(fg, out uint pid);
        return pid == (uint)Environment.ProcessId;
    }

    public void Dispose() => Disable();

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);
    private const int WH_KEYBOARD_LL = 13, VK_NEXT = 0x22, VK_PRIOR = 0x21;
    private static readonly IntPtr WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104;

    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int id, HookProc fn, IntPtr mod, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
}
