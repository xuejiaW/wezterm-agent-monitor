using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using WezTermAgentMonitor;

internal static class AgentEventTests
{
    public static void Run()
    {
        AgentEvent? Parse(string name, string? socket = "/tmp/gui-sock-101", string tool = "Bash") =>
            AgentEvent.Parse("codex", socket, "0", JsonSerializer.SerializeToElement(new
            {
                hook_event_name = name, session_id = "agent-a", turn_id = "turn-a", tool_name = tool,
                prompt = "private sample", tool_input = new { command = "private input" }
            }), 100000);

        var request = Parse("PermissionRequest")!;
        Check(request is { Publisher: "101", Pane: 0, Kind: EventKind.Approval } &&
            !JsonSerializer.Serialize(request).Contains("private"), "only routing metadata crosses the pipe");
        Check(Parse("Stop", null) == null && Parse("Stop", "/tmp/sock") == null &&
            Parse("Unrelated") == null && Parse("PreToolUse") == null, "skip unaddressable and irrelevant events");
        Check(Parse("PreToolUse", tool: "AskUserQuestion")?.Kind == EventKind.Question &&
            Parse("PostToolUseFailure")?.Kind == EventKind.Resume, "question is distinct from tool retry");
        var pane = new PaneSnapshot { AgentType = "codex", PaneId = 0, Status = "idle", Signal = "working" };
        var peer = new PaneSnapshot { AgentType = "codex", PaneId = 0, Status = "idle" };
        StatusSnapshot Window(string pid, PaneSnapshot p) => new()
        {
            PublisherId = pid, SessionId = "bridge", UpdatedAt = 100,
            Tabs = [new() { TabId = 0, Panes = [p] }]
        };
        var window = Window("101", pane);
        var other = Window("202", peer);
        var resolver = new StatusResolver();
        var tracker = new PaneTracker();
        var snapshots = new[] { (window, false), (other, false) };
        void Apply(long time, params AgentEvent[] events)
        {
            window.UpdatedAt = time / 1000;
            resolver.Apply(snapshots, events, time, true);
            tracker.Observe(snapshots, time / 1000);
        }

        Apply(100000);
        Check(resolver.LastMatched("codex") == null, "terminal signals are not proof of hook delivery");
        Check(pane.Status == "working" && !pane.FromHook, "terminal refinement used before event");
        resolver.Apply(snapshots, [], 100000, false);
        Check(pane.Status == "idle", "refinements can be turned off");
        Apply(100010, request, request);
        Check(resolver.LastMatched("codex")?.ToUnixTimeMilliseconds() == 100010 &&
            resolver.LastMatched("claude") == null, "track matched events independently by agent");
        Check(pane.Status == "approval" && peer.Status == "idle" && pane.FromHook, "exact instance wins over terminal");
        var view = BarPresentation.Build(snapshots, tracker, new(), true);
        Check(view.Counts.Approval == 1 && view.Counts.Waiting == 0 && view.Details.Single().Color == "#FF994C",
            "permission has separate pending count and orange indicator");
        Apply(100120, request with { Kind = EventKind.Resume, At = 99999 },
            request with { Kind = EventKind.Stop, At = 100100, Turn = "old" },
            request with { Kind = EventKind.Stop, At = 100110, Session = "old" });
        Check(pane.Status == "approval", "late, wrong-turn and wrong-session events ignored");
        Apply(100200, request with { Kind = EventKind.Resume, At = 100200, ToolKey = "different" });
        Check(pane.Status == "approval", "parallel tool cannot dismiss a different approval");
        Apply(100250, request with { Kind = EventKind.Resume, At = 100250 });
        Check(pane.Status == "working", "resuming a tool clears its approval");
        Apply(101000, request with { Kind = EventKind.Question, At = 101000 });
        Check(pane.Status == "question", "question enters pending");
        Apply(101500, request with { Kind = EventKind.Stop, At = 101500 });
        Check(pane.Status == "completed" && tracker.Get(window, pane)!.Unread, "stop on same heartbeat marks completion");
        window.ViewedPaneId = 0;
        Apply(102000, request with { Kind = EventKind.Resume, At = 102000 });
        Check(pane.Status == "completed" && !tracker.Get(window, pane)!.Unread, "late tool completion cannot revive a stopped turn");
        Apply(110000);
        Check(!pane.FromHook && pane.Status == "working", "expired event falls back to terminal");
        Apply(111000, request with { Kind = EventKind.Start, Turn = "b", At = 111000 });
        Apply(112000, request with { Kind = EventKind.Interrupted, Turn = "b", At = 112000 });
        Check(pane.Status == "interrupted" && !tracker.Get(window, pane)!.Unread, "interrupt does not imply completion");
        window.SessionId = "reloaded";
        Apply(112200);
        Check(!pane.FromHook, "bridge restart drops previous event");
        resolver.Apply([(window, true)], [request], 100000, true);
        Check(pane.Status == pane.RawStatus, "stale window cannot accept events");

        AgentEvent? WithCall(string? child) => AgentEvent.Parse("claude", "/tmp/gui-sock-101", "0",
            JsonSerializer.SerializeToElement(new { session_id = "a", hook_event_name = "PermissionRequest",
                agent_id = child, tool_name = "Bash", tool_use_id = "private-call" }), 123000);
        Check(WithCall("child-1") == null, "identified child cannot replace the pane's main status");
        Check(WithCall(null) is { CallKey.Length: 64 } call && !JsonSerializer.Serialize(call).Contains("private-call"),
            "tool call identifiers are digested");
        var first = request with { At = 123000, CallKey = "first" };
        var second = first with { At = 123001, CallKey = "second" };
        var question = first with { At = 123002, Kind = EventKind.Question, ToolKey = "ask", CallKey = "q" };
        Apply(123010, first, second, question, question with { CallKey = null });
        Apply(1923000);
        Check(pane.Status == "approval" && pane.FromHook && peer.Status == "idle",
            "approval survives thirty minutes without hooks and outranks a question");
        Apply(1923010, first with { At = 1923010, Kind = EventKind.Resume, CallKey = null });
        Apply(1923020, first with { At = 1923020, Kind = EventKind.Resume });
        Check(pane.Status == "approval", "ambiguous completion cannot dismiss a concurrent same-name call");
        Apply(1923030, first with { At = 1923030, Kind = EventKind.Resume });
        Check(pane.Status == "approval", "duplicate completion does not dismiss another call");
        Apply(1923040, second with { At = 1923040, Kind = EventKind.Resume });
        Apply(3723040);
        Check(pane.Status == "question" && pane.FromHook, "unanswered question stays visible after approvals end");
        Apply(3723050, question with { At = 3723050, Kind = EventKind.Resume });
        Check(pane.Status == "working", "one answer clears both question notifications");
        Apply(3723060, first with { At = 3723060 });
        Apply(3723070, first with { At = 3723070, Kind = EventKind.Start, Turn = "new" });
        Check(pane.Status == "working", "new turn releases an unanswered approval");
        Apply(3723080, first with { At = 3723080, Turn = "new" });
        resolver.Apply([(window, true)], [], 3730000, true);
        Apply(3730100);
        Check(!pane.FromHook, "stale pane cannot resurrect an old approval");
        Apply(3730200, first with { At = 3730200 });
        resolver.ForgetAgent("codex");
        Apply(3730300);
        Check(!pane.FromHook && resolver.LastMatched("codex") == null, "removing hooks clears waits and delivery status");
        resolver.Apply([(window, false), (Window("101", peer), false)], [first with { At = 3730400 }], 3730400, true);
        Check(!peer.FromHook && !pane.FromHook, "overlapping snapshots cannot route an event by read order");
        Apply(3730500, first with { At = 3730500 });
        Apply(7330501);
        Check(!pane.FromHook, "missing end event eventually releases a live pane");
        CheckConfig();
    }

