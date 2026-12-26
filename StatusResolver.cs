namespace WezTermAgentMonitor;

internal sealed class StatusResolver
{
    private readonly record struct Target(string Publisher, string Bridge, int Pane, string Agent);
    private readonly Dictionary<Target, AgentEvent> _latest = [];

    public void Apply(IReadOnlyList<(StatusSnapshot Snapshot, bool Stale)> snapshots,
        IEnumerable<AgentEvent> events, long now, bool refine)
    {
        var targets = new Dictionary<Target, PaneSnapshot>();
        foreach (var (window, stale) in snapshots)
        {
            foreach (var pane in window.Tabs.SelectMany(tab => tab.Panes))
            {
                pane.Resolved = null;
                pane.FromHook = false;
                if (stale || pane.PaneId is not int id || string.IsNullOrEmpty(window.SessionId) ||
                    pane.AgentType is not ("codex" or "claude")) continue;
                targets[new Target(window.PublisherId, window.SessionId, id, pane.AgentType)] = pane;
                if (refine && pane.Signal is "working" or "idle" or "approval" or "question")
                {
                    // A plain prompt can remain visible throughout a running task.
                    if (pane.Signal != "idle" || pane.RawStatus != "working") pane.Resolved = pane.Signal;
                }
            }
        }

        foreach (var (key, previous) in _latest)
            if (!targets.ContainsKey(key) || now - previous.At > 120_000) _latest.Remove(key);

        foreach (var signal in events.OrderBy(e => e.At))
        {
            if (now - signal.At is < -1000 or > 5000 || !Enum.IsDefined(signal.Kind) ||
                string.IsNullOrEmpty(signal.Session)) continue;
            var matches = targets.Keys.Where(k => k.Publisher == signal.Publisher &&
                k.Pane == signal.Pane && k.Agent == signal.Agent).Take(2).ToArray();
            if (matches.Length != 1) continue;
            var key = matches[0];
            if (_latest.TryGetValue(key, out var last))
            {
                if (signal.At <= last.At) continue;
                if (signal.Kind != EventKind.Start)
                {
                    if (last.Session != signal.Session ||
                        (last.Turn != null && signal.Turn != null && last.Turn != signal.Turn)) continue;
                    if (last.Kind is EventKind.Stop or EventKind.Interrupted or EventKind.Failure) continue;
                    if (signal.Kind == last.Kind && signal.Kind != EventKind.Resume) continue;
                    if (signal.Kind == EventKind.Resume && last.Kind is EventKind.Approval or EventKind.Question &&
                        last.ToolKey != null && last.ToolKey != signal.ToolKey) continue;
                }
            }
            _latest[key] = signal;
        }

        foreach (var (key, signal) in _latest)
        {
            var pane = targets[key];
            var age = now - signal.At;
            var status = signal.Kind switch
            {
                EventKind.Approval when age < 20_000 => "approval",
                EventKind.Question when age < 20_000 => "question",
                EventKind.Stop when age < 8_000 => "completed",
                EventKind.Interrupted when age < 5_000 => "interrupted",
                EventKind.Failure when age < 30_000 => "error",
                EventKind.Start or EventKind.Resume when age < 4_000 &&
                    (age < 1200 || pane.Resolved is not ("approval" or "question")) => "working",
                _ => null
            };
            if (status == null) continue;
            pane.Resolved = status;
            pane.FromHook = true;
        }
    }
}
