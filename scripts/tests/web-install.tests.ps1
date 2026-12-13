# Tests a packaged release without touching agent configurations or running the doctor.
param([Parameter(Mandatory)][string]$ZipPath)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$web = Join-Path $PSScriptRoot '..\web-install.ps1'
$temp = Join-Path $env:TEMP "web-install-tests-$([guid]::NewGuid())"
$root = Join-Path $temp 'install root'
$opts = @{ InstallRoot = $root; NoMcp = $true; NoSkill = $true; NoDoctor = $true }

function Assert-File($Name, $Expected) {
  $path = Join-Path $root $Name
  if (!(Test-Path -LiteralPath $path) -or (Get-Content -LiteralPath $path -Raw).Trim() -cne $Expected) {
    throw "Missing or changed: $path"
  }
}
function New-TestZip($Version, $Code) {
  $folder = Join-Path $temp $Version
  [IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path $ZipPath).Path, $folder)
  Set-Content "$folder\VERSION" $Version -Encoding ascii
  Set-Content "$folder\scripts\install.ps1" $Code -Encoding ascii
  [IO.Compression.ZipFile]::CreateFromDirectory($folder, "$folder.zip")
  return "$folder.zip"
}

try {
  New-Item -ItemType Directory -Path "$root\other-tool", "$root\8.8.8" -Force | Out-Null
  Set-Content "$root\sentinel" 'keep'
  Set-Content "$root\other-tool\VERSION" '1.0.0'
  Set-Content "$root\8.8.8\VERSION" '8.8.8'
  & $web @opts -ZipPath $ZipPath
  $kit = Get-ChildItem $root -Directory | Where-Object { Test-Path "$($_.FullName)\lib\SsisKit.cs" }
  if (!$kit) { throw 'release not installed' }
  Assert-File "$($kit.Name)\VERSION" $kit.Name
  $bad = New-TestZip '9.1.0' 'exit 37'
  try { & $web @opts -ZipPath $bad; throw 'registration failure ignored' }
  catch { if ($_.Exception.Message -notmatch 'registration failed \(exit 37\)') { throw } }
  Assert-File "$($kit.Name)\VERSION" $kit.Name
  if (!(Test-Path (Join-Path $kit.FullName 'lib\SsisKit.cs'))) { throw 'previous kit damaged' }

  $upgrade = New-TestZip '9.2.0' 'exit 0'
  & $web @opts -ZipPath $upgrade
  Assert-File '9.2.0\VERSION' '9.2.0'
  if (Test-Path $kit.FullName) { throw 'old kit left behind' }
  & $web @opts -Uninstall
  if (Test-Path "$root\9.2.0") { throw 'uninstall left kit behind' }
  Assert-File 'sentinel' 'keep'
  Assert-File 'other-tool\VERSION' '1.0.0'
  Assert-File '8.8.8\VERSION' '8.8.8'

  $opts.InstallRoot = Join-Path $temp 'empty'
  & $web @opts -ZipPath $ZipPath
  & $web @opts -Uninstall
  if (Test-Path $opts.InstallRoot) { throw 'empty root left behind' }

  # Short (8.3) paths, as on GitHub Actions ($env:TEMP = C:\Users\RUNNER~1\...), must not make cleanup delete the new install.
  $shortDir = Join-Path $temp 'long install root name'
  New-Item -ItemType Directory -Path $shortDir -Force | Out-Null
  $shortPath = (New-Object -ComObject Scripting.FileSystemObject).GetFolder($shortDir).ShortPath
  $opts.InstallRoot = $shortPath
  & $web @opts -ZipPath $ZipPath
  if (-not (Get-ChildItem -LiteralPath $shortDir -Directory | Where-Object { Test-Path "$($_.FullName)\lib\SsisKit.cs" })) {
    throw "short-path install removed itself ($shortPath)"
  }
  & $web @opts -Uninstall
  if (Test-Path -LiteralPath $shortDir) { throw 'short-path root left behind' }
  Write-Host 'web-install ALL OK'
} finally {
  if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Recurse -Force }
}
