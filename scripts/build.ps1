<#
.SYNOPSIS
  Compiles your Build.cs together with SsisKit.cs (x64, SSIS assemblies of the target version) and runs it.
  Optionally also runs packages and writes the Visual Studio project in the same call.
.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 -Source .\Build.cs C:\work\out MyWarehouse
  Everything that is not a named parameter is passed to your program as arguments.
.EXAMPLE
  build.ps1 -Source .\Build.cs -Run * -Param "RunDate=2025-03-15,OutputFolder=C:\work\out" -Dtproj .\proj C:\work\out MyWarehouse
  One call: build + validate + save, then run every package in project order (stops at the first failure), then write the .dtproj.
.EXAMPLE
  build.ps1 -Source .\Build.cs -Target 2019 C:\work\out MyWarehouse
  Builds for SQL Server 2019 (SSIS 15 assemblies; run.ps1 then picks the 2019 dtexec by itself).
#>
[CmdletBinding(PositionalBinding = $false)]
param(
  [Parameter(Mandatory = $true)][string]$Source,
  [string]$Csc,                  # optional path to another Roslyn csc.exe, or the .NET SDK's Roslyn\bincore\csc.dll
  [string[]]$Run = @(),          # packages to run after a successful build, in order; * = every package in project order
  [string[]]$Param = @(),        # project parameter values for those runs: Name=Value[,Name=Value...]
  [string]$Dtproj,               # also write the Visual Studio project into this folder
  [ValidateSet('', '2016', '2017', '2019', '2022', '2025')][string]$Target = '',   # default: the newest SSIS installed (doctor.ps1 marks it)
  [Parameter(ValueFromRemainingArguments = $true)][string[]]$ProgramArgs
)
$ErrorActionPreference = 'Stop'
$Run = @($Run | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })   # powershell -File passes 'A,B' as one string
$kit = Join-Path $PSScriptRoot '..\lib\SsisKit.cs' | Resolve-Path
$Source = Resolve-Path $Source
. (Join-Path $PSScriptRoot 'targets.ps1')
if (-not $Target) { $Target = Get-SsisDefaultTarget; Write-Host "target SQL Server $Target (the newest SSIS installed; -Target to change)" }
$major = $SsisTargets[$Target]

# Roslyn csc (modern C#). The .NET Framework csc only supports C# 5 and will reject the kit.
# This only borrows the compiler binary that ships inside the Visual Studio folder; it never starts Visual Studio.
$csc = if ($Csc) { $Csc } else {
  Get-ChildItem 'C:\Program Files\Microsoft Visual Studio\*\*\MSBuild\Current\Bin\Roslyn\csc.exe' -ErrorAction SilentlyContinue |
    Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName }
if (-not $csc) {   # no Visual Studio / Build Tools: fall back to the .NET SDK compiler (run through dotnet)
  $csc = Get-ChildItem 'C:\Program Files\dotnet\sdk\*\Roslyn\bincore\csc.dll' -ErrorAction SilentlyContinue |
    Sort-Object { [version]($_.FullName -replace '^.*\\sdk\\([\d.]+)[^\\]*\\.*$', '$1') } -Descending |
    Select-Object -First 1 -ExpandProperty FullName }
if (-not $csc) { throw 'No Roslyn compiler: none under C:\Program Files\Microsoft Visual Studio\*\*\MSBuild\Current\Bin\Roslyn or C:\Program Files\dotnet\sdk\*\Roslyn\bincore - pass -Csc <path>' }

$gac = 'C:\Windows\Microsoft.NET\assembly'
$ver = "v4.0_$major.0.0.0__89845dcd8080cc91"
$refs = @(
  "$gac\GAC_MSIL\Microsoft.SqlServer.ManagedDTS\$ver\Microsoft.SqlServer.ManagedDTS.dll",
  "$gac\GAC_MSIL\Microsoft.SqlServer.DTSPipelineWrap\$ver\Microsoft.SqlServer.DTSPipelineWrap.dll",
  "$gac\GAC_64\Microsoft.SqlServer.DTSRuntimeWrap\$ver\Microsoft.SqlServer.DTSRuntimeWrap.dll"
)
foreach ($r in $refs) {
  if (-not (Test-Path $r)) { throw "SSIS $major (SQL Server $Target) assembly missing: $r - install SSIS for SQL Server $Target, or build for another -Target (scripts\doctor.ps1 lists what is installed)" } }
# explicit framework references, so compilers without a default csc.rsp also work
$fw = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$refs += @("$fw\mscorlib.dll", "$fw\System.dll", "$fw\System.Core.dll", "$fw\System.Xml.dll", "$fw\System.Xml.Linq.dll", "$fw\System.Data.dll", "$fw\Microsoft.CSharp.dll")   # Microsoft.CSharp: 'dynamic'

