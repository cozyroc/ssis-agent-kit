<#
.SYNOPSIS
  How benchmarks\run.ps1 starts each agent: the command line per provider and the per-process switches that keep Claude Code
  and Codex memory out of an experiment. Dot-sourced by run.ps1; tested by benchmarks\tests\agent-launch.tests.ps1 (no agent
  is started and nothing is paid for). Nothing here edits a global config file, and no memory is deleted.
.NOTES
  Memory switches, checked against the installed CLIs (Claude Code 2.1.337, codex-cli 0.174.0, 2026-12-08):
  - Claude Code: auto memory (reading and writing the memory folder) is off when CLAUDE_CODE_DISABLE_AUTO_MEMORY is truthy -
    the CLI checks it before any setting - or when the setting autoMemoryEnabled is false. Both are given to the agent's process
    only: the environment variable, and a --settings file that sets autoMemoryEnabled false (and the variable again in its env
    block). CLAUDE_CODE_DISABLE_ORG_MEMORY=1 turns off organization memory; CLAUDE_MEMORY_STORES is removed from the agent's
    environment. CLAUDE.md instruction files still load: they are written instructions, not memory the agent keeps.
  - Codex: --disable memories (the same as -c features.memories=false), -c memories.use_memories=false and
    -c memories.generate_memories=false, for that `codex exec` only. `codex --disable memories features list` shows the
    effective state without a model call (the tests use it). AGENTS.md instruction files still load.
  - OpenCode: has no memory feature to switch off; unchanged.
  The agents' session logs are still written (tools\metrics.py reads them). Codex keeps a per-thread memory mode for later
  memory extraction. In codex-cli 0.174.0, generate_memories=false marks new rollouts disabled and extraction selects only
  enabled threads (verified in that version's source, not a live model run). Recheck this behavior when upgrading Codex.
#>

function Q([string[]]$a) { ($a | ForEach-Object { if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ } }) -join ' ' }   # Windows argument quoting

function Get-AgentMemoryEnv([string]$Provider, [bool]$MemoryOff) {
  # environment for the agent's process: name -> value, $null = remove from the agent's environment
  $vars = [ordered]@{}
  if ($MemoryOff -and $Provider -eq 'claude') {
    $vars['CLAUDE_CODE_DISABLE_AUTO_MEMORY'] = '1'
    $vars['CLAUDE_CODE_DISABLE_ORG_MEMORY'] = '1'
    $vars['CLAUDE_MEMORY_STORES'] = $null
  }
  $vars
}

function Get-AgentMemoryArgs([string]$Provider, [bool]$MemoryOff, [string]$ClaudeSettings) {
  # command-line arguments that switch memory off for this one run
  if (-not $MemoryOff) { return @() }
  switch ($Provider) {
    'claude' { if (-not $ClaudeSettings) { throw 'Claude runs without memory need the --settings file (Write-ClaudeMemorySettings)' }
               return @('--settings', $ClaudeSettings) }
    'codex'  { return @('--disable', 'memories', '-c', 'memories.use_memories=false', '-c', 'memories.generate_memories=false') }
    default  { return @() }
  }
}

function Write-ClaudeMemorySettings([string]$Path) {
  # the file for --settings: auto memory off, also through the settings' own env block
  $json = [ordered]@{ autoMemoryEnabled = $false; env = [ordered]@{ CLAUDE_CODE_DISABLE_AUTO_MEMORY = '1' } } | ConvertTo-Json -Depth 3
  [IO.File]::WriteAllText($Path, $json, (New-Object Text.UTF8Encoding($false)))
  $Path
}

