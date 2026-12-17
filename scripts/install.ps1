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
# a release zip ships the server prebuilt in mcp\bin; a source checkout builds it
$prebuilt = Join-Path $repo 'mcp\bin\ssis-agent-kit-mcp.exe'
$fromSource = -not (Test-Path $prebuilt)
$exe = if ($fromSource) { Join-Path $repo 'mcp\SsisKit.Mcp\bin\Release\net48\ssis-agent-kit-mcp.exe' } else { $prebuilt }
$server = 'ssis-agent-kit'          # MCP server name in client configs
$legacy = @('ssis-kit')             # former names, removed on install and uninstall
$name = 'ssis-agent-kit'            # skill name
$legacySkills = @('ssis-authoring') # former skill names: their links to a copy of this kit are removed on install and uninstall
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
    foreach ($old in $legacySkills) {   # a junction under a former name that points at a copy of this kit (any SKILL.md name)
      $ol = Join-Path $home_ "skills\$old"; $oi = Get-Item $ol -ErrorAction SilentlyContinue
      if ($oi -and $oi.LinkType -eq 'Junction') {
        $ot = ([string]$oi.Target) -replace '\\$', ''
        if (-not (Test-Path $ot) -or (Test-Path (Join-Path $ot 'lib\SsisKit.cs'))) { cmd /c rmdir "$ol" | Out-Null; Say 'skill' "removed the former link $ol" }
      }
    }
    $link = Join-Path $home_ "skills\$name"
    $item = Get-Item $link -ErrorAction SilentlyContinue
    if ($Uninstall) {
      if ($item -and $item.LinkType -eq 'Junction' -and ($item.Target -replace '\\$', '') -eq $repo) { cmd /c rmdir "$link" | Out-Null; Say 'skill' "removed $link" }   # rmdir removes the link only
      continue
    }
    if ($item) {
      $target = if ($item.LinkType -eq 'Junction') { ([string]$item.Target) -replace '\\$', '' } else { $null }
      if ($target -eq $repo) { Say 'skill' "already linked: $link"; continue }
      # a link to another copy of this kit (an older release, or a moved checkout) is replaced
      $ours = $target -and (-not (Test-Path $target) -or (Select-String -Path (Join-Path $target 'SKILL.md') -Pattern "^name: $name\s*$" -Quiet -ErrorAction SilentlyContinue))
      if (-not $ours) { Say 'skill' "SKIPPED: $link exists and is not a link to this kit - remove it yourself to install"; continue }
      cmd /c rmdir "$link" | Out-Null; Say 'skill' "replaced the link to $target"
    }
    New-Item -ItemType Directory -Force (Split-Path $link) | Out-Null
    New-Item -ItemType Junction -Path $link -Target $repo | Out-Null
    Say 'skill' "linked $link -> $repo"
  }
}

