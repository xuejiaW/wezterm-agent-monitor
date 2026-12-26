# 状态来源与原生事件 / Status events

Agent Radar 默认使用 Agent Deck 和 Lua 终端特征。可在设置中关闭增强识别，保留原有 `status_for_pane` 回调。可选 Hook 只辅助已识别的分屏，不替代 Agent Deck。

| 本机核对版本 / Local version | 登记事件 / Registered events |
| --- | --- |
| Codex CLI 0.180.0 | UserPromptSubmit, PermissionRequest, PreToolUse (questions only), PostToolUse, Stop, Interrupt |
| Claude Code 2.1.68 | UserPromptSubmit, PermissionRequest, PreToolUse (questions only), PostToolUse, Stop, PostToolUseFailure |

1. 使用固定安装目录的监视器，更新 `wezterm/bridge.lua` 并重新加载 WezTerm。选择「设置 → 状态检测 → 接入 Hook」。每个工具独立登记，影响该用户的所有项目。接入前请检查目标文件。
2. Codex 使用 `$CODEX_HOME/hooks.json`（默认 `~/.codex/hooks.json`），请在 `/hooks` 中检查并信任新增的 `WezTermAgentMonitor --agent-event codex` 命令。Claude Code 使用 `$CLAUDE_CONFIG_DIR/settings.json`（默认 `~/.claude/settings.json`），请在新会话中用 `/hooks` 确认。未信任或未加载时继续使用终端检测。
3. 不再使用时，在卸载或移动程序前点击相应的「移除 Hook」。移除只匹配当前程序路径和参数。修改已有文件时会在同目录保存 `.wam-*.bak` 备份，备份可能包含用户原配置，请勿分享。恢复默认界面设置不会操作第三方 Hook。
4. 可在固定路径下的程序后加 `--install-hooks codex` 或 `--remove-hooks codex`，Claude Code 将参数中的 `codex` 改为 `claude`。两种方式使用相同的配置合并逻辑。

同一个分屏只显示一条状态。只要分屏仍有有效快照，Hook 报告的审批和提问就会保持，审批优先。对应工具返回、当前轮次结束或新一轮对话开始时解除相应提醒。快照失效、分屏关闭或桥接重启后会清除旧提醒。如果 CLI 漏报结束事件，连续一小时没有新事件后恢复终端检测。带独立 `agent_id` 的子任务不会改写主会话的状态。

设置中“已登记”统计当前程序路径下已配置的事件种类。最近收到分屏事件的时间只在本次运行中保存。没有记录时，可在 WezTerm 中开启新对话并发送消息，再检查时间是否更新。在设置中移除 Hook 会清除对应工具的提醒和接收记录。

## Signal precedence and limits

Use **Settings → Status detection** to add or remove hooks separately. Review the exact commands in Codex with `/hooks`. Check Claude Code in a new session. Remove hooks before moving the executable. No trust records or approval decisions are written.

The registered count reflects configured event types for this executable. The last pane event time shows when this monitor matched an incoming hook to a pane during this run. Start a new turn inside WezTerm to check delivery. Removing hooks in Settings clears that agent's reminders and event time.

- The command receives the host's hook JSON on stdin. A local, same-user pipe carries event type, time, session/turn IDs, routing IDs and digests of tool names and call IDs. The receiver never forwards prompt text, command arguments, tool results or transcript paths. No event log is written. The bridge still writes existing tab titles and coarse statuses.
- An event requires a fresh snapshot, the exact GUI PID from `WEZTERM_UNIX_SOCKET` (`gui-sock-<pid>`), `WEZTERM_PANE`, and the matching agent type. Remote shells, missing environment variables, subagents with a separate agent ID and ambiguous targets fall back to terminal detection. Events can be unavailable in daemon-backed clients.
- A pane shows one status. Hook approvals take priority over questions. Requests persist on fresh panes until the matching tool returns, the turn ends, or a new turn starts. When a call ID is missing, a unique tool name is the fallback. Concurrent calls without IDs may be indistinguishable. After an hour without events, pending requests expire even on a live pane. Events over five seconds late or more than one second ahead are dropped. Within each batch events are sorted by time. Older events and exact repeats cannot replace the latest state. Stale snapshots, closed panes and bridge restarts clear pending state.
- Other overrides expire after 4 s for work, 8 s for stop, 5 s for interruption and 30 s for failure. Then local terminal cues and finally Agent Deck apply. The terminal classifier sends only a category and checks for an active dialog footer alongside known prompts.
- `Stop` marks an observed end of a turn, not a successful task. `PostToolUseFailure` can be a retry and never marks a whole turn failed. Neither version above exposes `StopFailure`; the receiver accepts that explicit signal for compatible future integrations only. Ordinary prose questions may be indistinguishable from idle. Existing Agent Deck notifications keep their own rules.

References: [Codex hooks](https://learn.chatgpt.com/docs/hooks) and [Claude Code hooks](https://code.claude.com/docs/en/hooks).
