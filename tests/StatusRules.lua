-- Run with wezterm --config-file <absolute path to this file> show-keys
local wezterm = require 'wezterm'
local bridge = dofile(wezterm.config_dir .. '/../wezterm/bridge.lua')
local samples = {
  { 'codex', 'Task', 'Allow command?\nEsc to cancel\n›', 'idle' },
  { 'claude', 'Task', 'Question 1/2\nEnter to select\n❯', 'idle' },
  { 'claude', 'Task', 'Do you want to proceed?\nYes, allow\nEsc to cancel', 'approval' },
  { 'codex', '⠇ Task', '›', 'working' },
  { 'codex', 'Task', 'Waiting for background terminal', 'working' },
  { 'codex', 'Task', 'Would you like to run the following command?\n1. Yes\nEsc to cancel', 'approval' },
  { 'codex', 'Task', 'Question 1/2\nType your own answer\nEnter to select', 'question' },
  { 'codex', 'Task', 'The document says approve.\n›', 'idle' },
  { 'codex', 'Task', 'Would you like to run an example?\nEsc to cancel\na\nb\nc\nd\n›', 'idle' },
  { 'codex', 'Task', 'Review this change and approve if appropriate.', nil },
  { 'claude', 'Task', '✻ Thinking…\n❯', 'working' },
  { 'claude', 'Task', '✻ Waiting for 2 background agents to finish', 'working' },
  { 'claude', 'Task', '❯', 'idle' },
}
for i, sample in ipairs(samples) do
  local actual = bridge.classify(sample[1], sample[2], sample[3])
  assert(actual == sample[4], 'sample ' .. i .. ' returned ' .. tostring(actual))
end
wezterm.log_info('PASS status samples: ' .. #samples)
return {}
