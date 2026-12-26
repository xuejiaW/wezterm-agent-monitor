using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using System.Runtime.InteropServices;

namespace WezTermAgentMonitor;

// Keep the original data directories and lock names for existing Lua bridges and installations.
internal interface IDesktopPlatform
{
    string DataDirectory { get; }
    AccessibilitySettings? Accessibility => null;
    IDisposable? TryAcquireInstance();
    bool ShouldShow(bool hasFreshWezTermTabs);
    bool MotionAllowed { get; }
    void SetClickThrough(Window window, bool enabled);
    void ConfigurePanel(Window window) { }
    KeyModifiers HoverModifiers();
    Action<int>? ActivateApplication => null;
    Task<bool> VerifyFocusAsync(int pid, CancellationToken cancellation);
}

internal sealed record AccessibilitySettings(Func<bool> HasAccess, Action Open);

internal sealed class MacDesktopPlatform : IDesktopPlatform
{
    public string DataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Library", "Application Support", "WezTermStatusFloat");

    public AccessibilitySettings Accessibility { get; } = new(
        MacCoverageMonitor.HasAccessibilityAccess,
        () => Process.Start(new ProcessStartInfo(
            "x-apple.systempreferences:com.apple.settings.PrivacySecurity.extension?Privacy_Accessibility")
            { UseShellExecute = true }));

    public IDisposable? TryAcquireInstance()
    {
        Directory.CreateDirectory(DataDirectory);
        var lockFile = Path.Combine(DataDirectory, "app.lock");
        try { return new FileStream(lockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { return null; }
    }

    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static extern ulong CGEventSourceFlagsState(int state);

    public KeyModifiers HoverModifiers()
    {
        var flags = CGEventSourceFlagsState(0); // Combined session flags
        return ((flags & (1UL << 17)) != 0 ? KeyModifiers.Shift : 0)
            | ((flags & (1UL << 18)) != 0 ? KeyModifiers.Control : 0)
            | ((flags & (1UL << 19)) != 0 ? KeyModifiers.Alt : 0)
            | ((flags & (1UL << 20)) != 0 ? KeyModifiers.Meta : 0);
    }

    public bool MotionAllowed => MacCoverageMonitor.MotionAllowed;
    public void SetClickThrough(Window window, bool enabled)
    {
        if (window.TryGetPlatformHandle() is { HandleDescriptor: "NSWindow" } handle)
            MacCoverageMonitor.IgnoreMouse(handle.Handle, enabled);
    }

    public Action<int> ActivateApplication => MacCoverageMonitor.ActivateApplication;
    public Task<bool> VerifyFocusAsync(int pid, CancellationToken cancellation) =>
        Task.FromResult(MacCoverageMonitor.IsForeground(pid));

    public bool ShouldShow(bool hasFreshWezTermTabs) => MacCoverageMonitor.ShouldShow(hasFreshWezTermTabs);

    public void ConfigurePanel(Window window)
    {
        if (window.TryGetPlatformHandle() is { HandleDescriptor: "NSWindow" } handle)
            MacCoverageMonitor.AllowPanelAcrossSpaces(handle.Handle);
    }
}

internal sealed class WindowsDesktopPlatform : IDesktopPlatform
{
    // Match System.AppUserModel.ID on the Start menu shortcut. Keep this stable
    // across updates, independently of the executable name and installation path.
    private const string AppUserModelId = "XuejiaW.AgentRadar";

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    public string DataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WezTermStatusFloat");

    public IDisposable? TryAcquireInstance()
    {
        var instance = new Mutex(true, @"Local\WezTermStatusFloat", out var createdNew);
        if (createdNew)
        {
            // Set the identity before Avalonia creates any windows. Hook helpers
            // exit before this point and never join the desktop taskbar group.
            var result = SetCurrentProcessExplicitAppUserModelID(AppUserModelId);
            if (result < 0) Trace.WriteLine($"Could not set taskbar identity: 0x{result:X8}");
            return instance;
        }
        instance.Dispose();
        return null;
    }

    public void ConfigurePanel(Window window)
    {
        // WM_MOUSEACTIVATE: handle mouse input without taking focus from the editor.
        Win32Properties.AddWndProcHookCallback(window, (nint hwnd, uint message, nint wParam, nint lParam, ref bool handled) =>
        {
            if (message != 0x0021) return 0;
            handled = true;
            return 3; // MA_NOACTIVATE
        });
    }

    [DllImport("user32.dll")]
    private static extern bool SystemParametersInfoW(uint action, uint param, out int value, uint flags);

    public bool MotionAllowed => SystemParametersInfoW(0x1042, 0, out var enabled, 0) && enabled != 0; // SPI_GETCLIENTAREAANIMATION

    [DllImport("user32.dll")]
    private static extern int SetWindowLongW(nint hwnd, int index, int value);

    private int _addedStyles;
    public void SetClickThrough(Window window, bool enabled)
    {
        if (window.TryGetPlatformHandle() is not { } handle) return;
        const int exStyle = -20, transparent = 0x20, layered = 0x80000;
        var style = WindowsCoverageMonitor.GetWindowLong(handle.Handle, exStyle);
        // Restore only flags we added. Avalonia may already use a layered window.
        if (enabled) _addedStyles |= (transparent | layered) & ~style;
        var next = enabled ? style | _addedStyles : style & ~_addedStyles;
        if (next != style) SetWindowLongW(handle.Handle, exStyle, next);
        if (!enabled) _addedStyles = 0;
    }

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int key);

    public KeyModifiers HoverModifiers() =>
        (GetKeyState(0x10) < 0 ? KeyModifiers.Shift : 0)
        | (GetKeyState(0x11) < 0 ? KeyModifiers.Control : 0)
        | (GetKeyState(0x12) < 0 ? KeyModifiers.Alt : 0)
        | (GetKeyState(0x5B) < 0 || GetKeyState(0x5C) < 0 ? KeyModifiers.Meta : 0);

    public Task<bool> VerifyFocusAsync(int pid, CancellationToken cancellation) =>
        WindowsCoverageMonitor.VerifyFocusAsync(pid, cancellation);

    public bool ShouldShow(bool hasFreshWezTermTabs) => WindowsCoverageMonitor.ShouldShow();
}
