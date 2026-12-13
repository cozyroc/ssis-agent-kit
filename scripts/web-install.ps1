<#
.SYNOPSIS
  Downloads an SSIS Agent Kit release, checks its SHA-256, unpacks it to %LOCALAPPDATA%\ssis-agent-kit\<version> and runs
  its scripts\install.ps1 (skill + MCP server for the agents found, then the doctor). Run it again to upgrade.
.EXAMPLE
  irm https://github.com/cozyroc/ssis-agent-kit/releases/latest/download/web-install.ps1 | iex
.EXAMPLE
  # with options: download first, then run
  irm https://github.com/cozyroc/ssis-agent-kit/releases/latest/download/web-install.ps1 -OutFile web-install.ps1
  powershell -NoProfile -ExecutionPolicy Bypass -File web-install.ps1 -Version 1.0.0 -NoSkill
  powershell -NoProfile -ExecutionPolicy Bypass -File web-install.ps1 -Uninstall
.NOTES
  Never calls exit (safe under iex). Older version folders are deleted when no agent session is still running their MCP server (otherwise on a later run).
#>
param(
  [string]$Version = 'latest',          # e.g. 1.0.0
  [string]$ZipPath = '',                # install from a downloaded zip instead (its .sha256 next to it is checked if present)
  [string]$InstallRoot = (Join-Path $env:LOCALAPPDATA 'ssis-agent-kit'),
  [switch]$Uninstall, [switch]$NoSkill, [switch]$NoMcp, [switch]$NoDoctor
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # Invoke-WebRequest is many times slower with the progress bar in Windows PowerShell
$repoApi = 'https://api.github.com/repos/cozyroc/ssis-agent-kit'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
$flags = @(); foreach ($s in 'NoSkill', 'NoMcp', 'NoDoctor') { if ((Get-Variable $s).Value) { $flags += "-$s" } }

function Test-KitFolder($Path, $ExpectedVersion) {
  if ((Get-Item -LiteralPath $Path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { return $false }
  foreach ($file in 'VERSION', 'SKILL.md', 'lib\SsisKit.cs', 'scripts\install.ps1') {
    if (-not (Test-Path -LiteralPath (Join-Path $Path $file) -PathType Leaf)) { return $false }
  }
  $v = ([string](Get-Content -LiteralPath (Join-Path $Path 'VERSION') -Raw)).Trim()
  return ($v -cmatch '^\d+\.\d+\.\d+([-.][0-9A-Za-z.-]+)?$' -and -not $v.EndsWith('.') -and
          $v -ceq $ExpectedVersion -and (Select-String -LiteralPath (Join-Path $Path 'SKILL.md') -CaseSensitive -Quiet -Pattern '^name: ssis-agent-kit\s*$'))
}

function Installed {
  Get-ChildItem -LiteralPath $InstallRoot -Directory -ErrorAction SilentlyContinue |
    Where-Object { Test-KitFolder $_.FullName $_.Name } | Sort-Object LastWriteTime -Descending
}

function Remove-KitVersion($Folder) {
  # Rename first so a locked server cannot leave a half-deleted installation.
  $goneName = "$($Folder.Name).old-$([guid]::NewGuid())"
  $gone = Join-Path ([IO.Path]::GetDirectoryName($Folder.FullName)) $goneName
  try { Rename-Item -LiteralPath $Folder.FullName -NewName $goneName -ErrorAction Stop }
  catch { Write-Host "kept $($Folder.FullName) for now: $_"; return }
  Remove-Item -LiteralPath $gone -Recurse -Force
}

if ($Uninstall) {
  $versions = @(Installed)
  if (!$versions.Count) { Write-Host "nothing installed under $InstallRoot"; return }
  foreach ($folder in $versions) {
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $folder.FullName 'scripts\install.ps1') -Uninstall @flags
    if ($LASTEXITCODE -ne 0) { throw "SSIS Agent Kit unregistration failed (exit $LASTEXITCODE)" }
  }
  foreach ($folder in $versions) { Remove-KitVersion $folder }
  if (-not (Get-ChildItem -LiteralPath $InstallRoot -Force)) { [IO.Directory]::Delete((Resolve-Path -LiteralPath $InstallRoot).Path) }
  return
}

$tmp = Join-Path $env:TEMP "ssis-agent-kit-dl-$([guid]::NewGuid())"
New-Item -ItemType Directory $tmp | Out-Null
try {
  # 1. get the zip and its checksum
  if ($ZipPath) {
    $zip = (Resolve-Path $ZipPath).Path
    $sumFile = "$zip.sha256"; $expected = if (Test-Path $sumFile) { ((Get-Content $sumFile -TotalCount 1) -split '\s+')[0] } else { $null }
  } else {
    $rel = if ($Version -eq 'latest') { "$repoApi/releases/latest" } else { "$repoApi/releases/tags/v$($Version.TrimStart('v'))" }
    $r = Invoke-RestMethod $rel -Headers @{ 'User-Agent' = 'ssis-agent-kit-installer' }
    $asset = $r.assets | Where-Object { $_.name -like 'ssis-agent-kit-*-win-x64.zip' } | Select-Object -First 1
    $sum = $r.assets | Where-Object { $_.name -eq "$($asset.name).sha256" } | Select-Object -First 1
    if (-not $asset -or -not $sum) { throw "release $($r.tag_name) has no ssis-agent-kit-*-win-x64.zip with a .sha256" }
    $zip = Join-Path $tmp $asset.name
    Write-Host "downloading $($asset.name) ($($r.tag_name))..."
    Invoke-WebRequest $asset.browser_download_url -OutFile $zip -UseBasicParsing -Headers @{ 'User-Agent' = 'ssis-agent-kit-installer' }
    $expected = ((Invoke-RestMethod $sum.browser_download_url -Headers @{ 'User-Agent' = 'ssis-agent-kit-installer' }) -split '\s+')[0]
  }
  if ($expected) {
    $actual = (Get-FileHash $zip -Algorithm SHA256).Hash
    if ($actual -ne $expected.ToUpperInvariant()) { throw "SHA-256 mismatch for $zip - expected $expected, got $actual. Not installing." }
    Write-Host 'checksum OK'
  } else { Write-Host "WARNING: no .sha256 next to $zip - checksum not verified" }

  # 2. unpack to <root>\<version> (a new folder per version: an open agent session may still run the previous server)
  $x = Join-Path $tmp 'x'
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  [IO.Compression.ZipFile]::ExtractToDirectory($zip, $x)
  $ver = (Get-Content -LiteralPath (Join-Path $x 'VERSION') -Raw).Trim()
  if (!(Test-KitFolder $x $ver)) { throw 'Invalid SSIS Agent Kit archive or version' }
  $dir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath((Join-Path $InstallRoot $ver))
  if (Test-Path -LiteralPath $dir) {
    if (!(Test-KitFolder $dir $ver)) { throw "Refusing to register unrelated folder $dir" }
    Write-Host "$ver is already unpacked in $dir - re-registering it"
  }
  else {
    New-Item -ItemType Directory -Force $InstallRoot | Out-Null
    Move-Item -LiteralPath $x -Destination $dir
    Get-ChildItem -LiteralPath $dir -Recurse -File | Unblock-File   # downloaded files carry the internet zone mark
    Write-Host "unpacked SSIS Agent Kit $ver to $dir"
  }
  $dir = (Get-Item -LiteralPath $dir).FullName
} finally { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }

# 3. register the skill and the server, run the doctor
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $dir 'scripts\install.ps1') @flags

if ($LASTEXITCODE -ne 0) { throw "SSIS Agent Kit registration failed (exit $LASTEXITCODE). Previous versions retained." }

# 4. remove older versions only after successful registration
foreach ($old in Installed | Where-Object { $_.Name -cne $ver }) { Remove-KitVersion $old }
# no 'exit': under 'irm ... | iex' it would close the caller's PowerShell window
