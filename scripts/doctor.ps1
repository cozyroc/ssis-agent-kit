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
$gac = 'C:\Windows\Microsoft.NET\assembly'
$versions = [ordered]@{ '2016' = 13; '2017' = 14; '2019' = 15; '2022' = 16; '2025' = 17 }
$any = $false
foreach ($v in $versions.Keys) {
  $m = $versions[$v]; $ver = "v4.0_$m.0.0.0__89845dcd8080cc91"
  $asm = (Test-Path "$gac\GAC_MSIL\Microsoft.SqlServer.ManagedDTS\$ver") -and (Test-Path "$gac\GAC_MSIL\Microsoft.SqlServer.DTSPipelineWrap\$ver") -and (Test-Path "$gac\GAC_64\Microsoft.SqlServer.DTSRuntimeWrap\$ver")
  $dt = Test-Path "C:\Program Files\Microsoft SQL Server\${m}0\DTS\Binn\DTExec.exe"
  if ($asm -and $dt) { Report 'OK' "SSIS $m (SQL Server $v)" "build with -Target $v; dtexec ${m}0 x64"; $any = $true }
  elseif ($asm -or $dt) { Report 'WARN' "SSIS $m (SQL Server $v)" ("partial: assemblies=" + $asm + " dtexec=" + $dt + " - install the SSIS feature of SQL Server $v to use this target") }
}
if (-not $any) { Report 'FAIL' 'SSIS' 'no complete SSIS installation (x64 assemblies + dtexec) - install Integration Services from SQL Server setup' }
elseif (-not ((Test-Path "$gac\GAC_MSIL\Microsoft.SqlServer.ManagedDTS\v4.0_17.0.0.0__89845dcd8080cc91") -and (Test-Path 'C:\Program Files\Microsoft SQL Server\170\DTS\Binn\DTExec.exe'))) {
  Report 'WARN' 'default target 2025' 'SSIS 17 is not installed - pass -Target with a version listed OK above' }

# compiler
$csc = Get-ChildItem 'C:\Program Files\Microsoft Visual Studio\*\*\MSBuild\Current\Bin\Roslyn\csc.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
$sdk = Get-ChildItem 'C:\Program Files\dotnet\sdk\*\Roslyn\bincore\csc.dll' -ErrorAction SilentlyContinue | Select-Object -First 1
if ($csc) { Report 'OK' 'C# compiler' $csc.FullName }
elseif ($sdk) { Report 'OK' 'C# compiler' "$($sdk.FullName) (via dotnet)" }
else { Report 'FAIL' 'C# compiler' 'no Roslyn compiler: install the .NET SDK (or Visual Studio Build Tools)' }

# tools the scripts use
if (Get-Command python -ErrorAction SilentlyContinue) { Report 'OK' 'python' ((python --version) 2>&1) } else { Report 'WARN' 'python' 'not found - inspect.py, dtproj.py and review.py need Python 3 (the MCP server does not)' }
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
} catch { Report 'FAIL' "SQL Server $Server" ("cannot connect with Windows authentication: " + $_.Exception.GetBaseException().Message) }

# locale: the kit forces 1033 for files, but say why decimals could differ elsewhere
$sep = [Globalization.CultureInfo]::CurrentCulture.NumberFormat.NumberDecimalSeparator
if ($sep -ne '.') { Report 'OK' 'locale' "decimal separator is '$sep' - the kit writes files with LocaleID 1033; set it yourself on anything built without the kit" }

Write-Host ($(if ($fails) { "DOCTOR: $fails problem(s) to fix" } else { 'DOCTOR: ready' }))
exit ([int]($fails -gt 0))