$outDir = Join-Path (Split-Path $Source) 'obj'
New-Item -ItemType Directory -Force $outDir | Out-Null
$exe = Join-Path $outDir (([IO.Path]::GetFileNameWithoutExtension($Source)) + '.exe')
# stop only a stale copy of THIS generator (same full path); other builds named Build.exe may be running in parallel
Get-Process ([IO.Path]::GetFileNameWithoutExtension($exe)) -ErrorAction SilentlyContinue |
  Where-Object { $_.Path -eq $exe } | Stop-Process -Force

$cscArgs = @('/nologo', '/noconfig', '/nostdlib+', '/platform:x64', '/langversion:latest', "/out:$exe") + ($refs | ForEach-Object { "/r:$_" }) + @("$kit", "$Source")
$ErrorActionPreference = 'Continue'   # compiler stderr is output, not a PowerShell error
$compile = if ($csc -like '*.dll') { & dotnet $csc @cscArgs 2>&1 } else { & $csc @cscArgs 2>&1 }   # .NET SDK compiler runs through dotnet
$compileCode = $LASTEXITCODE
$ErrorActionPreference = 'Stop'
$compile | ForEach-Object { "$_" }
if ($compileCode -ne 0) {
  # "X does not contain a definition for 'M'": say where the kit defines M and what to call it on
  $kitLines = Get-Content $kit; $cls = ''; $defs = @{}
  foreach ($l in $kitLines) {
    if ($l -match '^\s*public (?:static |sealed |abstract )*(?:class|struct) (\w+)') { $cls = $Matches[1] }
    if ($l -match '^\s*public (?:static )?[\w<>\[\],.]+ (\w+)\s*(?:<[^>]+>)?\((.*?)\)\s*(?:\{|$|=>|where)') {
      $name = $Matches[1]; $params = $Matches[2]          # copy: the next -match overwrites $Matches
      $on = if ($params -match '^this ([\w.]+)') { $Matches[1] } else { '' }
      if ($on -eq 'IDTSSequence') { $on = 'a package or a container (p, a Sequence, a ForEachFile loop) - not a data flow' }
      $hint = if ($on) { "called on $on`: $cls.$name($params)" } else { "a member of $cls (data-flow helpers are called on f = p.DataFlow(...)): $name($params)" }
      if (-not $defs.ContainsKey($name)) { $defs[$name] = @() }; $defs[$name] += $hint } }
  $seen = @{}
  foreach ($line in $compile) {
    if ("$line" -match "does not contain a definition for '(\w+)'") {
      $name = $Matches[1]
      if ($defs.ContainsKey($name) -and -not $seen[$name]) { $seen[$name] = $true; foreach ($h in $defs[$name]) { Write-Host "HINT: $name is $h" } } } }
  Write-Host 'BUILD FAILED (compile errors above)'; exit 1
}

# native stderr must not become a terminating PowerShell error (ErrorActionPreference=Stop): keep the generator's exit code
$ErrorActionPreference = 'Continue'
$genOut = & $exe @ProgramArgs 2>&1 | ForEach-Object { "$_" }
$code = $LASTEXITCODE
$ErrorActionPreference = 'Stop'
$genOut
if ($code -ne 0) { Write-Host "GENERATOR EXIT CODE $code"; exit $code }

$saved = $genOut | Where-Object { $_ -match '^SAVED (.+?\.ispac)' } | Select-Object -First 1
if (($Run.Count -gt 0 -or $Dtproj) -and -not $saved) { Write-Host 'No SAVED line - nothing to run'; exit 2 }
if ($saved) { $ispac = ([regex]::Match($saved, '^SAVED (.+?\.ispac)')).Groups[1].Value }
if ($Run.Count -gt 0) {
  $packages = $Run
  if ($Run.Count -eq 1 -and $Run[0] -eq '*') {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $z = [IO.Compression.ZipFile]::OpenRead($ispac)
    try { $r = New-Object IO.StreamReader($z.GetEntry('@Project.manifest').Open()); $manifest = $r.ReadToEnd(); $r.Close() } finally { $z.Dispose() }
    $packages = [regex]::Matches($manifest, 'SSIS:Package SSIS:Name="([^"]+)"') | ForEach-Object { [Net.WebUtility]::HtmlDecode($_.Groups[1].Value) }
  }
  foreach ($pkg in $packages) {
    Write-Host ''; Write-Host "=== run $pkg"
    $runArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $PSScriptRoot 'run.ps1'), '-Ispac', $ispac, '-Package', $pkg)
    if ($Param.Count -gt 0) { $runArgs += @('-Param', ($Param -join ',')) }   # an empty value would vanish and leave -Param without an argument
    & powershell @runArgs
    if ($LASTEXITCODE -ne 0) { Write-Host '(stopped: later packages not run)'; exit 1 }
  }
}
if ($Dtproj) {
  Write-Host ''; Write-Host '=== dtproj'
  & python -I (Join-Path $PSScriptRoot 'dtproj.py') $ispac $Dtproj --target "SQLServer$Target"
  if ($LASTEXITCODE -ne 0) { exit 1 }
}
exit 0
