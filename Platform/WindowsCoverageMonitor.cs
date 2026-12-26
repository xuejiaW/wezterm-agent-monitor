using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace WezTermAgentMonitor;

internal static class WindowsCoverageMonitor
{
    private const uint GwHwndNext = 2;
    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x80;
    private const int DwmwaExtendedFrameBounds = 9;
    private const int DwmwaCloaked = 14;
    private static readonly HashSet<string> ShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "DV2ControlHost"
    };

    // WezTerm can report focus on a still-iconic window. Only restore the HWND
    // brought to the foreground by the bridge, never another window of the process.
    public static async Task<bool> VerifyFocusAsync(int pid, CancellationToken cancellation)
    {
        var handle = GetForegroundWindow();
        GetWindowThreadProcessId(handle, out var owner);
        if (owner != pid) return false;
        if (IsIconic(handle))
        {
            const int swRestore = 9;
            ShowWindowAsync(handle, swRestore);
            for (var i = 0; i < 10 && IsIconic(handle); i++)
                await Task.Delay(40, cancellation);
        }
        return GetForegroundWindow() == handle && IsWindowVisible(handle) && !IsIconic(handle) && !IsCloaked(handle);
    }

    public static bool ShouldShow()
    {
        var targetPids = new HashSet<uint>();
        foreach (var process in Process.GetProcessesByName("wezterm-gui"))
        {
            using (process) targetPids.Add((uint)process.Id);
        }
        if (targetPids.Count == 0) return false;

        GetWindowThreadProcessId(GetForegroundWindow(), out var foregroundPid);

        var windows = new List<DesktopWindow>();
        var visited = new HashSet<IntPtr>();
        for (var handle = GetTopWindow(IntPtr.Zero);
             handle != IntPtr.Zero && visited.Add(handle) && visited.Count < 4096;
             handle = GetWindow(handle, GwHwndNext))
        {
            GetWindowThreadProcessId(handle, out var pid);
            if (pid == (uint)Environment.ProcessId) continue;
            var isTarget = targetPids.Contains(pid);
            var visible = IsWindowVisible(handle);
            var minimized = IsIconic(handle);
            if (!visible && !minimized) continue;

            var cloaked = IsCloaked(handle);
            var className = new StringBuilder(256);
            GetClassName(handle, className, className.Capacity);
            var isTool = (GetWindowLong(handle, GwlExStyle) & WsExToolWindow) != 0;
            var ignored = isTool || ShellClasses.Contains(className.ToString());
            var rect = ReadBounds(handle);
            windows.Add(new DesktopWindow(isTarget, visible, minimized, cloaked, ignored, rect));
        }
        return CoverageEvaluator.ShouldShow(windows, targetPids.Contains(foregroundPid));
    }

    private static bool IsCloaked(IntPtr window)
    {
        return DwmGetWindowAttribute(window, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0;
    }

    private static PixelRect ReadBounds(IntPtr window)
    {
        if (DwmGetWindowAttribute(window, DwmwaExtendedFrameBounds, out NativeRect rect,
                Marshal.SizeOf<NativeRect>()) != 0 && !GetWindowRect(window, out rect))
            return default;
        return new PixelRect(rect.Left, rect.Top, rect.Right, rect.Bottom);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern IntPtr GetTopWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder className, int maxCount);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    internal static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out NativeRect value, int size);
}
