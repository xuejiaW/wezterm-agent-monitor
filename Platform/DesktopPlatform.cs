using System.Diagnostics;
using Avalonia.Controls;

namespace WezTermAgentMonitor;

// Keep the original data directories and lock names for existing Lua bridges and installations.
internal interface IDesktopPlatform
{
    string DataDirectory { get; }
    AccessibilitySettings? Accessibility => null;
    IDisposable? TryAcquireInstance();
    bool ShouldShow(bool hasFreshWezTermTabs);
    void ConfigurePanel(Window window) { }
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

    public bool ShouldShow(bool hasFreshWezTermTabs) => MacCoverageMonitor.ShouldShow(hasFreshWezTermTabs);

    public void ConfigurePanel(Window window)
    {
        if (window.TryGetPlatformHandle() is { HandleDescriptor: "NSWindow" } handle)
            MacCoverageMonitor.AllowPanelAcrossSpaces(handle.Handle);
    }
}

internal sealed class WindowsDesktopPlatform : IDesktopPlatform
{
    public string DataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WezTermStatusFloat");

    public IDisposable? TryAcquireInstance()
    {
        var instance = new Mutex(true, @"Local\WezTermStatusFloat", out var createdNew);
        if (createdNew) return instance;
        instance.Dispose();
        return null;
    }

    public bool ShouldShow(bool hasFreshWezTermTabs) => WindowsCoverageMonitor.ShouldShow();
}
