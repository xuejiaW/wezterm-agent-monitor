local wezterm = require 'wezterm'
local M = {}

local is_macos = wezterm.target_triple:find('apple-darwin', 1, true) ~= nil
local data_root = is_macos and (wezterm.home_dir .. '/Library/Application Support')
  or (os.getenv('LOCALAPPDATA') or wezterm.home_dir)
local directory = data_root .. '/WezTermStatusFloat/'
-- Window IDs are local to a WezTerm instance. All instances share the listener.
local publisher_id = tostring(wezterm.procinfo.pid())
-- IDs can be reused after process restart. Reject requests from a previous bridge session.
local session_id = string.format('%d-%d-%d', os.time(), math.random(1, 1000000000), math.random(1, 1000000000))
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

-- Never infer that the user saw a pane merely because its tab is active.
local function viewed_pane(window)
  if window:get_workspace() ~= wezterm.mux.get_active_workspace() then return end
  local gui = window:gui_window()
  if gui and gui:is_focused() then return window:active_tab():active_pane():pane_id() end
end

-- Keep terminal output inside WezTerm. Only an allowlisted classification leaves
-- this process. The caller's status and color remain available as the fallback.
function M.classify(agent, title, text)
  local lines = {}
  for line in text:gmatch('[^\r\n]+') do
    local trimmed = line:lower():gsub('^\x1b%[[%d;]*m', ''):gsub('\194\160', ' '):match('^%s*(.-)%s*$')
    if trimmed ~= '' then lines[#lines + 1] = trimmed end
  end
  local recent = table.concat(lines, '\n', math.max(1, #lines - 9))
  local footer = table.concat(lines, '\n', math.max(1, #lines - 3))
  -- A new empty prompt supersedes dialog text left just above it.
  local prompt = lines[#lines] == '›' or lines[#lines] == '❯'
  local choice = footer:find('esc to cancel', 1, true) or footer:find('esc to deny', 1, true)
      or footer:find('enter to select', 1, true) or footer:find('enter to confirm', 1, true)
  local approve = recent:find('would you like to run', 1, true) or recent:find('allow command?', 1, true)
      or recent:find('yes, and don', 1, true) or recent:find('yes, allow', 1, true)
      or recent:find('do you want to proceed?', 1, true)
  if prompt then choice = nil end
  if choice and approve then return 'approval' end
  if choice and (recent:find('type your own answer', 1, true) or recent:find('question %d+/%d+')
      or recent:find('enter to submit answer', 1, true)) then return 'question' end
  if agent == 'codex' and title:match('^%s*\226[\160-\163][\128-\191]%s') then return 'working' end
  if agent == 'claude' then
    for _, glyph in ipairs({ '·', '✢', '✳', '✶', '✻', '✽', '❋' }) do
      for i = math.max(1, #lines - 5), #lines do
        local line = lines[i]
        if line:sub(1, #glyph) == glyph and (line:find('…', 1, true)
            or line:find('waiting for %d+ background agents? to finish')) then return 'working' end
      end
    end
  end
  if footer:find('esc to interrupt', 1, true) or footer:find('waiting for background terminal', 1, true)
      or footer:find('%d+%s+tasks?%s*%([^%)]-in progress') then return 'working' end
  if prompt then return 'idle' end
end

local function pane_signal(pane, agent)
  if agent ~= 'codex' and agent ~= 'claude' then return nil end
  return M.classify(agent, pane:get_title() or '', pane:get_lines_as_text(12) or '')
end

local function publish_window(window, now, listener, agent_deck, effective_status, status_color, refresh)
  local window_id = window:window_id()
  if last_write[window_id] == now then return end
  local ok, viewed = pcall(viewed_pane, window)
  local tabs = {}
  for index, tab in ipairs(window:tabs()) do
    local title = tab:get_title()
    local title_pane_id
    if not title or title == '' then
      local active = tab:active_pane()
      title = active and active:get_title() or ''
      title_pane_id = active and active:pane_id() or nil
    end
    local panes = {}
    for _, pane in ipairs(tab:panes()) do
      local pane_id = pane:pane_id()
      if refresh then refresh(pane) end
      local state = agent_deck.get_agent_state(pane_id)
      if state then
        local status = effective_status(pane_id, state)
        local detected, signal = pcall(pane_signal, pane, state.agent_type)
        table.insert(panes, { pane_id = pane_id, agent_type = state.agent_type,
          signal = detected and signal or nil,
          status = status, color = status_color(status) })
      end
    end
    if #panes == 0 then table.insert(panes, { status = 'inactive', color = status_color('inactive') }) end
    table.insert(tabs, { tab_id = tab:tab_id(), index = index, title = title, title_pane_id = title_pane_id, panes = panes })
  end

  local payload = wezterm.json_encode({
    listener_id = listener,
    publisher_id = publisher_id,
    session_id = session_id,
    window_id = window_id,
    workspace = window:get_workspace(),
    viewed_pane_id = ok and viewed or nil,
    updated_at = now,
    tabs = tabs,
  })
  local path = directory .. window_prefix .. tostring(window_id) .. '.json'
  if write_snapshot(path, payload, listener) then last_write[window_id] = now end
end

local request_path = directory .. 'activate-' .. publisher_id .. '.json'
local pending, last_id

local function read_request()
  local file = io.open(request_path, 'rb')
  if not file then return end
  local contents = file:read(4096)
  file:close()
  local ok, r = pcall(wezterm.json_parse, contents)
  if ok and type(r) == 'table' and type(r.id) == 'string' and #r.id == 32
      and r.id:match('^%x+$') and r.publisher_id == publisher_id then
    return r
  end
end

local function resolve(r)
  local ok, window = pcall(wezterm.mux.get_window, r.window_id)
  if not ok or not window then return nil, 'window' end
  for _, tab in ipairs(window:tabs()) do
    if tab:tab_id() == r.tab_id then
      if r.pane_id == -1 then return window, tab end
      for _, pane in ipairs(tab:panes()) do
        if pane:pane_id() == r.pane_id then return window, tab, pane end
      end
      return nil, 'pane'
    end
  end
  return nil, 'tab'
end

-- Workspace changes and OS focus are asynchronous. Resolve the entire target again
-- on each pass and never fall back to the current window, title or tab index.
local function advance(r, reply)
  local window, tab, pane = resolve(r)
  if not window then return tab end
  local workspace = window:get_workspace()
  if not r.started then
    r.started = true
    if wezterm.mux.get_active_workspace() ~= workspace then
      wezterm.mux.set_active_workspace(workspace)
      return
    end
  end
  if wezterm.mux.get_active_workspace() ~= workspace then return 'focus' end
  local ready, gui = pcall(window.gui_window, window)
  if not ready or not gui or gui:window_id() ~= r.window_id then return end
  if not r.focus_checks then
    tab:activate()
    if pane then pane:activate() end
    if is_macos then
      local marker = io.open(reply .. '.ready', 'wb')
      if marker then marker:close() end
    end
    gui:focus()
    r.focus_checks = 0
    return
  end
  if gui:is_focused() and window:active_tab():tab_id() == r.tab_id
      and (not pane or tab:active_pane():pane_id() == r.pane_id) then
    return 'ok'
  end
  r.focus_checks = r.focus_checks + 1
  -- A minimized Windows window may not accept focus until restored. On macOS
  -- allow the monitor time to activate the application before retrying focus.
  if r.focus_checks == 2 and not gui:is_focused() then
    if not is_macos then gui:restore() end
    gui:focus()
  end
end

local function poll(listener, now)
  local request = read_request()
  if not request or request.listener_id ~= listener then pending = nil; return end
  if request.id ~= last_id then
    last_id = request.id
    pending = { id = request.id, window_id = request.window_id, tab_id = request.tab_id,
      pane_id = request.pane_id, session_id = request.session_id, expires = request.expires, attempts = 0 }
  end
  if not pending then return end
  local reply = directory .. 'result-' .. pending.id
  local result
  if pending.session_id ~= session_id or type(pending.expires) ~= 'number'
      or pending.expires <= now or pending.expires > now + 3 then
    result = 'stale'
  else
    pending.attempts = pending.attempts + 1
    local ok, status = pcall(advance, pending, reply)
    result = status
    if not ok or (not result and pending.attempts >= 15) then result = 'focus' end
  end
  if result then
    pending = nil
    local file = io.open(reply .. '.tmp', 'wb')
    if file then
      file:write(result)
      file:close()
      os.rename(reply .. '.tmp', reply)
    end
  end
end

local running = false
local function start_timer(agent_deck, effective_status, status_color, refresh)
  if running then return end
  running = true
  local last_publish
  local function tick()
    local now = os.time()
    local listener = active_listener(now)
    wezterm.time.call_after(listener and 0.1 or 1, tick)
    if not listener then return end
    poll(listener, now)
    if last_publish == now then return end
    last_publish = now
    for _, window in ipairs(wezterm.mux.all_windows()) do
      publish_window(window, now, listener, agent_deck, effective_status, status_color, refresh)
    end
  end
  wezterm.time.call_after(0.1, tick)
end

function M.publish(window, agent_deck, effective_status, status_color)
  -- Existing Windows update-status integrations also need snapshots for hidden workspaces.
  start_timer(agent_deck, effective_status, status_color)
  local now = os.time()
  local listener = active_listener(now)
  if listener then
    publish_window(window:mux_window(), now, listener, agent_deck, effective_status, status_color)
  end
end

function M.start(agent_deck, refresh_override, effective_status, status_color)
  local function refresh(pane)
    agent_deck.update_pane(pane)
    if refresh_override then refresh_override(pane) end
  end
  start_timer(agent_deck, effective_status, status_color, refresh)
end

return M
