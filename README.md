# Agent Radar

See which AI agents in WezTerm need your input while you work in another app.
A floating bar appears when WezTerm is covered or minimized and hides
when the terminal is visible again.

WezTerm is the currently supported terminal. The executable and app bundle keep the
`WezTermAgentMonitor` name so existing hooks and login items continue to work.

[ä¸­æ–‡è¯´æ˜Ž](docs/ä¸­æ–‡è¯´æ˜Ž.md) Â· [License](LICENSE)

Independent desktop companion for [WezTerm](https://wezterm.org/) and
[WezTerm Agent Deck](https://github.com/Eric162/wezterm-agent-deck)
on Windows and macOS.

## Reading the bar

| Color | Tab status |
| --- | --- |
| Green | Working |
| Blue | Idle |
| Orange | Permission requested |
| Yellow | Waiting for input or an answer |
| Red | Explicit turn failure, when reported |
| Gray | Last update expired |

Hold **Ctrl** on Windows or **Command** on macOS and click a tab number or title to return to its active pane. Click a status dot with the same modifier to focus that pane, even in another WezTerm workspace. An empty placeholder selects the tab. Drag the left grip to move it. The app remembers its position.

## Bar layouts

Choose **Settings → Floating bar → Bar layout**. The selection is saved as `appearance.layout` in `settings.json`.

- **Standard** (default) keeps tab numbers, titles and pane dots. Hover for workspace, window and pane details.
- **Compact** counts waiting (yellow), working (green) and idle (blue) agents. Additional counters show unread completions (purple), ordinary terminal tabs (gray) and stale entries (red). Unread is a marker on an existing agent, not an extra agent.
- **Expanded** groups panes with the longest waits first. Use **Pending only** to see waiting agents and unread completions. Scroll for overflow. Use the same click modifier as in Standard to focus a row.

Click the chevron or compact counts to toggle details. Keyboard users can select **Expand details** or **Collapse details** from the tray menu.

Durations start when the monitor observes a status. A transition from working to idle indicates a possible end of a work cycle, never proof of success. Only viewing the exact pane clears its unread marker. Tracking is in memory and requires the updated Lua bridge.

## Settings

Right-click the bar or use the system tray (Windows) or menu bar (macOS) to open **Settings**. Changes apply immediately.

- In **General → Appearance**, choose System default, Light or Dark. Settings and the floating bar share `appearance.theme` (`System`, `Light`, `Dark`). Existing configurations follow the OS until you choose a theme.
- Choose the system language (Chinese for Chinese locales, English otherwise), Chinese or English.
- Turn on **Start at login** to launch the monitor for the current account. Your existing visibility rules apply. The monitor never launches WezTerm.
- Disable click navigation or choose Ctrl/Command, Alt/Option, Shift or None for a plain click. Hold the chosen key from press through release. Dragging cancels navigation.
- Scale the bar from 80% to 150%. Working indicators respect reduced motion and can be switched off. To restore mouse input, open **Settings** from the tray or menu bar and disable **Let clicks pass through**.
- Choose Automatic, Always or Never, adjust opacity from 20% to 100%, and filter out tabs without agents. If hidden, reopen Settings from the tray or menu bar.

The editor and the bar share `settings.json` under `%LOCALAPPDATA%\WezTermStatusFloat` on Windows or `~/Library/Application Support/WezTermStatusFloat` on macOS. You can edit it while the app runs. The last valid configuration stays active if an edit is invalid. Restore defaults leaves the saved position intact.

Start at login is opt-in and managed by the OS. Restoring defaults leaves it unchanged. Disable it before moving or uninstalling the app. On Windows, the switch reflects the current user's [Run entry](https://learn.microsoft.com/en-us/windows/win32/setupapi/run-and-runonce-registry-keys). If Windows has disabled it, check **Settings → Apps → Startup**. On macOS, use the installed app bundle and approve the [login item](https://developer.apple.com/documentation/servicemanagement/smappservice/mainapp) in System Settings if prompted.

## Optional status events

Under **Settings → Status detection**, enable or remove Codex and Claude Code hooks separately. Register only from a stable installation path. Review the new entries with `/hooks` in Codex and check Claude Code in a new session. [Setup, limits and removal](docs/status-events.md). The terminal detector works without hooks and can be disabled independently.

## Get started

1. Download the artifact for Windows x64 or Apple Silicon (`osx-arm64`) from the latest successful [desktop build](https://github.com/xuejiaW/wezterm-agent-monitor/actions/workflows/build.yml). Sign in to GitHub and extract both ZIP layers.
2. Configure the [Lua bridge](wezterm/README.md) in your existing WezTerm Agent Deck setup. Tab titles and agent states stay on your computer.
3. Start `WezTermAgentMonitor.exe` or `WezTermAgentMonitor.app`. Mac builds require Apple Silicon and macOS 15 or later. Mac builds are ad hoc signed and have no Apple notarization.

For click navigation, replace `bridge.lua` and reload every WezTerm instance. Older bridges still display status. Quit the old app before starting the new one.

## Build with .NET 10 SDK

Run `dotnet run --project tests/CoverageTests.csproj -c Release` to test window visibility, status snapshots, settings and click navigation.

On Windows, run the following command from the repository root.

```powershell
dotnet publish WezTermAgentMonitor.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist
```

On macOS, run `./macos/build.sh` to install the app in `~/Applications`.

## License

[MIT + NO CLAUDE (MITNC-1.0)](LICENSE) is a source-available license.
It excludes Anthropic and the other parties defined in Section 2.
Independent users may choose their own tools for non-Anthropic purposes,
subject to the terms in Section 2(c).
