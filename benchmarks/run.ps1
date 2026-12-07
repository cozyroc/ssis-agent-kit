<#
.SYNOPSIS
  Runs a benchmark task (CustomerSales, Ingest or Delta) unattended: sets up databases and folders, launches agents through the `claude`,
  `codex` and `opencode` CLIs (arms run one after another, models within an arm in parallel), stops runs at the time limit, re-checks
  every result with the acceptance test, and writes <round>-results.csv plus <round>-runs.json (for tools/metrics.py).
.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File benchmarks\run.ps1 -Round r12 -Bench C:\bench `
    -Arms skill,mcp -Models codex:gpt-6.2-astra:low,claude:claude-sonnet-5-5:low
.NOTES
  -TaskName: CustomerSales (task\, rounds 1-12), Ingest (task-ingest\: flat files, error rows, File System, ADO.NET, ODBC,
  For Loop, Expression Task, Execute Package) or Delta (task-delta\: watermark incremental load, Execute SQL result set,
  MERGE, expression and failure precedence constraints; no example solves it). The example that solves the task is the answer key, hidden from agents.
  Held-out tasks, never used to tune the kit: Dimension (task-dimension\: SCD history for SQL Server 2019), Reconcile
  (task-reconcile\: statement vs ledger, Unpivot, OnError handler) and Change (task-change\: change an existing project in
  start\, keeping package IDs and names). Their reference solutions are in benchmarks\solutions.
  Arms: skill (prompt points to a kit snapshot without the answer key), mcp (the kit's MCP server only, answer key
  hidden), none (no kit, MCP off). Installed skill links are moved aside for every arm (they point at the full repo).
  Claude runs get only the MCP servers their arm allows (--strict-mcp-config); Codex runs get per-run -c overrides.
  On failure or interrupt every agent still running is stopped and the skill links are put back.
  Needs: SQL Server (Windows auth) with room for one small database per run, the SSIS kit installed (scripts\install.ps1).
#>
[CmdletBinding()]
param(
  [Parameter(Mandatory)][string]$Round,
  [Parameter(Mandatory)][string]$Bench,                 # folder for run folders, task copy and results
  [string[]]$Arms = @('skill', 'mcp'),                  # skill, mcp, none (a comma list also works with powershell -File)
  [Parameter(Mandatory)][string[]]$Models,              # provider:model:effort, e.g. codex:gpt-6.2-astra:low, claude:claude-sonnet-5-5:low,
                                                        # opencode:opencode-go/glm-5.4:default (default = the model's own effort)
  [int]$TimeLimit = 180,                                # seconds; a run still going is stopped and counted as a dead end
  [string]$Server = 'localhost',
  [ValidateSet('all', 'setup', 'run', 'verify')][string]$Step = 'all',
  [ValidateSet('CustomerSales', 'Ingest', 'Delta', 'Dimension', 'Reconcile', 'Change', 'Regions', 'WideReport', 'Restart')][string]$TaskName = 'CustomerSales'
)
$ErrorActionPreference = 'Stop'
# powershell -File passes 'a,b' as one string: split comma lists
$Arms = @($Arms | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$Models = @($Models | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
foreach ($a in $Arms) { if ($a -notin 'skill', 'mcp', 'none') { throw "Unknown arm '$a' - use skill, mcp or none" } }
# the task, its connection managers and acceptance.py all use localhost; another server would set up one place and test another
if ($Server -notin 'localhost', '.', '(local)') { throw "-Server must be the local default instance: the tasks and their acceptance tests use localhost" }
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$mcpExe = Join-Path $repo 'mcp\SsisKit.Mcp\bin\Release\net48\ssis-agent-kit-mcp.exe'
New-Item -ItemType Directory -Force $Bench | Out-Null
$Bench = (Resolve-Path $Bench).Path
$task = Join-Path $Bench "task-$Round"
$taskSrc = Join-Path $repo $(if ($TaskName -eq 'CustomerSales') { 'benchmarks\task' } else { "benchmarks\task-$($TaskName.ToLower())" })
$reqName = if ($TaskName -eq 'CustomerSales') { 'REQUIREMENTS-r2.md' } else { 'REQUIREMENTS.md' }
$kitSnap = Join-Path $Bench "kit-$Round"

function Sql([string]$db, [string]$query) {
  $cn = New-Object System.Data.SqlClient.SqlConnection("Data Source=$Server;Initial Catalog=$db;Integrated Security=SSPI")
  $cn.Open(); try { foreach ($batch in ($query -split '(?m)^\s*GO\s*$')) { if ($batch.Trim()) { $c = $cn.CreateCommand(); $c.CommandTimeout = 300; $c.CommandText = $batch; [void]$c.ExecuteNonQuery() } } } finally { $cn.Close() }
}
function Q([string[]]$a) { ($a | ForEach-Object { if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ } }) -join ' ' }   # Windows argument quoting
function Short($m) {   # gpt-6.2-astra -> astra62, claude-sonnet-5-5 -> sonnet55
  $m = ($m -split '/')[-1]   # opencode-go/glm-5.4 -> glm-5.4
  $parts = $m -split '[-_.]' | Where-Object { $_ -and $_ -notin 'gpt', 'claude' }
  (($parts | Where-Object { $_ -match '[A-Za-z]' }) -join '') + (($parts | Where-Object { $_ -notmatch '[A-Za-z]' }) -join '')
}
$runs = foreach ($arm in $Arms) { foreach ($spec in $Models) {
  $p = $spec.Split(':'); if ($p.Count -lt 2) { throw "Model must be provider:model[:effort]: $spec" }
  $short = Short $p[1]
  $eff = if ($p.Count -gt 2) { $p[2] } else { 'low' }
  $id = "$short$eff" + $(if (($Models | Where-Object { (Short ($_.Split(':')[1])) -eq $short } | ForEach-Object { $_.Split(':')[0] } | Select-Object -Unique).Count -gt 1) { $p[0] } else { '' })
  [pscustomobject]@{ Arm = $arm; Provider = $p[0]; Model = $p[1]; Effort = $eff
                     Tag = "$Round-$id-$arm"; Db = "SsisCmp_$($Round)_$($id)_$arm" } } }
$dup = $runs | Group-Object Tag | Where-Object Count -gt 1 | Select-Object -First 1
if ($dup) { throw "Two runs would share '$($dup.Name)' - list each provider:model:effort only once" }

# ------------------------------------------------------------------ setup
if ($Step -in 'all', 'setup') {
  # task copy whose acceptance command points at this copy
  New-Item -ItemType Directory -Force $task | Out-Null
  Copy-Item (Join-Path $taskSrc '*') $task -Recurse -Force
  $req = Join-Path $task $reqName
  (Get-Content $req -Raw) -replace '(?m)python -I -X utf8 \S*acceptance\.py', "python -I -X utf8 $task\acceptance.py" | Set-Content $req -Encoding utf8 -NoNewline
  # kit snapshot for the skill arm: everything except the CustomerSales example (the answer key)
  if ($Arms -contains 'skill') {
    if (Test-Path $kitSnap) { Remove-Item $kitSnap -Recurse -Force }
    New-Item -ItemType Directory $kitSnap | Out-Null
    foreach ($x in 'SKILL.md', 'README.md', 'lib', 'scripts', 'ref') { if (Test-Path (Join-Path $repo $x)) { Copy-Item (Join-Path $repo $x) $kitSnap -Recurse } }
    New-Item -ItemType Directory (Join-Path $kitSnap 'examples') | Out-Null
    # the examples work on their own demo data; benchmark solutions live in benchmarks/solutions and are never copied
    Get-ChildItem (Join-Path $repo 'examples') | ForEach-Object { Copy-Item $_.FullName (Join-Path $kitSnap 'examples') -Recurse }
  }
  # source database (shared, read only) once; one empty warehouse per run
  $setup = Get-Content (Join-Path $repo 'benchmarks\task\setup.sql') -Raw
  $cut = $setup.IndexOf('-- Two identical')
  $cn = New-Object System.Data.SqlClient.SqlConnection("Data Source=$Server;Initial Catalog=master;Integrated Security=SSPI")
  $cn.Open(); try { $c = $cn.CreateCommand(); $c.CommandText = "SELECT state_desc FROM sys.databases WHERE name = N'SsisCmp_Source'"; $state = $c.ExecuteScalar() } finally { $cn.Close() }
  if ($null -eq $state) { Write-Host 'creating SsisCmp_Source'; Sql 'master' $setup.Substring(0, $cut) }
  elseif ($state -ne 'ONLINE') { throw "SsisCmp_Source exists but is $state - bring it online (ALTER DATABASE SsisCmp_Source SET ONLINE); setup will not recreate it" }
  $wh = if ($TaskName -ne 'CustomerSales') { Get-Content (Join-Path $taskSrc 'setup.sql') -Raw } else { $setup.Substring($cut) }
  foreach ($r in $runs) {
    $one = if ($TaskName -ne 'CustomerSales') { $wh.Replace("SsisCmp_WH_$TaskName", $r.Db) }
           else { [regex]::Replace($wh, "\(N'SsisCmp_WH_Toolkit'\), \(N'SsisCmp_WH_Plain'\)", "(N'$($r.Db)')") }
    Sql 'master' $one
    $dir = Join-Path $Bench $r.Tag
    if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
    New-Item -ItemType Directory $dir | Out-Null
    # a task with a start\ folder (Change) begins from an existing project, pointed at this run's warehouse
    $startSrc = Join-Path $taskSrc 'start'
    if (Test-Path $startSrc) {
      Copy-Item (Join-Path $startSrc '*') $dir -Recurse
      Get-ChildItem $dir -Recurse -File | ForEach-Object {
        $t = [IO.File]::ReadAllText($_.FullName)
        if ($t.Contains("SsisCmp_WH_$TaskName")) { [IO.File]::WriteAllText($_.FullName, $t.Replace("SsisCmp_WH_$TaskName", $r.Db)) } }
    }
  }
  Write-Host "setup: $($runs.Count) run folders and warehouses in $Bench"
}

# ------------------------------------------------------------------ prompts
function Prompt($r) {
  $dir = Join-Path $Bench $r.Tag
  $method = switch ($r.Arm) {
    'skill' { "Method: use the SSIS authoring skill in $kitSnap. Read its SKILL.md first and follow it; use its library and scripts from that folder." }
    'mcp'   { 'Method: use the tools of the "ssis-agent-kit" MCP server (ssis_guide, sql_query, ssis_build, ssis_run, ssis_inspect, ssis_write_dtproj, ssis_review, ssis_doctor). Call ssis_guide first and follow it.' }
    'none'  { 'Method: no third-party SSIS toolkit, template or generator. Choose any approach you like with what is installed on this machine (for example hand-written .dtsx XML, or the SSIS managed object model, Microsoft.SqlServer.ManagedDTS v17 in the GAC, from PowerShell or C#).' }
  }
  $read = if ($r.Arm -eq 'skill') { "$task and $kitSnap" } else { $task }
  $folderLine = switch ($TaskName) { { $_ -in 'Ingest', 'Reconcile', 'Change', 'Regions', 'WideReport', 'Restart' } { "- Acceptance work folder: $dir\accept" }
                                     { $_ -in 'Delta', 'Dimension' } { '' } default { "- Export folder: $dir\out" } }
  $hasStart = Test-Path (Join-Path $taskSrc 'start')
  $goal = if ($hasStart) { "Change the existing SSIS project in your working folder as the requirements in $task\$reqName describe. Read that file first." }
          else { "Build a working SSIS project that meets the requirements in $task\$reqName. Read that file first." }
  $contents = if ($hasStart) { 'It contains the existing project to change.' } else { 'It is empty.' }
@"
$goal

Your setup:
- Working folder: $dir. $contents
- Your warehouse database: $($r.Db).
$folderLine

$method

Rules:
- Work only inside your working folder. You may read anything in $read, but do not modify it.
- Do not read any other folders under $Bench or other repositories.
- Do not use Visual Studio in any way.
- Do not change the database schemas. SsisCmp_Source is read-only. Do not deploy to SSISDB. Do not install software.
- If you believe the acceptance test itself is wrong, say why in your report. Do not edit it.

Definition of done: the acceptance test command in the requirements passes (ALL PASSED) and a .dtproj exists. Keep going until it passes or you are truly blocked.

Final report (concise): the acceptance result and the .ispac/.dtproj paths; how many acceptance runs and what failed on each; the main obstacles.
"@
}

# ------------------------------------------------------------------ run
$parked = @()
# installed copies of the skill (current and former name) are moved aside so the agents use only the snapshot
function Park { foreach ($h in "$HOME\.claude", "$HOME\.codex") { foreach ($s in 'ssis-agent-kit', 'ssis-authoring') {
  $l = "$h\skills\$s"; if (Test-Path $l) { $to = "$h\skills-parked-bench"; New-Item -ItemType Directory -Force $to | Out-Null; Move-Item $l "$to\$s"; $script:parked += "$h|$s" } } } }
function Unpark { foreach ($p in $script:parked) { $h, $s = $p.Split('|'); Move-Item "$h\skills-parked-bench\$s" "$h\skills\$s"; Remove-Item "$h\skills-parked-bench" -ErrorAction SilentlyContinue }; $script:parked = @() }

if ($Step -in 'all', 'run') {
  $results = @{}; $launched = @()
  try {
    # installed skill links point at the full repo (with the CustomerSales answer key): hide them for every arm -
    # the skill arm's prompt points at the sanitized snapshot instead
    Park
    foreach ($arm in $Arms) {
      # MCP servers this arm may see (Claude: only these; Codex: ssis-agent-kit switched per run)
      $mcpCfg = Join-Path $Bench "$Round-$arm-mcp.json"
      $servers = if ($arm -eq 'mcp') { @{ 'ssis-agent-kit' = @{ type = 'stdio'; command = $mcpExe; args = @() } } } else { @{} }
      @{ mcpServers = $servers } | ConvertTo-Json -Depth 5 | Set-Content $mcpCfg -Encoding utf8
      $procs = @()
      foreach ($r in $runs | Where-Object Arm -eq $arm) {
        $dir = Join-Path $Bench $r.Tag
        $pf = Join-Path $Bench "$($r.Tag).prompt.txt"; Prompt $r | Set-Content $pf -Encoding utf8
        $log = Join-Path $Bench "$($r.Tag).log"
        if ($r.Provider -eq 'claude') {
          $argv = @('-p', '--model', $r.Model, '--effort', $r.Effort, '--dangerously-skip-permissions', '--strict-mcp-config', '--mcp-config', $mcpCfg,
                    '--add-dir', $task, '--output-format', 'json')
          if ($arm -eq 'skill') { $argv += @('--add-dir', $kitSnap) }
          $p = Start-Process -FilePath (Get-Command claude.cmd).Source -ArgumentList (Q $argv) -WorkingDirectory $dir -RedirectStandardInput $pf -RedirectStandardOutput $log -RedirectStandardError "$log.err" -PassThru -NoNewWindow
        } elseif ($r.Provider -eq 'codex') {
          $argv = @('exec', '-m', $r.Model, '-c', "model_reasoning_effort='$($r.Effort)'", '--dangerously-bypass-approvals-and-sandbox', '--skip-git-repo-check', '-C', $dir,
                    '-o', (Join-Path $Bench "$($r.Tag).last.txt"))
          if ($arm -eq 'mcp') { $argv += @('-c', 'mcp_servers.ssis-agent-kit.args=[]', '-c', 'mcp_servers.ssis-agent-kit.enabled=true') }
          else { $argv += @('-c', 'mcp_servers.ssis-agent-kit.enabled=false') }
          $argv += '-'   # prompt from stdin
          $p = Start-Process -FilePath (Get-Command codex.cmd).Source -ArgumentList (Q $argv) -WorkingDirectory $dir -RedirectStandardInput $pf -RedirectStandardOutput $log -RedirectStandardError "$log.err" -PassThru -NoNewWindow
        } elseif ($r.Provider -eq 'opencode') {
          # model as provider/model (e.g. opencode-go/glm-5.4); effort 'default' = no --variant. The ssis-agent-kit MCP server
          # from the global config is switched on only for the mcp arm; --pure skips external plugins.
          $argv = @('run', '-m', $r.Model, '--pure', '--dangerously-skip-permissions', '--format', 'json', '--dir', $dir)
          if ($r.Effort -ne 'default') { $argv += @('--variant', $r.Effort) }
          $env:OPENCODE_CONFIG_CONTENT = (@{ mcp = @{ 'ssis-agent-kit' = @{ type = 'local'; command = @($mcpExe); enabled = ($arm -eq 'mcp') } } } | ConvertTo-Json -Depth 5 -Compress)
          $oc = (Get-Command opencode-cli.exe, opencode.cmd, opencode.exe -ErrorAction SilentlyContinue | Select-Object -First 1).Source
          if (-not $oc) { $oc = Join-Path $env:LOCALAPPDATA 'OpenCode\opencode-cli.exe' }
          try { $p = Start-Process -FilePath $oc -ArgumentList (Q $argv) -WorkingDirectory $dir -RedirectStandardInput $pf -RedirectStandardOutput $log -RedirectStandardError "$log.err" -PassThru -NoNewWindow }
          finally { Remove-Item Env:OPENCODE_CONFIG_CONTENT -ErrorAction SilentlyContinue }
        } else { throw "Unknown provider $($r.Provider) (claude, codex or opencode)" }
        $procs += [pscustomobject]@{ Run = $r; P = $p; Start = Get-Date }; $launched += $p
        Write-Host "started $($r.Tag) ($($r.Provider) $($r.Model) $($r.Effort))"
      }
      while ($procs | Where-Object { -not $_.P.HasExited }) {
        Start-Sleep -Seconds 5
        foreach ($x in $procs | Where-Object { $_.P.HasExited -and -not $results.ContainsKey($_.Run.Tag) }) {   # record each run's own time
          $results[$x.Run.Tag] = @{ status = 'finished'; seconds = [int]((Get-Date) - $x.Start).TotalSeconds }
        }
        foreach ($x in $procs | Where-Object { -not $_.P.HasExited }) {
          if (((Get-Date) - $x.Start).TotalSeconds -gt $TimeLimit) {
            & taskkill /T /F /PID $x.P.Id 2>&1 | Out-Null
            $results[$x.Run.Tag] = @{ status = 'timeout'; seconds = $TimeLimit }
            Write-Host "stopped $($x.Run.Tag) at the $TimeLimit s limit"
          }
        }
      }
      foreach ($x in $procs) {
        if (-not $results.ContainsKey($x.Run.Tag)) { $results[$x.Run.Tag] = @{ status = 'finished'; seconds = [int]((Get-Date) - $x.Start).TotalSeconds } }   # exited between polls
        Write-Host ("finished {0}: {1} after {2} s" -f $x.Run.Tag, $results[$x.Run.Tag].status, $results[$x.Run.Tag].seconds)
      }
    }
  } finally {
    # on any failure or interrupt: stop every agent still running (no paid run may continue unwatched), then restore the skill
    foreach ($p in $launched) { if (-not $p.HasExited) { & taskkill /T /F /PID $p.Id 2>&1 | Out-Null } }
    Unpark
  }
  $results | ConvertTo-Json | Set-Content (Join-Path $Bench "$Round-status.json") -Encoding utf8
}

# ------------------------------------------------------------------ verify
if ($Step -in 'all', 'verify') {
  $status = @{}; $sf = Join-Path $Bench "$Round-status.json"
  if (Test-Path $sf) { (Get-Content $sf -Raw | ConvertFrom-Json).PSObject.Properties | ForEach-Object { $status[$_.Name] = $_.Value } }
  $rows = foreach ($r in $runs) {
    $dir = Join-Path $Bench $r.Tag
    $all = Get-ChildItem $dir -Recurse -Filter *.ispac -ErrorAction SilentlyContinue | Where-Object { $_.FullName -notmatch '\\(obj|verify-out)\\' } | Sort-Object LastWriteTime -Descending
    $ispac = @($all | Where-Object { $_.FullName -notmatch '\\bin\\' }) + @($all) | Select-Object -First 1   # bin\ only when there is nothing else
    $dtproj = Get-ChildItem $dir -Recurse -Filter *.dtproj -ErrorAction SilentlyContinue | Select-Object -First 1
    $acc = if ($ispac -and $dtproj) { (& python -I -X utf8 (Join-Path $task 'acceptance.py') --ispac $ispac.FullName --dtproj $dtproj.FullName --warehouse $r.Db $(if ($TaskName -ne 'CustomerSales') { '--work-folder' } else { '--export-folder' }) (Join-Path $dir 'verify-out') 2>&1 | Select-Object -Last 1) } else { 'no .ispac/.dtproj' }
    $st = $status[$r.Tag]
    [pscustomobject]@{ round = $Round; arm = $r.Arm; provider = $r.Provider; model = $r.Model; effort = $r.Effort; tag = $r.Tag
                       status = $(if ($st) { $st.status } else { '?' }); seconds = $(if ($st) { $st.seconds } else { '' }); acceptance = "$acc".Trim() }
  }
  $rows | Export-Csv (Join-Path $Bench "$Round-results.csv") -NoTypeInformation -Encoding UTF8
  $rows | Format-Table arm, model, effort, status, seconds, acceptance -AutoSize | Out-String -Width 200 | Write-Host
  # entries for tools/metrics.py (it reads the agents' own logs for steps, tokens, build failures)
  $rows | ForEach-Object { @{ round = $Round; arm = $_.arm; model = $_.model; model_id = $_.model; effort = $_.effort; tag = $_.tag } } |
    ConvertTo-Json | Set-Content (Join-Path $Bench "$Round-runs.json") -Encoding utf8
  Write-Host "results: $(Join-Path $Bench "$Round-results.csv")"
}
