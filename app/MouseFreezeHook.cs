using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TouchpadEdgeControl;

/// <summary>
/// Attaches a WH_MOUSE_LL hook ONLY while an edge slider drag is actively locked,
/// ensuring zero system-wide mouse hook overhead during normal pointing or idle time.
/// </summary>
public sealed class MouseFreezeHook : IDisposable
{
    private const int WH_MOUSE_LL = 14;
    private const int WM_MOUSEMOVE = 0x0200;

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    private readonly LowLevelMouseProc _proc;
    private readonly IntPtr _moduleHandle;
    private IntPtr _hookId = IntPtr.Zero;
    private long _lastTouchTickMs;
    private bool _disposed;

    public MouseFreezeHook()
    {
        _proc = HookCallback;
        using var curProcess = Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule;
        _moduleHandle = GetModuleHandle(curModule?.ModuleName);
    }

    public void SetFrozen(bool frozen)
    {
        if (_disposed) return;

        if (frozen)
        {
            Volatile.Write(ref _lastTouchTickMs, Environment.TickCount64);
            if (_hookId == IntPtr.Zero)
            {
                _hookId = SetWindowsHookEx(WH_MOUSE_LL, _proc, _moduleHandle, 0);
            }
        }
        else if (_hookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
    }

    public void RefreshTouchHeartbeat()
    {
        Volatile.Write(ref _lastTouchTickMs, Environment.TickCount64);
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && wParam == (IntPtr)WM_MOUSEMOVE && _hookId != IntPtr.Zero)
        {
            if (Environment.TickCount64 - Volatile.Read(ref _lastTouchTickMs) < 400)
            {
                return (IntPtr)1;
            }
            // Failsafe auto-release if touch packets stopped arriving
            UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_hookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
}
