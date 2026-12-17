<#
.SYNOPSIS
  Runs (or validates) one package from an .ispac with dtexec, setting project parameters,
  and prints only the useful part of the output.
.EXAMPLE
  run.ps1 -Ispac .\out\ShopSales.ispac -Package Load_Products -Param RunDate=2025-03-15,OutputFolder=C:\x\out
  run.ps1 -Ispac .\out\ShopSales.ispac -Package Load_Products -Validate
  The dtexec version follows the SSIS version that built the .ispac (2019 -> 150\DTS\Binn); -Target overrides it.
.NOTES
  dtexec /Par only works with /ISServer. For a file .ispac, project parameters are set with
  /Set "\Package.Variables[$Project::Name];value" - exactly that form, without .Value or .Properties[Value].
#>
param(
  [Parameter(Mandatory = $true)][string]$Ispac,
  [Parameter(Mandatory = $true)][string]$Package,
  [string[]]$Param = @(),
  [switch]$Validate,
  [switch]$Full,
  [ValidateSet('', '2016', '2017', '2019', '2022', '2025')][string]$Target = ''   # default: the version that built the .ispac
)
$Ispac = (Resolve-Path $Ispac).Path
# use the dtexec of the SSIS version that built the project (a 2019 project runs with the 2019 dtexec)
. (Join-Path $PSScriptRoot 'targets.ps1')
$major = if ($Target) { $SsisTargets[$Target] } else { $null }
if (-not $major) {
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  $z = [IO.Compression.ZipFile]::OpenRead($Ispac)
  try {
    $e = $z.Entries | Where-Object { $_.FullName -like '*.dtsx' } | Select-Object -First 1
    if ($e) {
      $r = New-Object IO.StreamReader($e.Open()); $head = New-Object char[] 4096; [void]$r.Read($head, 0, 4096); $r.Close()
      if ((-join $head) -match 'LastModifiedProductVersion="(\d+)\.') { $major = [int]$Matches[1] }
    }
  } finally { $z.Dispose() }
  if (-not $major) { $major = $SsisTargets[(Get-SsisDefaultTarget)] }
}
$dtexec = "C:\Program Files\Microsoft SQL Server\${major}0\DTS\Binn\DTExec.exe"
if (-not (Test-Path $dtexec)) { throw "dtexec for SSIS $major not found: $dtexec (scripts\doctor.ps1 lists what is installed)" }
if (-not $Package.EndsWith('.dtsx')) { $Package += '.dtsx' }
$a = @('/Project', $Ispac, '/Package', $Package)
# -File passes 'A=1,B=2' as one string: split on commas that start a new Name=
$Param = @($Param | ForEach-Object { $_ -split ',(?=\s*[A-Za-z_]\w*=)' } | Where-Object { $_ })
foreach ($p in $Param) {
  $i = $p.IndexOf('=')
  if ($i -lt 1) { throw "Param must be Name=Value: $p" }
  $v = $p.Substring($i + 1)
  if ($v -match '[;"]') { $v = '"' + $v.Replace('"', '\"') + '"' }   # dtexec splits /Set on ';' - quote such values
  $a += @('/Set', ('\Package.Variables[$Project::' + $p.Substring(0, $i).Trim() + '];' + $v))
}
if ($Validate) { $a += '/Validate' }
$a += @('/Rep', 'EW')   # report errors and warnings only

# Windows command-line quoting (CommandLineToArgvW rules), as dtexec parses its arguments
function Quote([string]$s) {
  if ($s.Length -gt 0 -and $s -notmatch '[\s"]') { return $s }
  $sb = New-Object System.Text.StringBuilder('"'); $bs = 0
  foreach ($ch in $s.ToCharArray()) {
    if ($ch -eq '\') { $bs++; continue }
    if ($ch -eq '"') { [void]$sb.Append('\', $bs * 2 + 1).Append('"'); $bs = 0; continue }
    [void]$sb.Append('\', $bs).Append($ch); $bs = 0 }
  [void]$sb.Append('\', $bs * 2).Append('"'); $sb.ToString()
}
# stdin from an empty file: dtexec 15 (SQL Server 2019) rejects a piped stdin ("Option ... is not valid") and waits on an open one,
# which is what an agent's shell tool usually provides. Output goes through a temp file.
$tmp = [IO.Path]::GetTempFileName(); New-Item -ItemType File "$tmp.in" -Force | Out-Null   # empty file = no input
try {
  $p = Start-Process -FilePath $dtexec -ArgumentList (($a | ForEach-Object { Quote $_ }) -join ' ') -RedirectStandardInput "$tmp.in" `
       -RedirectStandardOutput $tmp -RedirectStandardError "$tmp.err" -NoNewWindow -PassThru -Wait
  $code = $p.ExitCode
  $out = @(Get-Content $tmp) + @(Get-Content "$tmp.err" -ErrorAction SilentlyContinue)
} finally { Remove-Item $tmp, "$tmp.err", "$tmp.in" -ErrorAction SilentlyContinue }
if ($Full) { $out; exit $code }

# condense: one line per error/warning, with the component and description
$cur = $null; $desc = $null
if ($code -ne 0 -and -not ($out -match '^\s+Description: ')) { $out }   # failure without error lines (e.g. command line): show the raw output
function Emit {
  if ($script:cur -and $null -ne $script:desc) {
    # two warnings show up in almost every run and need no action - say so, so nobody chases them
    $note = @{ '0xC002915A' = ' (harmless: the folder already exists)'; '0x80047076' = ' (harmless: a column is read but not used; drop it from the SELECT to silence it)' }[$script:codeHex]
    Write-Host "$($script:cur) [$($script:src)] $($script:codeHex) $($script:desc.Trim())$note" }
  $script:cur = $null; $script:desc = $null
}
foreach ($line in $out) {
  if ($line -match '^(Error|Warning): ') { Emit; $cur = $Matches[1].ToUpper() }
  elseif ($line -match '^End (Error|Warning)') { Emit }
  elseif ($cur -and $null -eq $desc -and $line -match '^\s+Code: (0x[0-9A-F]+)') { $codeHex = $Matches[1] }
  elseif ($cur -and $null -eq $desc -and $line -match '^\s+Source: (.*)$') { $src = $Matches[1].Trim() }
  elseif ($cur -and $line -match '^\s+Description: (.*)$') { $desc = $Matches[1].Trim() }
  elseif ($cur -and $null -ne $desc -and $line.Trim()) { $desc += ' ' + $line.Trim() }   # multi-line descriptions (SQL errors) stay whole
  elseif ($line -match '^DTExec: (.*)$') { Emit; Write-Host $Matches[1] }
}
Emit
$names = @{0 = 'SUCCESS'; 1 = 'FAILURE'; 3 = 'CANCELLED'; 4 = 'PACKAGE NOT FOUND'; 5 = 'LOAD FAILED'; 6 = 'COMMAND LINE ERROR' }
if (-not $names.ContainsKey($code)) {
  # dtexec itself crashes (access violation) when the package name is not in the project - say which names exist
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  $z = [IO.Compression.ZipFile]::OpenRead($Ispac)
  try { $pk = ($z.Entries | Where-Object { $_.FullName -like '*.dtsx' } | ForEach-Object { [Uri]::UnescapeDataString($_.FullName) }) -join ', ' } finally { $z.Dispose() }
  Write-Host "dtexec crashed - most often the package name is not in the project. Packages: $pk"
  $names[$code] = 'DTEXEC CRASHED'
}
Write-Host ("RESULT {0} (exit {1})" -f $names[$code], $code)
exit $code
