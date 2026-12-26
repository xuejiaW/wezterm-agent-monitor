using System.Text.Json;
using WezTermAgentMonitor;

internal static class ActivationTests
{
    public static async Task Run()
    {
        var dir = Directory.CreateTempSubdirectory("wezterm-activation-");
        try
        {
            var store = new SnapshotStore(dir.FullName);
            store.Heartbeat(DateTime.UtcNow);
            var listener = File.ReadAllText(Path.Combine(dir.FullName, "listener.txt")).Split(' ')[1];
            var time = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            void Publish(string pid, long updated)
            {
                var snapshot = new StatusSnapshot
                {
                    ListenerId = listener, PublisherId = pid, SessionId = "session-" + pid,
                    WindowId = 0, UpdatedAt = updated,
                    Tabs = [
                        new() { TabId = 5, Index = 1, Title = "same", Panes = [new() { PaneId = 3 }] },
                        new() { TabId = 0, Index = 2, Title = "same", Panes = [new() { PaneId = 8 }, new() { PaneId = 0 }] }
                    ]
                };
                File.WriteAllText(Path.Combine(dir.FullName, $"window-{pid}-0.json"), JsonSerializer.Serialize(snapshot));
            }
            Publish("101", time - 8);
            Publish("202", time);
            var target = new ActivationTarget("202", "session-202", 0, 0, 0);
            var foreground = true;
            var activated = 0;
            var service = new ActivationService(dir.FullName, store,
                (pid, _) => Task.FromResult(foreground && pid == 202), pid => activated = pid);

            async Task Reject(ActivationTarget invalid, ActivationResult expected, string name)
            {
                Check(await service.ActivateAsync(invalid, default) == expected &&
                    !dir.GetFiles("activate-*").Any(), name);
            }
            await Reject(target with { TabId = null }, ActivationResult.UpdateBridge, "legacy tabs cannot jump");
            await Reject(target with { SessionId = "old" }, ActivationResult.Stale, "PID reuse cannot retarget clicks");
            await Reject(target with { PublisherId = "101", SessionId = "session-101" }, ActivationResult.Stale,
                "expired publisher cannot use fresh peer");
            await Reject(target with { TabId = 9 }, ActivationResult.TabClosed, "closed tab fails before sending");
            await Reject(target with { PaneId = 3 }, ActivationResult.PaneClosed, "pane must belong to clicked tab");

            async Task<ActivationResult> Reply(ActivationTarget click, string response)
            {
                var task = service.ActivateAsync(click, default);
                var request = dir.GetFiles("activate-*.json").Single();
                using var json = JsonDocument.Parse(File.ReadAllText(request.FullName));
                var r = json.RootElement;
                Check(request.Name == "activate-202.json" && r.GetProperty("listener_id").GetString() == listener
                    && r.GetProperty("session_id").GetString() == "session-202"
                    && r.GetProperty("publisher_id").GetString() == "202"
                    && r.GetProperty("window_id").GetInt32() == 0 && r.GetProperty("tab_id").GetInt32() == 0
                    && r.GetProperty("pane_id").GetInt32() == (click.PaneId ?? -1),
                    "exact request for " + (click.PaneId is null ? "tab" : "pane"));
                var path = Path.Combine(dir.FullName, "result-" + r.GetProperty("id").GetString());
                if (response == "ok") File.WriteAllText(path + ".ready", "");
                File.WriteAllText(path + ".tmp", response);
                File.Move(path + ".tmp", path);
                var result = await task;
                Check(!dir.GetFiles("activate-*").Any() && !dir.GetFiles("result-*").Any(), "request files cleaned up");
                return result;
            }

            Check(await Reply(target, "pane") == ActivationResult.PaneClosed && activated == 0,
                "closed after click does not activate application");
            Check(await Reply(target, "ok") == ActivationResult.Success && activated == 202,
                "zero pane ID and matching application");
            foreground = false;
            Check(await Reply(target with { PaneId = null }, "ok") == ActivationResult.FocusFailed,
                "GUI acknowledgement alone cannot confirm foreground focus");
            using var stop = new CancellationTokenSource();
            var canceled = service.ActivateAsync(target, stop.Token);
            stop.Cancel();
            try { await canceled; }
            catch (OperationCanceledException) { }
            Check(canceled.IsCanceled && !dir.GetFiles("activate-*").Any(), "shutdown removes pending request");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception($"Failed: {name}");
        Console.WriteLine($"PASS {name}");
    }
}
