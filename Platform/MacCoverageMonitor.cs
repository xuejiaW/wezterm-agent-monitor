using System.Runtime.InteropServices;

namespace WezTermAgentMonitor;

internal static class MacCoverageMonitor
{
    private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string ApplicationServices = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    private const uint OnScreenOnly = 1;
    private const uint ExcludeDesktopElements = 16;
    private const int NormalWindowLevel = 0;
    private const int FloatingWindowLevel = 3;
    private const int RegularApplication = 0;
    private const int CFNumberInt = 9;
    private const int CFNumberDouble = 13;
    private const uint Utf8 = 0x08000100;

    // Native strings are retained for the lifetime of this monitor.
    private static readonly nint Graphics = NativeLibrary.Load(CoreGraphics);
    private static readonly nint OwnerPid = WindowKey("kCGWindowOwnerPID");
    private static readonly nint Layer = WindowKey("kCGWindowLayer");
    private static readonly nint Alpha = WindowKey("kCGWindowAlpha");
    private static readonly nint Bounds = WindowKey("kCGWindowBounds");
    private static readonly nint WezTermBundle = CFStringCreateWithCString(0, "com.github.wez.wezterm", Utf8);
    private static readonly nint AXWindows = CFStringCreateWithCString(0, "AXWindows", Utf8);
    private static readonly nint AXMinimized = CFStringCreateWithCString(0, "AXMinimized", Utf8);

    public static bool HasAccessibilityAccess() => AXIsProcessTrusted();

    // Only after the bridge has resolved the requested window and selected its tab.
    public static void ActivateApplication(int pid)
    {
        var workspace = Get(objc_getClass("NSWorkspace"), "sharedWorkspace");
        foreach (var app in Elements(Get(workspace, "runningApplications")))
        {
            if ((int)Get(app, "processIdentifier") != pid) continue;
            var bundle = Get(app, "bundleIdentifier");
            if (bundle != 0 && CFEqual(bundle, WezTermBundle))
                Activate(app, sel_registerName("activateWithOptions:"), 0);
            return;
        }
    }

    public static bool IsForeground(int pid)
    {
        var workspace = Get(objc_getClass("NSWorkspace"), "sharedWorkspace");
        return (int)Get(Get(workspace, "frontmostApplication"), "processIdentifier") == pid;
    }

    public static bool ShouldShow(bool hasFreshWezTermTabs)
    {
        var workspace = Get(objc_getClass("NSWorkspace"), "sharedWorkspace");
        var applications = Get(workspace, "runningApplications");
        var foreground = Get(Get(workspace, "frontmostApplication"), "processIdentifier");
        var weztermPids = new HashSet<int>();
        var appPids = new HashSet<int>();
        foreach (var app in Elements(applications))
        {
            var pid = (int)Get(app, "processIdentifier");
            if (Get(app, "activationPolicy") == RegularApplication && pid != Environment.ProcessId)
                appPids.Add(pid);
            var bundle = Get(app, "bundleIdentifier");
            if (bundle != 0 && CFEqual(bundle, WezTermBundle) && Get(app, "isHidden") == 0)
                weztermPids.Add(pid);
        }
        if (weztermPids.Count == 0) return false;

        var windows = ReadOnScreenWindows(weztermPids, appPids);
        var shouldShow = CoverageEvaluator.ShouldShowFromOnScreenWindows(
            windows, weztermPids.Contains((int)foreground), hasFreshWezTermTabs);
        return shouldShow ?? (HasAccessibilityAccess() && weztermPids.Any(HasMinimizedWindow));
    }

    public static void AllowPanelAcrossSpaces(nint window)
    {
        const nuint canJoinAllSpaces = 1 << 0;
        const nuint moveToActiveSpace = 1 << 1;
        const nuint fullScreenPrimary = 1 << 7;
        const nuint fullScreenAuxiliary = 1 << 8;
        const nuint fullScreenNone = 1 << 9;
        const nuint stageManagerPrimaryOrAuxiliary = (1 << 16) | (1 << 17);
        const nuint canJoinAllApplications = 1 << 18;
        var behavior = (nuint)Get(window, "collectionBehavior");
        behavior &= ~(moveToActiveSpace | fullScreenPrimary | fullScreenNone | stageManagerPrimaryOrAuxiliary);
        behavior |= canJoinAllSpaces | fullScreenAuxiliary | canJoinAllApplications;
        SetWindowBehavior(window, sel_registerName("setCollectionBehavior:"), behavior);
    }