function Invoke-WithAgentEnv([System.Collections.IDictionary]$Vars, [scriptblock]$Body) {
  # sets $Vars in this process while $Body runs (a process it starts keeps its own copy), then puts every variable back as it
  # was - also when $Body throws or the run is stopped with Ctrl+C. Only this process's environment changes, never the user's.
  $__saved = @{}
  foreach ($__k in @($Vars.Keys)) { $__saved[$__k] = [Environment]::GetEnvironmentVariable($__k, 'Process') }
  try {
    foreach ($__k in @($Vars.Keys)) { [Environment]::SetEnvironmentVariable($__k, $Vars[$__k], 'Process') }   # $null removes it
    & $Body
  } finally {
    foreach ($__k in @($__saved.Keys)) { [Environment]::SetEnvironmentVariable($__k, $__saved[$__k], 'Process') }
  }
}

function Get-AgentLaunch {
  # what to start for one run: File, Args, Env (for Invoke-WithAgentEnv) and Memory ('off', 'as configured' or 'n/a')
  param([Parameter(Mandatory)]$Run, [Parameter(Mandatory)][string]$Arm, [Parameter(Mandatory)][string]$Dir, [string]$Task, [string]$KitSnap,
        [string]$McpCfg, [string]$McpExe, [string]$LastMessage, [bool]$MemoryOff = $true, [string]$ClaudeSettings)
  $envVars = Get-AgentMemoryEnv $Run.Provider $MemoryOff
  switch ($Run.Provider) {
    'claude' {
      $file = (Get-Command claude.cmd).Source
      $argv = @('-p', '--model', $Run.Model, '--effort', $Run.Effort, '--dangerously-skip-permissions', '--strict-mcp-config', '--mcp-config', $McpCfg,
                '--add-dir', $Task, '--output-format', 'json')
      if ($Arm -eq 'skill') { $argv += @('--add-dir', $KitSnap) }
      $argv += Get-AgentMemoryArgs 'claude' $MemoryOff $ClaudeSettings
    }
    'codex' {
      $file = (Get-Command codex.cmd).Source
      $argv = @('exec', '-m', $Run.Model, '-c', "model_reasoning_effort='$($Run.Effort)'", '--dangerously-bypass-approvals-and-sandbox', '--skip-git-repo-check', '-C', $Dir,
                '-o', $LastMessage)
      if ($Arm -eq 'mcp') {
        if (-not $McpExe -or $McpExe.Contains("'")) { throw 'McpExe is required and must not contain a single quote' }
        $argv += @('-c', "mcp_servers.ssis-agent-kit.command='$McpExe'", '-c', 'mcp_servers.ssis-agent-kit.args=[]', '-c', 'mcp_servers.ssis-agent-kit.enabled=true')
      }
      else { $argv += @('-c', 'mcp_servers.ssis-agent-kit.enabled=false') }
      $argv += Get-AgentMemoryArgs 'codex' $MemoryOff
      $argv += '-'   # prompt from stdin
    }
    'opencode' {
      # model as provider/model (e.g. opencode-go/glm-5.4); effort 'default' = no --variant. The ssis-agent-kit MCP server
      # from the global config is switched on only for the mcp arm; --pure skips external plugins.
      $argv = @('run', '-m', $Run.Model, '--pure', '--dangerously-skip-permissions', '--format', 'json', '--dir', $Dir)
      if ($Run.Effort -ne 'default') { $argv += @('--variant', $Run.Effort) }
      $envVars['OPENCODE_CONFIG_CONTENT'] = (@{ mcp = @{ 'ssis-agent-kit' = @{ type = 'local'; command = @($McpExe); enabled = ($Arm -eq 'mcp') } } } | ConvertTo-Json -Depth 5 -Compress)
      $file = (Get-Command opencode-cli.exe, opencode.cmd, opencode.exe -ErrorAction SilentlyContinue | Select-Object -First 1).Source
      if (-not $file) { $file = Join-Path $env:LOCALAPPDATA 'OpenCode\opencode-cli.exe' }
    }
    default { throw "Unknown provider $($Run.Provider) (claude, codex or opencode)" }
  }
  $memory = if ($Run.Provider -notin 'claude', 'codex') { 'n/a' } elseif ($MemoryOff) { 'off' } else { 'as configured' }
  [pscustomobject]@{ File = $file; Args = $argv; Env = $envVars; Memory = $memory }
}
