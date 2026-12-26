# WezTerm Agent Deck bridge / 连接 WezTerm

Copy `bridge.lua` beside your WezTerm configuration file. Add this code after configuring [WezTerm Agent Deck](https://github.com/Eric162/wezterm-agent-deck). Use your existing plugin variable in place of `agent_deck`.

将 `bridge.lua` 放到 WezTerm 配置文件所在目录。在 Agent Deck 初始化后加入以下代码，`agent_deck` 对应现有插件变量。

```lua
local monitor = dofile(wezterm.config_dir .. '/bridge.lua')
local function status_for_pane(_, state)
  return state.status or 'inactive'
end

if wezterm.target_triple:find('apple-darwin', 1, true) then
  monitor.start(agent_deck, nil, status_for_pane, agent_deck.get_status_color)
else
  wezterm.on('update-status', function(window)
    monitor.publish(window, agent_deck, status_for_pane, agent_deck.get_status_color)
  end)
end
```

If you already have an `update-status` handler, put the Windows publish call inside it. On macOS, the timer keeps polling minimized windows. Avoid loading the bridge twice. To customize status detection, replace `status_for_pane` and supply a pane refresh function in place of `nil`.

已有 `update-status` 回调时，将 Windows 的发布调用放在该回调内即可。macOS 使用定时器，最小化后也会更新。请勿重复加载桥接。若已有自定义状态逻辑，可将 `status_for_pane` 换成自己的判断函数，并将 `nil` 换成刷新单个窗格状态的函数。

When upgrading, replace `bridge.lua` and reload the configuration in every WezTerm instance. Each instance uses its process ID as `publisher_id` and writes `window-<publisher_id>-<window_id>.json`. The monitor also reads older snapshots without `publisher_id`.

升级时请替换 `bridge.lua`，并在每个 WezTerm 实例中重新加载配置。每个实例用自己的进程 ID 作为 `publisher_id`，写入 `window-<publisher_id>-<window_id>.json`。监视器也能读取没有 `publisher_id` 的旧版快照。

The bridge also reports the workspace, agent type when available and the focused pane ID for activity tracking. Only the currently focused window reports a viewed pane.

桥接还会提供工作区、可用的智能体类型及当前聚焦的分屏 ID，供计时和未读状态判断使用。只有获得焦点的窗口会报告已查看的分屏。

Navigation requires the updated bridge. The monitor sends a short-lived `activate-<publisher_id>.json` request in the same directory. The bridge checks the session and live window/tab/pane IDs before switching workspaces. No CLI process is started. Old snapshots are display-only.

点击跳转需要新版桥接。监视器在同一目录临时写入 `activate-<publisher_id>.json`，桥接核对会话及窗口、标签、分屏 ID 后才会切换工作区。跳转不会启动新终端。旧版快照仅供显示。

启动监视器后，检查本地 `WezTermStatusFloat` 数据目录中的 `listener.txt` 和 `window-*.json`。关闭监视器几秒后桥接会停止写入。快照包含标签标题和各窗格状态，请勿上传。