    private static List<DesktopWindow> ReadOnScreenWindows(HashSet<int> weztermPids, HashSet<int> appPids)
    {
        // Quartz lists windows in front-to-back order. Elevated system overlays and our own bar are excluded.
        var result = new List<DesktopWindow>();
        var windows = CGWindowListCopyWindowInfo(OnScreenOnly | ExcludeDesktopElements, 0);
        if (windows == 0) return result;
        try
        {
            foreach (var window in Elements(windows))
            {
                var pid = ReadInt(window, OwnerPid);
                var isTarget = weztermPids.Contains(pid);
                if (!isTarget && !appPids.Contains(pid)) continue;
                if (ReadInt(window, Layer) is < NormalWindowLevel or > FloatingWindowLevel) continue;
                var opacity = CFDictionaryGetValue(window, Alpha);
                if (opacity == 0 || !CFNumberGetDouble(opacity, CFNumberDouble, out var alpha) || alpha <= 0) continue;
                var bounds = CFDictionaryGetValue(window, Bounds);
                if (bounds == 0 || !CGRectMakeWithDictionaryRepresentation(bounds, out var rect)) continue;
                var pixels = new PixelRect((int)Math.Round(rect.X), (int)Math.Round(rect.Y),
                    (int)Math.Round(rect.X + rect.Width), (int)Math.Round(rect.Y + rect.Height));
                if (pixels.HasArea) result.Add(new DesktopWindow(isTarget, true, false, false, false, pixels));
            }
            return result;
        }
        finally
        {
            CFRelease(windows);
        }
    }

    private static bool HasMinimizedWindow(int pid)
    {
        var app = AXUIElementCreateApplication(pid);
        if (app == 0) return false;
        try
        {
            AXUIElementSetMessagingTimeout(app, 0.1f);
            if (AXUIElementCopyAttributeValue(app, AXWindows, out var windows) != 0 || windows == 0) return false;
            try
            {
                foreach (var window in Elements(windows))
                {
                    if (AXUIElementCopyAttributeValue(window, AXMinimized, out var minimized) != 0 || minimized == 0)
                        continue;
                    try { if (CFBooleanGetValue(minimized)) return true; }
                    finally { CFRelease(minimized); }
                }
                return false;
            }
            finally
            {
                CFRelease(windows);
            }
        }
        finally
        {
            CFRelease(app);
        }
    }

    private static nint WindowKey(string name) => Marshal.ReadIntPtr(NativeLibrary.GetExport(Graphics, name));

    private static int ReadInt(nint dictionary, nint key)
    {
        var value = CFDictionaryGetValue(dictionary, key);
        return value != 0 && CFNumberGetInt(value, CFNumberInt, out var number) ? number : -1;
    }

    public static bool MotionAllowed =>
        Get(Get(objc_getClass("NSWorkspace"), "sharedWorkspace"), "accessibilityDisplayShouldReduceMotion") == 0;

    public static void IgnoreMouse(nint window, bool enabled) =>
        SetMouseFlag(window, sel_registerName("setIgnoresMouseEvents:"), enabled);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void SetMouseFlag(nint window, nint selector, [MarshalAs(UnmanagedType.I1)] bool enabled);

    private static nint Get(nint receiver, string selector) => objc_msgSend(receiver, sel_registerName(selector));

    private static IEnumerable<nint> Elements(nint array)
    {
        if (array == 0) yield break;
        var count = CFArrayGetCount(array);
        for (nint index = 0; index < count; index++) yield return CFArrayGetValueAtIndex(array, index);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct CGRect
    {
        public readonly double X, Y, Width, Height;
    }

    [DllImport(ObjC)] private static extern nint objc_getClass(string name);
    [DllImport(ObjC)] private static extern nint sel_registerName(string name);
    [DllImport(ObjC)] private static extern nint objc_msgSend(nint receiver, nint selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool Activate(nint receiver, nint selector, nuint options);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void SetWindowBehavior(nint receiver, nint selector, nuint behavior);
    [DllImport(CoreGraphics)] private static extern nint CGWindowListCopyWindowInfo(uint options, uint relativeToWindow);
    [DllImport(CoreGraphics)] [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool CGRectMakeWithDictionaryRepresentation(nint bounds, out CGRect rect);
    [DllImport(CoreFoundation)] private static extern nint CFStringCreateWithCString(nint allocator, string text, uint encoding);
    [DllImport(CoreFoundation)] [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool CFEqual(nint first, nint second);
    [DllImport(CoreFoundation)] private static extern nint CFArrayGetCount(nint array);
    [DllImport(CoreFoundation)] private static extern nint CFArrayGetValueAtIndex(nint array, nint index);
    [DllImport(CoreFoundation)] private static extern nint CFDictionaryGetValue(nint dictionary, nint key);
    [DllImport(CoreFoundation, EntryPoint = "CFNumberGetValue")] [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool CFNumberGetInt(nint number, int type, out int value);
    [DllImport(CoreFoundation, EntryPoint = "CFNumberGetValue")] [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool CFNumberGetDouble(nint number, int type, out double value);
    [DllImport(CoreFoundation)] [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool CFBooleanGetValue(nint value);
    [DllImport(CoreFoundation)] private static extern void CFRelease(nint value);
    [DllImport(ApplicationServices)] [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool AXIsProcessTrusted();
    [DllImport(ApplicationServices)] private static extern nint AXUIElementCreateApplication(int pid);
    [DllImport(ApplicationServices)] private static extern int AXUIElementSetMessagingTimeout(nint element, float seconds);
    [DllImport(ApplicationServices)] private static extern int AXUIElementCopyAttributeValue(nint element, nint attribute, out nint value);
}