    public static async Task CheckPipeAsync()
    {
        var root = Directory.CreateTempSubdirectory("wam-hook-pipe-");
        var inbox = new AgentInbox();
        var listener = Guid.NewGuid().ToString("N");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var listening = inbox.ListenAsync(listener, timeout.Token);
        try
        {
            foreach (var agent in new[] { "codex", "claude" })
            {
                File.WriteAllText(Path.Combine(root.FullName, "listener.txt"),
                    $"{DateTimeOffset.UtcNow.ToUnixTimeSeconds()} {listener}");
                var start = new ProcessStartInfo(Environment.ProcessPath!)
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                    RedirectStandardOutput = true, RedirectStandardError = true
                };
                if (Path.GetFileNameWithoutExtension(start.FileName) == "dotnet")
                    start.ArgumentList.Add(typeof(AgentEventTests).Assembly.Location);
                foreach (var arg in new[] { "--forward-sample", root.FullName, agent }) start.ArgumentList.Add(arg);
                start.Environment["WEZTERM_PANE"] = "7";
                start.Environment["WEZTERM_UNIX_SOCKET"] = "/tmp/gui-sock-123";
                using var child = Process.Start(start)!;
                await child.StandardInput.WriteLineAsync(
                    """{"session_id":"test","hook_event_name":"PermissionRequest","tool_name":"Bash","tool_input":{"command":"private"}}""");
                child.StandardInput.Close();
                await child.WaitForExitAsync(timeout.Token);
                Check(child.ExitCode == 0 && child.StandardOutput.ReadToEnd() == "" &&
                    child.StandardError.ReadToEnd() == "", agent + " hook exits silently");
                AgentEvent? received;
                while ((received = inbox.Drain().SingleOrDefault()) == null) await Task.Delay(10, timeout.Token);
                Check(received is { Publisher: "123", Pane: 7, Kind: EventKind.Approval } &&
                    received.Agent == agent && !JsonSerializer.Serialize(received).Contains("private"),
                    agent + " isolated stdin to local pipe");
            }
        }
        finally
        {
            timeout.Cancel();
            await listening;
            root.Delete(recursive: true);
        }
    }

    private static void CheckConfig()
    {
        var root = Directory.CreateTempSubdirectory("wam-hook-config-");
        try
        {
            foreach (var agent in new[] { "codex", "claude" })
            {
                var path = Path.Combine(root.FullName, agent + ".json");
                var original = """{"other":true,"hooks":{"Stop":[{"hooks":[{"type":"command","command":"prior"}]}]}}""";
                File.WriteAllText(path, original);
                var config = new HookConfig(path, agent, "C:/Local/Monitor.exe");
                config.SetRegistered(true);
                var first = File.ReadAllText(path);
                config.SetRegistered(true);
                Check(config.Registration() == (6, 6) && first == File.ReadAllText(path) && first.Contains("prior") &&
                    first.Contains(agent == "codex" ? "Interrupt" : "PostToolUseFailure"), agent + " registration merges once");
                var partial = JsonNode.Parse(first)!;
                partial["hooks"]!.AsObject().Remove("UserPromptSubmit");
                File.WriteAllText(path, partial.ToJsonString());
                Check(config.Registration() == (5, 6), agent + " partial registration is visible");
                config.SetRegistered(false);
                Check(config.Registration() == (0, 6) && JsonNode.DeepEquals(JsonNode.Parse(original), JsonNode.Parse(File.ReadAllText(path))),
                    agent + " removal preserves user hooks");
                File.WriteAllText(path, "{");
                try { config.SetRegistered(true); }
                catch (JsonException) { }
                Check(File.ReadAllText(path) == "{", agent + " invalid file not overwritten");
            }
        }
        finally { root.Delete(recursive: true); }
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception($"Failed: {name}");
        Console.WriteLine($"PASS {name}");
    }
}
