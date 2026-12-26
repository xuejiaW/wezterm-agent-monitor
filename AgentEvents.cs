using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using System.Threading.Channels;

namespace WezTermAgentMonitor;

internal enum EventKind { Start, Resume, Approval, Question, Stop, Interrupted, Failure }

internal sealed record AgentEvent(string Publisher, int Pane, string Agent, string Session, string? Turn,
    EventKind Kind, long At, string? ToolKey = null, string? CallKey = null)
{
    // Only routing and lifecycle metadata crosses the local pipe. Never copy tool input,
    // transcript paths, responses, prompts or notification text into the monitor.
    public static AgentEvent? Parse(string agent, string? socket, string? pane, JsonElement input, long at)
    {
        var endpoint = Path.GetFileName(socket);
        if (agent is not ("codex" or "claude") || endpoint == null ||
            !endpoint.StartsWith("gui-sock-", StringComparison.Ordinal) ||
            !int.TryParse(endpoint[9..], out var pid) || pid <= 0 ||
            !int.TryParse(pane, out var id) || id < 0 || input.ValueKind != JsonValueKind.Object) return null;

        string? Field(string key) => input.TryGetProperty(key, out var value) &&
            value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (Field("session_id") is not { Length: > 0 and <= 160 } session ||
            !string.IsNullOrEmpty(Field("agent_id")) || Field("turn_id")?.Length > 160) return null;

        var ask = Field("tool_name") is "AskUserQuestion" or "request_user_input";
        EventKind? kind = Field("hook_event_name") switch
        {
            "UserPromptSubmit" => EventKind.Start,
            "PermissionRequest" => ask ? EventKind.Question : EventKind.Approval,
            "PreToolUse" when ask => EventKind.Question,
            "PostToolUse" or "PostToolUseFailure" => EventKind.Resume,
            "Stop" => EventKind.Stop,
            "Interrupt" => EventKind.Interrupted,
            "StopFailure" => EventKind.Failure,
            _ => null
        };
        if (kind == null) return null;
        // Keep the tool name separate: some hosts omit the call ID on PermissionRequest.
        static string? Digest(string? value) => !string.IsNullOrEmpty(value)
            ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)))
            : null;
        return new AgentEvent(pid.ToString(), id, agent, session, Field("turn_id"), kind.Value, at,
            Digest(Field("tool_name")), Digest(Field("tool_use_id") ?? Field("call_id")));
    }
}

internal sealed class AgentInbox
{
    private readonly Channel<AgentEvent> _events = Channel.CreateBounded<AgentEvent>(128);

    public IEnumerable<AgentEvent> Drain()
    {
        while (_events.Reader.TryRead(out var item)) yield return item;
    }

    public async Task ListenAsync(string listener, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream("wam-" + listener, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(500);
                var data = new byte[2048];
                var size = 0;
                while (size < data.Length)
                {
                    var n = await pipe.ReadAsync(data.AsMemory(size), timeout.Token);
                    if (n == 0) break;
                    size += n;
                }
                if (JsonSerializer.Deserialize<AgentEvent>(data.AsSpan(0, size)) is { } signal)
                    _events.Writer.TryWrite(signal);
            }
            catch (OperationCanceledException) { }
            catch (JsonException) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(200);
            }
        }
    }

    // Runs in a separate, non-interactive process before the single-instance check.
    // Always exit silently without returning an approval, denial or context to the agent.
    public static void Forward(string directory, string agent)
    {
        try
        {
            var pane = Environment.GetEnvironmentVariable("WEZTERM_PANE");
            var socket = Environment.GetEnvironmentVariable("WEZTERM_UNIX_SOCKET");
            if (pane == null || socket == null || !Console.IsInputRedirected) return;
            var marker = File.ReadAllText(Path.Combine(directory, "listener.txt")).Trim().Split(' ');
            if (marker.Length != 2 || !Guid.TryParseExact(marker[1], "N", out _) ||
                !long.TryParse(marker[0], out var updated) ||
                DateTimeOffset.UtcNow.ToUnixTimeSeconds() - updated is < -5 or > 8) return;

            using var process = Process.GetCurrentProcess();
            var at = new DateTimeOffset(process.StartTime).ToUnixTimeMilliseconds();
            using var input = Console.OpenStandardInput();
            using var buffer = new MemoryStream();
            var block = new byte[8192];
            int count;
            while ((count = input.Read(block)) != 0)
            {
                if (buffer.Length + count > 4 * 1024 * 1024) return;
                buffer.Write(block, 0, count);
            }
            buffer.Position = 0;
            using var json = JsonDocument.Parse(buffer);
            var signal = AgentEvent.Parse(agent, socket, pane, json.RootElement, at);
            if (signal == null) return;
            using var pipe = new NamedPipeClientStream(".", "wam-" + marker[1], PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(100);
            pipe.Write(JsonSerializer.SerializeToUtf8Bytes(signal));
        }
        catch (Exception) { /* Optional telemetry must never block or fail an agent operation. */ }
    }
}
