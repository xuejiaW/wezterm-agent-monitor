local wezterm = require 'wezterm'
local M = {}

local is_macos = wezterm.target_triple:find('apple-darwin', 1, true) ~= nil
local data_root = is_macos and (wezterm.home_dir .. '/Library/Application Support')
  or (os.getenv('LOCALAPPDATA') or wezterm.home_dir)
local directory = data_root .. '/WezTermStatusFloat/'
-- Window IDs are local to a WezTerm instance. All instances share the listener.
local publisher_id = tostring(wezterm.procinfo.pid())
local window_prefix = 'window-' .. publisher_id .. '-'
local last_check = 0
local listener_id = nil
local last_write = {}

-- The app refreshes this marker while it is running. When it stops, the
-- existing WezTerm configuration stops writing snapshots automatically.
local function active_listener(now)
  if now ~= last_check then
    last_check = now
    local file = io.open(directory .. 'listener.txt', 'rb')
    local contents = file and file:read('*a') or ''
    if file then file:close() end
    local updated, id = contents:match('(%d+)%s+(%w+)')
    updated = tonumber(updated)
    listener_id = updated and now - updated <= 8 and now - updated >= -5 and id or nil
  end
  return listener_id
end

local function write_snapshot(path, payload, listener)
  -- On macOS, replace the snapshot atomically so the reader never sees partial JSON.
  local write_path = is_macos and (path .. '.' .. listener .. '.tmp') or path
  local file = io.open(write_path, 'wb')
  if not file then return false end
  local written = file:write(payload)
  local closed = file:close()
  if not is_macos then return written and closed end
  if written and closed and os.rename(write_path, path) then return true end
  os.remove(write_path)
  return false
end

local function publish_window(window, now, listener, agent_deck, effective_status, status_color, refresh)
  local window_id = window:window_id()
  if last_write[window_id] == now then return end
  local tabs = {}
  for index, tab in ipairs(window:tabs()) do
    local title = tab:get_title()
    if not title or title == '' then
      local active = tab:active_pane()
      title = active and active:get_title() or ''
    end
    local panes = {}
    for _, pane in ipairs(tab:panes()) do
      local pane_id = pane:pane_id()
      if refresh then refresh(pane) end
      local state = agent_deck.get_agent_state(pane_id)
      if state then
        local status = effective_status(pane_id, state)
        table.insert(panes, { status = status, color = status_color(status) })
      end
    end
    if #panes == 0 then table.insert(panes, { status = 'inactive', color = status_color('inactive') }) end
    table.insert(tabs, { index = index, title = title, panes = panes })
  end

  local payload = wezterm.json_encode({
    listener_id = listener,
    publisher_id = publisher_id,
    window_id = window_id,
    updated_at = now,
    tabs = tabs,
  })
  local path = directory .. window_prefix .. tostring(window_id) .. '.json'
  if write_snapshot(path, payload, listener) then last_write[window_id] = now end
end

function M.publish(window, agent_deck, effective_status, status_color)
  local now = os.time()
  local listener = active_listener(now)
  if listener then
    publish_window(window:mux_window(), now, listener, agent_deck, effective_status, status_color)
  end
end

function M.start(agent_deck, refresh_override, effective_status, status_color)
  -- A minimized macOS window stops receiving update-status. Poll its mux panes
  -- with Agent Deck's own update function while the bar is running.
  local function refresh(pane)
    agent_deck.update_pane(pane)
    if refresh_override then refresh_override(pane) end
  end
  local function tick()
    wezterm.time.call_after(1, tick)
    local now = os.time()
    local listener = active_listener(now)
    if not listener then return end
    for _, window in ipairs(wezterm.mux.all_windows()) do
      publish_window(window, now, listener, agent_deck, effective_status, status_color, refresh)
    end
  end
  wezterm.time.call_after(1, tick)
end

return M
