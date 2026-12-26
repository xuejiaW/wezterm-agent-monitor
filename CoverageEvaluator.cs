namespace WezTermAgentMonitor;

internal readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public bool HasArea => Right > Left && Bottom > Top;

    public bool Intersects(PixelRect other) =>
        Left < other.Right && Right > other.Left && Top < other.Bottom && Bottom > other.Top;
}

// The input is ordered from the front of the desktop to the back.
internal readonly record struct DesktopWindow(
    bool IsWezTerm,
    bool IsVisible,
    bool IsMinimized,
    bool IsCloaked,
    bool IsIgnored,
    PixelRect Bounds);

internal static class CoverageEvaluator
{
    // A null result leaves minimized-window detection to the system API.
    public static bool? ShouldShowFromOnScreenWindows(
        IReadOnlyList<DesktopWindow> windows, bool weztermIsForeground, bool hasFreshWezTermTabs)
    {
        var hasOnScreenWezTerm = windows.Any(window => window.IsWezTerm);
        if (weztermIsForeground && hasOnScreenWezTerm) return false;
        if (ShouldShow(windows) || (!hasOnScreenWezTerm && hasFreshWezTermTabs)) return true;
        return null;
    }

    public static bool ShouldShow(IReadOnlyList<DesktopWindow> windows, bool weztermIsForeground = false)
    {
        if (weztermIsForeground) return false;

        var blockers = new List<PixelRect>();
        foreach (var window in windows)
        {
            if (window.IsIgnored || window.IsCloaked) continue;
            if (window.IsWezTerm)
            {
                if (window.IsMinimized) return true;
                if (window.IsVisible && window.Bounds.HasArea &&
                    blockers.Any(blocker => blocker.Intersects(window.Bounds))) return true;
                continue;
            }
            if (window.IsVisible && !window.IsMinimized && window.Bounds.HasArea)
                blockers.Add(window.Bounds);
        }
        return false;
    }
}