# ---------------------------------------------------------------- MCP server: build and register
if (-not $NoMcp) {
  if (-not $Uninstall -and -not $fromSource -and $Rebuild) { Say 'mcp' 'prebuilt server from the release - -Rebuild applies to a source checkout only' }
  if (-not $Uninstall -and $fromSource -and ($Rebuild -or -not (Test-Path $exe))) {
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'dotnet SDK not found - install it to build the MCP server, or run with -NoMcp' }
    Say 'mcp' 'building the server (dotnet build -c Release)...'
    & dotnet build (Join-Path $repo 'mcp\SsisKit.Mcp') -c Release -nologo -v q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'MCP build failed - if a client is running the server, close that session (the exe is locked) and retry' }
  }
  $jsonExe = $exe.Replace('\', '\\')
  # Each install replaces the server's entry, so the registration always points at this copy (a new release lives in a new
  # folder; the previous one may still be running in an open session, which keeps its old exe until the session ends).
  # Entries under former names are removed too.
  $remove = @($server) + $legacy

  # Claude Code (its CLI writes to stderr when the server is missing; with ErrorActionPreference=Stop PowerShell 5.1 would abort on that).
  # The claude CLI is often installed but not on PATH (native installer, npm): look in its usual folders too.
  $claude = Get-Command claude -CommandType Application -ErrorAction SilentlyContinue | Where-Object { $_.Extension -in '.exe', '.cmd', '.bat' } |
    Select-Object -First 1 -ExpandProperty Source   # not claude.ps1 (execution policy) or an extensionless shell shim
  if (-not $claude) {
    $claude = @("$HOME\.local\bin\claude.exe", "$env:APPDATA\npm\claude.cmd", "$HOME\.claude\local\claude.exe") |
      Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
  }
  $claudeAdd = "claude mcp add --scope user $server -- `"$exe`""
  if (-not $claude -and (Test-Path "$HOME\.claude")) {
    if ($Uninstall) { Say 'claude' "claude CLI not found - if Claude Code has the MCP server, run: claude mcp remove --scope user $server" }
    else { Say 'claude' "claude CLI not found - to register the MCP server with Claude Code, run: $claudeAdd" }
  }
  if ($claude) {
    $ErrorActionPreference = 'Continue'
    foreach ($n in $remove) {
      $LASTEXITCODE = 1; & $claude mcp get $n 2>&1 | Out-Null   # reset: a claude that fails to start leaves the last exit code
      if ($LASTEXITCODE -eq 0) { $LASTEXITCODE = 1; & $claude mcp remove -s user $n 2>&1 | Out-Null; if ($LASTEXITCODE -eq 0 -and ($Uninstall -or $n -ne $server)) { Say 'claude' "MCP '$n' removed" } }
    }
    if (-not $Uninstall) {
      $LASTEXITCODE = 1; & $claude mcp add-json -s user $server ('{"type":"stdio","command":"' + $jsonExe + '"}').Replace('"', '\"') 2>&1 | Out-Null
      if ($LASTEXITCODE -eq 0) { Say 'claude' "MCP registered (user scope): $exe" } else { Say 'claude' "FAILED to register - run: $claudeAdd" }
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
      if ($c -match $block) { $c = ([regex]::Replace($c, $block, '')).TrimEnd() + "`r`n"; if ($Uninstall -or $n -ne $server) { Say 'codex' "MCP '$n' removed from config.toml" } }
    }
    if (-not $Uninstall) { $c = $c.TrimEnd() + "`r`n`r`n[mcp_servers.$server]`r`ncommand = '$exe'`r`ntool_timeout_sec = 600`r`n"; Say 'codex' "MCP registered in config.toml: $exe" }
    if ($c -cne $orig) { $b = Backup $toml; WriteText $toml $c $cfg.Bom; Say 'codex' "backup: $b" }
  }

  # OpenCode
  $oc = @("$HOME\.config\opencode\opencode.jsonc", "$HOME\.config\opencode\opencode.json") | Where-Object { Test-Path $_ } | Select-Object -First 1
  if ($oc) {
    $cfg = ReadText $oc; $c = $cfg.Text; $orig = $c
    foreach ($n in $remove) {
      # remove the entry together with the comma that separates it from its neighbour (before it, or after it if it is first)
      $e = [regex]::Escape($n)
      # (a Regex instance: the static [regex]::Replace has no count argument - a 1 there means IgnoreCase and replaces every match)
      $new = ([regex]('(?s),\s*"' + $e + '"\s*:\s*\{[^{}]*\}')).Replace($c, '', 1)
      if ($new -ceq $c) { $new = ([regex]('(?s)"' + $e + '"\s*:\s*\{[^{}]*\}\s*,?\s*')).Replace($c, '', 1) }
      if ($new -cne $c) { $c = $new; if ($Uninstall -or $n -ne $server) { Say 'opencode' "MCP '$n' removed from $oc" } }
    }
    $entry = '"' + $server + '": { "type": "local", "command": ["' + $jsonExe + '"], "enabled": true, "timeout": 600000 }'
    if (-not $Uninstall) {
      if ($c -match '"mcp"\s*:\s*\{') {
        $sep = if ($c -match '"mcp"\s*:\s*\{\s*\}') { '' } else { ',' }   # no trailing comma in an empty object
        $c = ([regex]'"mcp"\s*:\s*\{').Replace($c, { param($m) $m.Value + "`r`n    $entry$sep" }, 1)   # the first (top-level) "mcp" only
        Say 'opencode' "MCP registered in ${oc}: $exe"
      }
      else { Say 'opencode' "add this under an `"mcp`" object in $oc yourself: $entry" }
    }
    if ($c -cne $orig) { $b = Backup $oc; WriteText $oc $c $cfg.Bom; Say 'opencode' "backup: $b" }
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
