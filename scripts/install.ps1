<#
.SYNOPSIS
  Installs SSIS Agent Kit: builds the MCP server, registers the skill and the server with the agent tools it finds on this
  machine, prints the settings for any other agent, then runs the doctor. Safe to run again; -Uninstall reverses it.
.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File scripts\install.ps1
  powershell -NoProfile -ExecutionPolicy Bypass -File scripts\install.ps1 -NoMcp          # skill only
  powershell -NoProfile -ExecutionPolicy Bypass -File scripts\install.ps1 -Uninstall
.NOTES
  The kit works with any agent: the MCP server with any MCP client (stdio), the skill with any agent that reads SKILL.md
  skills or can be told to read a file. For convenience this script registers both where it knows the config format:
  Claude Code (~/.claude/skills, `claude mcp`), Codex (~/.codex/skills, ~/.codex/config.toml),
  OpenCode (~/.config/opencode/opencode.json[c]; it also reads ~/.claude/skills). Config files are backed up before editing.
  Registrations under the kit's former name (ssis-kit) are removed.
#>
param([switch]$Uninstall, [switch]$NoSkill, [switch]$NoMcp, [switch]$NoDoctor, [switch]$Rebuild)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$exe = Join-Path $repo 'mcp\SsisKit.Mcp\bin\Release\net48\ssis-agent-kit-mcp.exe'
$server = 'ssis-agent-kit'          # MCP server name in client configs
$legacy = @('ssis-kit')             # former names, removed on install and uninstall
$name = 'ssis-authoring'            # skill name
function Say($what, $text) { Write-Host ("{0,-10} {1}" -f $what, $text) }
# Config files are UTF-8 (often without a BOM). PowerShell 5.1's Get-Content/Set-Content would misread and re-encode them,
# so read and write the bytes explicitly and keep whether the file had a BOM.
function ReadText($file) { $b = [IO.File]::ReadAllBytes($file); $bom = $b.Length -ge 3 -and $b[0] -eq 0xEF -and $b[1] -eq 0xBB -and $b[2] -eq 0xBF
  @{ Text = (New-Object Text.UTF8Encoding($false)).GetString($b, [int]$bom * 3, $b.Length - [int]$bom * 3); Bom = $bom } }
function WriteText($file, $text, $bom) { [IO.File]::WriteAllText($file, $text, (New-Object Text.UTF8Encoding($bom))) }
function Backup($file) { $b = "$file.bak-ssisagentkit"; if (-not (Test-Path $b)) { Copy-Item $file $b }; $b }

# ---------------------------------------------------------------- skill: a junction per agent home
if (-not $NoSkill) {
  foreach ($home_ in @("$HOME\.claude", "$HOME\.codex")) {
    if (-not (Test-Path $home_)) { continue }
    $link = Join-Path $home_ "skills\$name"
    $item = Get-Item $link -ErrorAction SilentlyContinue
    if ($Uninstall) {
      if ($item -and $item.LinkType -eq 'Junction' -and ($item.Target -replace '\\$', '') -eq $repo) { cmd /c rmdir "$link" | Out-Null; Say 'skill' "removed $link" }   # rmdir removes the link only
      continue
    }
    if ($item) {
      if ($item.LinkType -eq 'Junction' -and ($item.Target -replace '\\$', '') -eq $repo) { Say 'skill' "already linked: $link" }
      else { Say 'skill' "SKIPPED: $link exists and is not a link to this repo - remove it yourself to install" }
      continue
    }
    New-Item -ItemType Directory -Force (Split-Path $link) | Out-Null
    New-Item -ItemType Junction -Path $link -Target $repo | Out-Null
    Say 'skill' "linked $link -> $repo"
  }
}

