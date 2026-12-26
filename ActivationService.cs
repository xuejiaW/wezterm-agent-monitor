using System.Text.Json;

namespace WezTermAgentMonitor;

internal sealed record ActivationTarget(string PublisherId, string SessionId, int WindowId, int? TabId, int? PaneId = null);

internal enum ActivationResult
{
    Success, UpdateBridge, Stale, Unavailable, WindowClosed, TabClosed, PaneClosed, FocusFailed, RequestFailed
}

internal sealed class ActivationService(string directory, SnapshotStore store,
    Func<int, CancellationToken, Task<bool>> verifyFocus, Action<int>? activateApplication = null)
{
    public async Task<ActivationResult> ActivateAsync(ActivationTarget target, CancellationToken cancellation)
    {
        if (!int.TryParse(target.PublisherId, out var pid) || pid <= 0 || string.IsNullOrEmpty(target.SessionId)
            || target.TabId is null)
            return ActivationResult.UpdateBridge;

        var id = Guid.NewGuid().ToString("N");
        var request = Path.Combine(directory, $"activate-{pid}.json");
        var temp = request + "." + id;
        var reply = Path.Combine(directory, $"result-{id}");
        var sent = false;
        try
        {
            // Recheck the current snapshot even if the display hasn't changed since the last heartbeat.
            var now = DateTime.UtcNow;
            var (snapshot, stale) = store.Read(now).FirstOrDefault(item =>
                item.Snapshot.PublisherId == target.PublisherId && item.Snapshot.SessionId == target.SessionId &&
                item.Snapshot.WindowId == target.WindowId);
            if (snapshot is null || stale) return ActivationResult.Stale;
            var tab = snapshot.Tabs.FirstOrDefault(t => t.TabId == target.TabId);
            if (tab is null) return ActivationResult.TabClosed;
            if (target.PaneId is int pane && !tab.Panes.Any(p => p.PaneId == pane)) return ActivationResult.PaneClosed;

            File.WriteAllText(temp, JsonSerializer.Serialize(new
            {
                id, listener_id = snapshot.ListenerId, publisher_id = target.PublisherId,
                session_id = target.SessionId, window_id = target.WindowId, tab_id = target.TabId,
                pane_id = target.PaneId ?? -1, expires = new DateTimeOffset(now).ToUnixTimeSeconds() + 3
            }));
            File.Move(temp, request, overwrite: true);
            sent = true;
            var activated = false;
            while (DateTime.UtcNow < now.AddSeconds(3))
            {
                await Task.Delay(40, cancellation);
                if (!activated && activateApplication != null && File.Exists(reply + ".ready"))
                {
                    activateApplication(pid);
                    activated = true;
                }
                if (!File.Exists(reply)) continue;
                return File.ReadAllText(reply) switch
                {
                    "ok" => await verifyFocus(pid, cancellation) ? ActivationResult.Success : ActivationResult.FocusFailed,
                    "stale" => ActivationResult.Stale,
                    "window" => ActivationResult.WindowClosed,
                    "tab" => ActivationResult.TabClosed,
                    "pane" => ActivationResult.PaneClosed,
                    _ => ActivationResult.FocusFailed
                };
            }
            return ActivationResult.Unavailable;
        }
        catch (IOException) { return ActivationResult.RequestFailed; }
        catch (UnauthorizedAccessException) { return ActivationResult.RequestFailed; }
        finally
        {
            Delete(sent ? request : temp);
            Delete(reply);
            Delete(reply + ".ready");
        }
    }

    private static void Delete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
