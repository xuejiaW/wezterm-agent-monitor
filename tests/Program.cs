using WezTermAgentMonitor;

if (args is ["--forward-sample", var directory, var agent])
{
    AgentInbox.Forward(directory, agent);
    return;
}

var terminal = new DesktopWindow(true, true, false, false, false, new PixelRect(100, 100, 500, 500));
var overlapping = new DesktopWindow(false, true, false, false, false, new PixelRect(450, 200, 800, 600));
var separate = overlapping with { Bounds = new PixelRect(600, 100, 900, 500) };
var touching = overlapping with { Bounds = new PixelRect(500, 100, 800, 500) };
var checks = new (string Name, bool Expected, DesktopWindow[] Windows)[]
{
    ("terminal visible", false, [terminal]),
    ("another window on the same display but not covering it", false, [separate, terminal]),
    ("window touching only the edge", false, [touching, terminal]),
    ("other window partially covers terminal", true, [overlapping, terminal]),
    ("overlapping window is behind terminal", false, [terminal, overlapping]),
    ("hidden window", false, [overlapping with { IsVisible = false }, terminal]),
    ("minimized covering window", false, [overlapping with { IsMinimized = true }, terminal]),
    ("window on another virtual desktop", false, [overlapping with { IsCloaked = true }, terminal]),
    ("system or floating utility window", false, [overlapping with { IsIgnored = true }, terminal]),
    ("minimized terminal", true, [terminal with { IsMinimized = true }]),
    ("no terminal", false, [overlapping]),
    ("one of two terminals is covered", true, [overlapping, terminal, terminal with { Bounds = separate.Bounds }])
};
foreach (var check in checks)
{
    var actual = CoverageEvaluator.ShouldShow(check.Windows);
    if (actual != check.Expected) throw new Exception($"Failed: {check.Name}; got {actual}");
    Console.WriteLine($"PASS {check.Name}");
}
if (CoverageEvaluator.ShouldShow([overlapping, terminal], weztermIsForeground: true))
    throw new Exception("Failed: foreground WezTerm must hide the bar");
Console.WriteLine("PASS foreground WezTerm hides the bar even with an overlapping window");

var desktopChecks = new (string Name, bool? Expected, bool Foreground, bool FreshTabs, DesktopWindow[] Windows)[]
{
    ("another desktop with fresh WezTerm tabs", true, false, true, [separate]),
    ("another desktop with WezTerm still active", true, true, true, []),
    ("desktop with foreground WezTerm", false, true, true, [overlapping, terminal]),
    ("desktop with uncovered WezTerm", null, false, true, [separate, terminal]),
    ("desktop with covered WezTerm", true, false, true, [overlapping, terminal]),
    ("desktop without visible WezTerm or fresh tabs", null, false, false, [separate])
};
foreach (var check in desktopChecks)
{
    var actual = CoverageEvaluator.ShouldShowFromOnScreenWindows(check.Windows, check.Foreground, check.FreshTabs);
    if (actual != check.Expected) throw new Exception($"Failed: {check.Name}; got {actual}");
    Console.WriteLine($"PASS {check.Name}");
}

SnapshotStoreTests.Run();
await ActivationTests.Run();
SettingsTests.Run();
PaneActivityTests.Run();
BarPresentationTests.Run();
AgentEventTests.Run();
await AgentEventTests.CheckPipeAsync();

if (OperatingSystem.IsWindows())
    Console.WriteLine($"Current desktop: show = {WindowsCoverageMonitor.ShouldShow()}");