# ---------------------------------------------------------------- MCP server: build and register
if (-not $NoMcp) {
  if (-not $Uninstall -and ($Rebuild -or -not (Test-Path $exe))) {
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'dotnet SDK not found - install it to build the MCP server, or run with -NoMcp' }
    Say 'mcp' 'building the server (dotnet build -c Release)...'
    & dotnet build (Join-Path $repo 'mcp\SsisKit.Mcp') -c Release -nologo -v q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'MCP build failed - if a client is running the server, close that session (the exe is locked) and retry' }
  }
  $jsonExe = $exe.Replace('\', '\\')
  $remove = if ($Uninstall) { @($server) + $legacy } else { $legacy }

  # Claude Code (its CLI writes to stderr when the server is missing; with ErrorActionPreference=Stop PowerShell 5.1 would abort on that)
  if (Get-Command claude -ErrorAction SilentlyContinue) {
    $ErrorActionPreference = 'Continue'
    foreach ($n in $remove) { & claude mcp get $n 2>&1 | Out-Null; if ($LASTEXITCODE -eq 0) { & claude mcp remove -s user $n 2>&1 | Out-Null; Say 'claude' "MCP '$n' removed" } }
    if (-not $Uninstall) {
      & claude mcp get $server 2>&1 | Out-Null
      if ($LASTEXITCODE -eq 0) { Say 'claude' "MCP already registered (claude mcp get $server)" }
      else {
        & claude mcp add-json -s user $server ('{"type":"stdio","command":"' + $jsonExe + '"}').Replace('"', '\"') 2>&1 | Out-Null
        if ($LASTEXITCODE -eq 0) { Say 'claude' 'MCP registered (user scope)' } else { Say 'claude' "FAILED to register - run: claude mcp add-json -s user $server ..." }
      }
    }
    $ErrorActionPreference = 'Stop'
  }

  # Codex
  $toml = "$HOME\.codex\config.toml"
  if (Test-Path $toml) {
    $cfg = ReadText $toml; $c = $cfg.Text; $orig = $c
    foreach ($n in $remove) {
      # the server's table and all its subtables ([mcp_servers.<n>.env], [mcp_servers.<n>.tools.x], ...)
      $e = [regex]::Escape($n)
      $block = '(?ms)^\[mcp_servers\.' + $e + '(?:\.[^\]\r\n]+)?\][^\r\n]*\r?\n.*?(?=^\[(?!mcp_servers\.' + $e + '[\].])|\z)'
      if ($c -match $block) { $c = ([regex]::Replace($c, $block, '')).TrimEnd() + "`r`n"; Say 'codex' "MCP '$n' removed from config.toml" }
    }
    if (-not $Uninstall) {
      if ($c -match ('(?m)^\[mcp_servers\.' + [regex]::Escape($server) + '\]')) { Say 'codex' 'MCP already in config.toml' }
      else { $c = $c.TrimEnd() + "`r`n`r`n[mcp_servers.$server]`r`ncommand = '$exe'`r`ntool_timeout_sec = 600`r`n"; Say 'codex' 'MCP added to config.toml' }
    }
    if ($c -ne $orig) { $b = Backup $toml; WriteText $toml $c $cfg.Bom; Say 'codex' "backup: $b" }
  }

  # OpenCode
  $oc = @("$HOME\.config\opencode\opencode.jsonc", "$HOME\.config\opencode\opencode.json") | Where-Object { Test-Path $_ } | Select-Object -First 1
  if ($oc) {
    $cfg = ReadText $oc; $c = $cfg.Text; $orig = $c
    foreach ($n in $remove) {
      # remove the entry together with the comma that separates it from its neighbour (before it, or after it if it is first)
      $e = [regex]::Escape($n)
      $new = [regex]::Replace($c, '(?s),\s*"' + $e + '"\s*:\s*\{[^{}]*\}', '', 1)
      if ($new -eq $c) { $new = [regex]::Replace($c, '(?s)"' + $e + '"\s*:\s*\{[^{}]*\}\s*,?\s*', '', 1) }
      if ($new -ne $c) { $c = $new; Say 'opencode' "MCP '$n' removed from $oc" }
    }
    $entry = '"' + $server + '": { "type": "local", "command": ["' + $jsonExe + '"], "enabled": true, "timeout": 600000 }'
    if (-not $Uninstall) {
      if ($c -match ('"' + [regex]::Escape($server) + '"\s*:')) { Say 'opencode' "MCP already in $oc" }
      elseif ($c -match '"mcp"\s*:\s*\{') {
        $sep = if ($c -match '"mcp"\s*:\s*\{\s*\}') { '' } else { ',' }   # no trailing comma in an empty object
        $c = [regex]::Replace($c, '"mcp"\s*:\s*\{', { param($m) $m.Value + "`r`n    $entry$sep" }, 1)
        Say 'opencode' "MCP added to $oc"
      }
      else { Say 'opencode' "add this under an `"mcp`" object in $oc yourself: $entry" }
    }
    if ($c -ne $orig) { $b = Backup $oc; WriteText $oc $c $cfg.Bom; Say 'opencode' "backup: $b" }
  }
}

if ($Uninstall) { Say 'done' 'uninstalled (the repo and the built server stay where they are)'; exit 0 }

# ---------------------------------------------------------------- any other agent
Write-Host ''
Write-Host 'Other agents:'
if (-not $NoMcp) {
  Write-Host "  MCP (stdio) - add to your client's MCP config (most use this 'mcpServers' shape; VS Code uses 'servers'):"
  Write-Host ('    "' + $server + '": { "type": "stdio", "command": "' + $jsonExe + '" }')
  Write-Host '    Allow long tool calls (builds and package runs can take minutes): a tool timeout of 600 s or more.'
}
if (-not $NoSkill) {
  Write-Host "  Skill - agents that read SKILL.md skills: link or copy $repo into their skills folder as '$name'."
  Write-Host "          Any other agent: tell it (e.g. in AGENTS.md) to read $repo\SKILL.md before SSIS work."
}
if (-not $NoDoctor) { Write-Host ''; & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'doctor.ps1') }
