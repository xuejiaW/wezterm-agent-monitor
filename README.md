# WezTerm Agent Monitor

See which AI agents in WezTerm need your input while you work in another app.
A floating bar appears when WezTerm is covered or minimized and hides
when the terminal is visible again.

[中文说明](docs/中文说明.md) · [License](LICENSE)

Independent desktop companion for [WezTerm](https://wezterm.org/) and
[WezTerm Agent Deck](https://github.com/Eric162/wezterm-agent-deck)
on Windows and macOS.

## Reading the bar

| Color | Tab status |
| --- | --- |
| Green | Working |
| Blue | Idle |
| Yellow | Waiting for input |
| Gray | Last update expired |

Drag the bar to move it. The app remembers its position. Use the system
tray on Windows or the menu bar on macOS to reset it to the top left.

## Get started

1. Download the artifact for Windows x64, Apple Silicon (`osx-arm64`) or Intel Mac (`osx-x64`) from the latest successful [desktop build](https://github.com/xuejiaW/wezterm-agent-monitor/actions/workflows/build.yml). Sign in to GitHub and extract both ZIP layers.
2. Configure the [Lua bridge](wezterm/README.md) in your existing WezTerm Agent Deck setup. Tab titles and agent states stay on your computer.
3. Start `WezTermAgentMonitor.exe` or `WezTermAgentMonitor.app`. macOS 15 or later is required. Mac builds are ad hoc signed and have no Apple notarization. The interface is in Chinese.

Existing bridges keep working because the app still uses the original `WezTermStatusFloat` data directory. Quit the old app before starting the new one.

## Build with .NET 10 SDK

Run `dotnet run --project tests/CoverageTests.csproj -c Release` to test window visibility and status snapshots.

On Windows, run the following command from the repository root.

```powershell
dotnet publish WezTermAgentMonitor.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist
```

On macOS, run `./macos/build.sh` to install the app in `~/Applications`. Pass `osx-arm64` or `osx-x64` to select an architecture explicitly.

## License

[MIT + NO CLAUDE (MITNC-1.0)](LICENSE) is a source-available license.
It excludes Anthropic and the other parties defined in Section 2.
Independent users may choose their own tools for non-Anthropic purposes,
subject to the terms in Section 2(c).
