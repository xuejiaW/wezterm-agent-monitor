namespace WezTermAgentMonitor;

internal sealed class StatusResolver
{
    private readonly Dictionary<PaneKey, TurnState> _turns = [];
    private readonly Dictionary<string, DateTimeOffset> _lastMatched = [];

    public DateTimeOffset? LastMatched(string agent) =>
        _lastMatched.TryGetValue(agent, out var at) ? at : null;

    public void ForgetAgent(string agent)
    {
        _lastMatched.Remove(agent);
        foreach (var key in _turns.Keys.Where(key => key.Agent == agent).ToArray())
            _turns.Remove(key);
    }

    // Keep pending requests separate from progress. Parallel tools can finish in any order.
    private sealed class TurnState
    {
        private readonly List<AgentEvent> _pending = [];
        private AgentEvent? Last { get; set; }
        public bool Expired(long now) =>
            now - Last!.At > (_pending.Count == 0 ? 120_000 : 3_600_000);
        public AgentEvent Display => _pending.FirstOrDefault(e => e.Kind == EventKind.Approval)
            ?? _pending.FirstOrDefault() ?? Last!;

        private int FindRequest(AgentEvent next)
        {
            if (next.CallKey != null)
            {
                var exact = _pending.FindIndex(p => p.CallKey == next.CallKey);
                if (exact >= 0) return exact;
            }
            // A question can arrive twice, first as PreToolUse and then without
            // a call ID as PermissionRequest. Use its name only if unambiguous.
            if (next.ToolKey == null) return -1;
            var index = _pending.FindIndex(p => p.ToolKey == next.ToolKey);
            if (index < 0 || (next.CallKey != null && _pending[index].CallKey != null) ||
                _pending.FindIndex(index + 1, p => p.ToolKey == next.ToolKey) >= 0) return -1;
            return index;
        }

        public void Accept(AgentEvent next)
        {
            if (Last is { } last)
            {
                if (next == last || next.At < last.At) return;
                if (next.Kind == EventKind.Start)
                {
                    if (next.Session == last.Session && next.Turn != null && next.Turn == last.Turn) return;
                }
                else
                {
                    if (last.Session != next.Session ||
                        (last.Turn != null && next.Turn != null && last.Turn != next.Turn) ||
                        last.Kind is EventKind.Stop or EventKind.Interrupted or EventKind.Failure) return;
                    if (next.Turn == null) next = next with { Turn = last.Turn };
                }
            }

            switch (next.Kind)
            {
                case EventKind.Approval:
                case EventKind.Question:
                    var existing = FindRequest(next);
                    if (existing < 0) _pending.Add(next);
                    else if (next.CallKey != null) _pending[existing] = next;
                    break;
                case EventKind.Resume:
                    var match = FindRequest(next);
                    if (match >= 0) _pending.RemoveAt(match);
                    break;
                default:
                    _pending.Clear();
                    break;
            }
            Last = next;
        }
    }

    public void Apply(IReadOnlyList<(StatusSnapshot Snapshot, bool Stale)> snapshots,
        IEnumerable<AgentEvent> events, long now, bool refine)
    {
        var targets = new Dictionary<PaneKey, PaneSnapshot?>();
        foreach (var (window, stale) in snapshots)
        {
            foreach (var pane in window.Tabs.SelectMany(tab => tab.Panes))
            {
                pane.Resolved = null;
                pane.FromHook = false;
                if (stale || pane.PaneId is not int id || string.IsNullOrEmpty(window.PublisherId) ||
                    string.IsNullOrEmpty(window.SessionId) ||
                    pane.AgentType is not ("codex" or "claude")) continue;
                var target = new PaneKey(window.PublisherId, window.SessionId, id, pane.AgentType);
                // During a pane move the old and new window can overlap for a heartbeat.
                if (!targets.TryAdd(target, pane)) targets[target] = null;
                if (refine && pane.Signal is "working" or "idle" or "approval" or "question")
                {
                    // A plain prompt can remain visible throughout a running task.
                    if (pane.Signal != "idle" || pane.RawStatus != "working") pane.Resolved = pane.Signal;
                }
            }
        }

        foreach (var (key, turn) in _turns)
            if (targets.GetValueOrDefault(key) == null || turn.Expired(now))
                _turns.Remove(key);

        foreach (var signal in events.OrderBy(e => e.At))
        {
            if (now - signal.At is < -1000 or > 5000 || !Enum.IsDefined(signal.Kind) ||
                string.IsNullOrEmpty(signal.Session)) continue;
            var matches = targets.Keys.Where(k => k.Publisher == signal.Publisher &&
                k.Pane == signal.Pane && k.Agent == signal.Agent).Take(2).ToArray();
            if (matches.Length != 1 || targets[matches[0]] == null) continue;
            var key = matches[0];
            _lastMatched[signal.Agent] = DateTimeOffset.FromUnixTimeMilliseconds(now);
            if (!_turns.TryGetValue(key, out var turn)) _turns[key] = turn = new TurnState();
            turn.Accept(signal);
        }

        foreach (var (key, turn) in _turns)
        {
            var signal = turn.Display;
            var pane = targets[key]!;
            var age = now - signal.At;
            var status = signal.Kind switch
            {
                EventKind.Approval => "approval",
                EventKind.Question => "question",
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
