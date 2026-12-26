# WezTerm Status Float

See which WezTerm tabs need your input while you work in another app.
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

## Project status

The desktop app uses .NET 10 and Avalonia. A Lua bridge writes tab status
to local files while the app is running.

This repository currently contains project documentation only. Source code
and installation packages are not yet available here.
