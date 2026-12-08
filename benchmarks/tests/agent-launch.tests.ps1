<#
.SYNOPSIS
  Tests for benchmarks\tools\agent-launch.ps1: agent memory is off for Claude Code and Codex runs, only in the agent's process,
  and everything is put back afterwards. Starts no agent and calls no model: fake claude.cmd / codex.cmd record what they were
  given, and the installed codex (if any) is asked for its effective feature flags only.
.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File benchmarks\tests\agent-launch.tests.ps1
  Prints PASS/FAIL per check and ALL OK; exit code 1 if anything failed.
#>
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '..\tools\agent-launch.ps1')
$script:ok = $true
function Check([string]$name, [bool]$cond, [string]$info = '') {
  if ($cond) { Write-Host "PASS $name" } else { $script:ok = $false; Write-Host "FAIL $name  >> $info" }
}
$work = Join-Path ([IO.Path]::GetTempPath()) "ssis-agent-kit-launch-tests-$PID"
New-Item -ItemType Directory -Force $work | Out-Null
$oldPath = $env:PATH
try {
  # ---- the switches themselves
  $e = Get-AgentMemoryEnv 'claude' $true
  Check 'claude env: auto and org memory off, memory stores removed' ($e['CLAUDE_CODE_DISABLE_AUTO_MEMORY'] -eq '1' -and $e['CLAUDE_CODE_DISABLE_ORG_MEMORY'] -eq '1' -and $e.Contains('CLAUDE_MEMORY_STORES') -and $null -eq $e['CLAUDE_MEMORY_STORES']) ($e | Out-String)
  Check 'codex/opencode env: nothing' ((Get-AgentMemoryEnv 'codex' $true).Count -eq 0 -and (Get-AgentMemoryEnv 'opencode' $true).Count -eq 0)
  Check 'keep memory: no env, no args' ((Get-AgentMemoryEnv 'claude' $false).Count -eq 0 -and (Get-AgentMemoryArgs 'claude' $false '').Count -eq 0 -and (Get-AgentMemoryArgs 'codex' $false).Count -eq 0)
  $ca = Get-AgentMemoryArgs 'codex' $true
  Check 'codex args' (($ca -join ' ') -eq '--disable memories -c memories.use_memories=false -c memories.generate_memories=false') ($ca -join ' ')
  $threw = $false; try { Get-AgentMemoryArgs 'claude' $true '' | Out-Null } catch { $threw = $true }
  Check 'claude without a settings file is refused' $threw

  $settings = Write-ClaudeMemorySettings (Join-Path $work 'claude-settings.json')
  $bytes = [IO.File]::ReadAllBytes($settings)
  $j = [Text.Encoding]::UTF8.GetString($bytes) | ConvertFrom-Json
  Check 'settings file: autoMemoryEnabled false, env, no BOM' ($j.autoMemoryEnabled -eq $false -and $j.env.CLAUDE_CODE_DISABLE_AUTO_MEMORY -eq '1' -and $bytes[0] -eq [byte][char]'{') ([IO.File]::ReadAllText($settings))

  # ---- Invoke-WithAgentEnv puts the environment back, also after an error
  $env:SAK_T_EXISTING = 'before'; Remove-Item Env:SAK_T_NEW -ErrorAction SilentlyContinue
  $inside = Invoke-WithAgentEnv ([ordered]@{ SAK_T_EXISTING = $null; SAK_T_NEW = 'x' }) { "$env:SAK_T_EXISTING|$env:SAK_T_NEW" }
  Check 'env set inside the block' ($inside -eq '|x') $inside
  Check 'env restored after the block' ($env:SAK_T_EXISTING -eq 'before' -and $null -eq $env:SAK_T_NEW)
  try { Invoke-WithAgentEnv ([ordered]@{ SAK_T_EXISTING = 'during' }) { throw 'boom' } } catch { }
  Check 'env restored after an error' ($env:SAK_T_EXISTING -eq 'before') "$env:SAK_T_EXISTING"
  Remove-Item Env:SAK_T_EXISTING

  # ---- the real launch path with fake CLIs: what the agent's process actually receives
  $bin = Join-Path $work 'bin'; New-Item -ItemType Directory -Force $bin | Out-Null
  foreach ($n in 'claude', 'codex') {
    $out = Join-Path $work "$n.out"
    Set-Content (Join-Path $bin "$n.cmd") -Encoding ascii -Value @(
      '@echo off',
      ">`"$out`" echo ARGS %*",
      ">>`"$out`" echo AUTO=[%CLAUDE_CODE_DISABLE_AUTO_MEMORY%]",
      ">>`"$out`" echo ORG=[%CLAUDE_CODE_DISABLE_ORG_MEMORY%]",
      ">>`"$out`" echo STORES=[%CLAUDE_MEMORY_STORES%]")
  }
  $env:PATH = "$bin;$oldPath"
  $env:CLAUDE_MEMORY_STORES = 'parent-store'   # must not reach the agent, and must survive in this process
  $dir = Join-Path $work 'run'; New-Item -ItemType Directory -Force $dir | Out-Null
  $pf = Join-Path $work 'prompt.txt'; Set-Content $pf 'hello' -Encoding ascii
  foreach ($case in @(@{ Provider = 'claude'; Off = $true }, @{ Provider = 'codex'; Off = $true }, @{ Provider = 'claude'; Off = $false }, @{ Provider = 'codex'; Off = $false })) {
    $r = [pscustomobject]@{ Provider = $case.Provider; Model = 'm'; Effort = 'low'; Tag = 't' }
    $l = Get-AgentLaunch -Run $r -Arm 'mcp' -Dir $dir -Task $work -KitSnap $work -McpCfg (Join-Path $work 'mcp cfg.json') -McpExe 'x.exe' `
                         -LastMessage (Join-Path $work 'last.txt') -MemoryOff $case.Off -ClaudeSettings $settings
    $tag = "$($case.Provider) memory $(if ($case.Off) { 'off' } else { 'kept' })"
    Check "$tag`: resolves the CLI on PATH" ($l.File -like "$bin\*") $l.File
    $p = Invoke-WithAgentEnv $l.Env { Start-Process -FilePath $l.File -ArgumentList (Q $l.Args) -WorkingDirectory $dir -RedirectStandardInput $pf -PassThru -NoNewWindow -Wait }
    $got = Get-Content (Join-Path $work "$($case.Provider).out") -Raw
    if ($case.Provider -eq 'claude') {
      if ($case.Off) {
        Check "$tag`: --settings file passed" ($got -match [regex]::Escape("--settings $settings")) $got
        Check "$tag`: process env has auto/org memory off and no memory stores" ($got -match 'AUTO=\[1\]' -and $got -match 'ORG=\[1\]' -and $got -match 'STORES=\[\]') $got
      } else {
        Check "$tag`: no memory switches" ($got -notmatch '--settings' -and $got -match 'AUTO=\[\]' -and $got -match 'STORES=\[parent-store\]') $got
      }
    } else {
      Check "$tag`: MCP command overrides the registered executable" ($l.Args -contains "mcp_servers.ssis-agent-kit.command='x.exe'") ($l.Args -join ' ')
      $sw = '--disable memories -c memories.use_memories=false -c memories.generate_memories=false'
      if ($case.Off) { Check "$tag`: memory flags before the stdin prompt" ($got -match [regex]::Escape("$sw -")) $got }
      else { Check "$tag`: no memory flags" ($got -notmatch 'memories') $got }
    }
    Check "$tag`: Memory recorded" ($l.Memory -eq $(if ($case.Off) { 'off' } else { 'as configured' })) $l.Memory
    Check "$tag`: this process's env unchanged" ($env:CLAUDE_MEMORY_STORES -eq 'parent-store' -and $null -eq $env:CLAUDE_CODE_DISABLE_AUTO_MEMORY -and $null -eq $env:CLAUDE_CODE_DISABLE_ORG_MEMORY)
  }
  Remove-Item Env:CLAUDE_MEMORY_STORES
  $env:PATH = $oldPath

  # ---- the installed codex accepts the switches and reports memories off (no model call, no config change)
  $codex = Get-Command codex.cmd -ErrorAction SilentlyContinue
  if ($codex) {
    $cfg = Join-Path $(if ($env:CODEX_HOME) { $env:CODEX_HOME } else { Join-Path $HOME '.codex' }) 'config.toml'
    $before = if (Test-Path $cfg) { (Get-FileHash $cfg).Hash } else { '' }
    $flags = & $codex.Source @(Get-AgentMemoryArgs 'codex' $true) features list 2>&1 | Out-String
    $line = ($flags -split "`n" | Where-Object { $_ -match '^memories\s' } | Select-Object -First 1)
    Check 'installed codex: memories feature false with the switches' ($line -match '\sfalse\s*$') $line
    $after = if (Test-Path $cfg) { (Get-FileHash $cfg).Hash } else { '' }
    Check 'installed codex: config.toml unchanged' ($before -eq $after)
  } else { Write-Host 'SKIP installed codex: not on PATH' }

  # ---- run.ps1 uses these helpers for every agent it starts
  $errs = $null; $ast = [Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot '..\run.ps1'), [ref]$null, [ref]$errs)
  Check 'run.ps1 parses' ($errs.Count -eq 0) ($errs | Out-String)
  $src = Get-Content (Join-Path $PSScriptRoot '..\run.ps1') -Raw
  $starts = [regex]::Matches($src, 'Start-Process').Count
  Check 'run.ps1 starts agents only through Get-AgentLaunch + Invoke-WithAgentEnv' ($starts -eq 1 -and $src -match 'Get-AgentLaunch[^}]{0,400}-MemoryOff \$memoryOff' -and $src -match 'Invoke-WithAgentEnv \$l\.Env \{\s*Start-Process -FilePath \$l\.File') "Start-Process count $starts"
  Check 'run.ps1 memory off unless -KeepAgentMemory' ($src -match '\$memoryOff = -not \$KeepAgentMemory')
} finally {
  $env:PATH = $oldPath
  Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
Write-Host $(if ($script:ok) { 'ALL OK' } else { 'SOME FAILED' })
exit $(if ($script:ok) { 0 } else { 1 })
