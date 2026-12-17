<#
.SYNOPSIS
  Checks that this machine can build and run SSIS projects with the kit, and says what to fix.
  OK = ready, WARN = works but watch out, FAIL = the kit cannot work until fixed. Exit code 1 if anything FAILs.
.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File doctor.ps1 [-Server localhost]
#>
param([string]$Server = 'localhost')
$fails = 0
function Report($level, $what, $detail) { if ($level -eq 'FAIL') { $script:fails++ }; Write-Host ("{0,-4} {1,-26} {2}" -f $level, $what, $detail) }

$kit = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$kitVersion = if (Test-Path "$kit\VERSION") { 'release ' + (Get-Content "$kit\VERSION" -TotalCount 1).Trim() } else { 'source checkout' }
Report 'OK' 'SSIS Agent Kit' "$kitVersion ($kit)"

# SSIS versions: assemblies (to build) and dtexec (to run)
. (Join-Path $PSScriptRoot 'targets.ps1')
$default = Get-SsisDefaultTarget
$any = $false
foreach ($v in $SsisTargets.Keys) {
  $m = $SsisTargets[$v]; $asm = Test-SsisAssemblies $m; $dt = Test-SsisDtexec $m
  $mark = if ($v -eq $default) { ' (default)' } else { '' }
  if ($asm -and $dt) { Report 'OK' "SSIS $m (SQL Server $v)" "build with -Target $v$mark; dtexec ${m}0 x64"; $any = $true }
  elseif ($asm -or $dt) { Report 'WARN' "SSIS $m (SQL Server $v)" ("partial: assemblies=" + $asm + " dtexec=" + $dt + " - install the SSIS feature of SQL Server $v to use this target") }
}
if (-not $any) { Report 'FAIL' 'SSIS' 'no complete SSIS installation (x64 assemblies + dtexec) - install Integration Services from SQL Server setup' }

# compiler
$csc = Get-ChildItem 'C:\Program Files\Microsoft Visual Studio\*\*\MSBuild\Current\Bin\Roslyn\csc.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
$sdk = Get-ChildItem 'C:\Program Files\dotnet\sdk\*\Roslyn\bincore\csc.dll' -ErrorAction SilentlyContinue | Select-Object -First 1
if ($csc) { Report 'OK' 'C# compiler' $csc.FullName }
elseif ($sdk) { Report 'OK' 'C# compiler' "$($sdk.FullName) (via dotnet)" }
else { Report 'FAIL' 'C# compiler' 'no Roslyn compiler: install the .NET SDK (or Visual Studio Build Tools)' }

# tools the scripts use
# python: Get-Command also finds the Microsoft Store shortcut (WindowsApps\python.exe), which only prints an install hint,
# so run it and require Python 3. A real Python installed from the Store lives in WindowsApps too, and passes.
$py = Get-Command python -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
$pyVer = $null
if ($py) {
  $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
  try { $out = & $py.Source -c "import sys; print('Python %d.%d.%d' % sys.version_info[:3])" 2>$null; if ($LASTEXITCODE -eq 0 -and "$out" -match '^Python 3\.') { $pyVer = "$out".Trim() } } catch { }
  $ErrorActionPreference = $prev
}
$pyNeed = 'inspect.py, dtproj.py and review.py need Python 3 (the MCP server does not)'
if ($pyVer) { Report 'OK' 'python' "$pyVer ($($py.Source))" }
elseif ($py -and $py.Source -like '*\WindowsApps\*') { Report 'WARN' 'python' "only the Microsoft Store shortcut ($($py.Source)) - install Python 3; $pyNeed" }
elseif ($py) { Report 'WARN' 'python' "$($py.Source) is not a working Python 3 - $pyNeed" }
else { Report 'WARN' 'python' "not found - $pyNeed" }
if (Get-Command sqlcmd -ErrorAction SilentlyContinue) { Report 'OK' 'sqlcmd' 'found' } else { Report 'WARN' 'sqlcmd' 'not found - only needed to read schemas from the shell (the MCP has sql_query)' }

# OLE DB provider used by the kit's connections
$oledb = Test-Path 'Registry::HKEY_CLASSES_ROOT\MSOLEDBSQL'
if ($oledb) { Report 'OK' 'MSOLEDBSQL provider' 'installed' } else { Report 'FAIL' 'MSOLEDBSQL provider' 'not installed - install "Microsoft OLE DB Driver for SQL Server"' }

# SQL Server
try {
  $cn = New-Object System.Data.SqlClient.SqlConnection("Data Source=$Server;Initial Catalog=master;Integrated Security=SSPI;Connect Timeout=5")
  $cn.Open()
  $cmd = $cn.CreateCommand()
  $cmd.CommandText = "SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(32)), (SELECT CAST(value_in_use AS int) FROM sys.configurations WHERE name = 'max server memory (MB)'), (SELECT COUNT(*) FROM sys.databases WHERE state_desc = 'ONLINE' AND database_id > 4)"
  $r = $cmd.ExecuteReader(); [void]$r.Read(); $ver, $mem, $dbs = $r.GetString(0), $r.GetInt32(1), $r.GetInt32(2); $r.Close(); $cn.Close()
  Report 'OK' "SQL Server $Server" "version $ver, Windows authentication works, $dbs user databases online"
  if ($mem -lt 2048) { Report 'WARN' 'max server memory' "$mem MB - with many databases online SQL Server can fail with 'insufficient system memory'; raise it or take unused databases offline" }
} catch {
  $err = $_.Exception.GetBaseException().Message
  # The default localhost is only a guess: builds need no server, and the databases may be on another machine. A server
  # someone named must work. Say what is installed locally (a container or tunnel on localhost has no Windows service).
  $local = $Server -match '^(localhost|\.|\(local\))$'
  $why = "cannot connect with Windows authentication: $err"
  if ($local) {
    try {   # if the services cannot be read, keep the connection error
      $svc = @(Get-Service -ErrorAction Stop | Where-Object { $_.Name -eq 'MSSQLSERVER' -or $_.Name -like 'MSSQL$*' })
      $default_ = $svc | Where-Object { $_.Name -eq 'MSSQLSERVER' }
      $named = @($svc | Where-Object { $_.Name -like 'MSSQL$*' } | ForEach-Object { 'localhost\' + $_.Name.Substring(6) })
      if (-not $svc) { $why = 'no local SQL Server instance installed - builds work without one; to check a SQL Server elsewhere, pass -Server <host>' }
      elseif (-not $default_) { $why = "no default instance on this machine; named instance(s): $($named -join ', ') - pass -Server with one of them" }
      elseif ($default_.Status -ne 'Running') { $why = "the local SQL Server service (MSSQLSERVER) is $($default_.Status) - start it, or pass -Server <host>" }
    } catch { }
  }
  Report $(if ($local) { 'WARN' } else { 'FAIL' }) "SQL Server $Server" $why
}

# locale: the kit forces 1033 for files, but say why decimals could differ elsewhere
$sep = [Globalization.CultureInfo]::CurrentCulture.NumberFormat.NumberDecimalSeparator
if ($sep -ne '.') { Report 'OK' 'locale' "decimal separator is '$sep' - the kit writes files with LocaleID 1033; set it yourself on anything built without the kit" }

Write-Host ($(if ($fails) { "DOCTOR: $fails problem(s) to fix" } else { 'DOCTOR: ready' }))
exit ([int]($fails -gt 0))
