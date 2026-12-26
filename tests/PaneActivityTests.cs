using WezTermAgentMonitor;

internal static class PaneActivityTests
{
    public static void Run()
    {
        var tracker = new PaneTracker();
        var first = new PaneSnapshot { PaneId = 0, AgentType = "codex", Status = "working" };
        var second = new PaneSnapshot { PaneId = 1, AgentType = "claude", Status = "working" };
        var tab = new TabSnapshot { TabId = 1, Panes = [first, second] };
        var window = new StatusSnapshot { SessionId = "a", PublisherId = "1", Tabs = [tab] };
        void Tick(int at, int? viewed = null, bool stale = false)
        {
            window.ViewedPaneId = viewed;
            window.UpdatedAt = at;
            tracker.Observe([(window, stale)], at);
        }
        PaneActivity Activity(PaneSnapshot pane) => tracker.Get(window, pane)!;
        Tick(1);
        tab.Title = "renamed";
        tab.Index = 4;
        tab.Panes.Reverse();
        window.Workspace = "other";
        Tick(4);
        Check(Activity(first).Since == 1 && !Activity(first).Unread, "short gap and tab changes keep start time");
        second.Status = first.Status = "idle";
        Tick(5);
        Check(Activity(first).Unread && Activity(second).Unread, "simultaneous finishes stay separate");
        Tick(5, 0);
        Tick(6, 0, stale: true);
        Check(Activity(first).Unread, "duplicate and stale messages cannot mark a pane read");
        Tick(7, 0);
        Check(!Activity(first).Unread && Activity(second).Unread, "viewing one pane clears only its marker");
        window.PublisherId = "2";
        Tick(8);
        Check(!Activity(second).Unread && Activity(second).Since == 8, "different publisher and first idle observation");
        window.PublisherId = "1";
        second.Status = "waiting";
        Tick(9);
        Check(Activity(second).Since == 9 && Activity(second).Unread, "new wait retains unviewed completion");
        window.SessionId = "b";
        Tick(10);
        Check(!Activity(second).Unread, "restarted session reusing IDs starts clean");
        first.Status = "working";
        Tick(11);
        first.Status = "idle";
        Tick(19);
        Check(!Activity(first).Unread && Activity(first).Since == 19, "no inferred completion after stale gap");
        tracker.Observe([], 51);
        Check(tracker.Get(window, first) == null, "expired panes release their history");
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception($"Failed: {name}");
        Console.WriteLine($"PASS {name}");
    }
}
