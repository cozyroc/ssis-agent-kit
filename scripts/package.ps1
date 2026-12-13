<#
.SYNOPSIS
  Builds the release zip: the skill (SKILL.md, ref, lib, scripts, examples), the prebuilt MCP server in mcp\bin, licenses and
  third-party notices, plus a .sha256 file and the web installer, in -OutDir. Used by .github/workflows/release.yml.
.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File scripts\package.ps1 -Version 1.0.0
  -> out\release\ssis-agent-kit-1.0.0-win-x64.zip, .zip.sha256, web-install.ps1
.NOTES
  Needs git (the zip holds tracked files only, so local build output never ships) and the .NET SDK.
  After the build the server is started once and must list its tools (a smoke test).
#>
param(
  [Parameter(Mandatory = $true)][ValidatePattern('^\d+\.\d+\.\d+([-.][0-9A-Za-z.-]+)?$')][string]$Version,
  [string]$OutDir = ''
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (-not $OutDir) { $OutDir = Join-Path $repo 'out\release' }
New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path
$name = "ssis-agent-kit-$Version-win-x64"
$stage = Join-Path $env:TEMP "ssis-agent-kit-stage-$PID"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory $stage | Out-Null
try {
  # 1. the kit: tracked files only
  Push-Location $repo
  try { $files = @(& git ls-files -- SKILL.md ref README.md CHANGELOG.md LICENSE licenses lib scripts examples ':(exclude)scripts/tests') } finally { Pop-Location }
  if ($LASTEXITCODE -ne 0 -or $files.Count -eq 0) { throw 'git ls-files failed - run from a git checkout' }
  foreach ($f in $files) {
    $to = Join-Path $stage $f
    New-Item -ItemType Directory -Force (Split-Path $to) | Out-Null
    Copy-Item (Join-Path $repo $f) $to
  }
  Set-Content (Join-Path $stage 'VERSION') $Version -Encoding ascii

  # 2. the MCP server, built for this version
  $bin = Join-Path $stage 'mcp\bin'
  $proj = Join-Path $repo 'mcp\SsisKit.Mcp\SsisKit.Mcp.csproj'
  Write-Host "building the MCP server $Version..."
  & dotnet build $proj -c Release -nologo -v q "-p:Version=$Version" -o $bin
  if ($LASTEXITCODE -ne 0) { throw 'MCP build failed' }
  Get-ChildItem $bin -Include *.pdb, *.xml -Recurse | Remove-Item
  $exe = Join-Path $bin 'ssis-agent-kit-mcp.exe'

  # 3. smoke test: the server starts, says its version and lists its tools over stdio
  $psi = New-Object Diagnostics.ProcessStartInfo $exe
  $psi.UseShellExecute = $false; $psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
  $p = [Diagnostics.Process]::Start($psi)
  try {
    $p.StandardInput.WriteLine('{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"package-smoke","version":"1"}}}')
    $init = $p.StandardOutput.ReadLine() | ConvertFrom-Json
    $p.StandardInput.WriteLine('{"jsonrpc":"2.0","method":"notifications/initialized"}')
    $p.StandardInput.WriteLine('{"jsonrpc":"2.0","id":2,"method":"tools/list"}')
    $tools = @(($p.StandardOutput.ReadLine() | ConvertFrom-Json).result.tools | ForEach-Object { $_.name })
  } finally { if (-not $p.HasExited) { $p.Kill() } }
  if ($init.result.serverInfo.version -ne $Version) { throw "smoke test: server reports version '$($init.result.serverInfo.version)', expected $Version" }
  if ($tools.Count -lt 8 -or $tools -notcontains 'ssis_build') { throw "smoke test: unexpected tool list: $($tools -join ', ')" }
  Write-Host "smoke test: $($init.result.serverInfo.name) $($init.result.serverInfo.version), $($tools.Count) tools"

  # 4. third-party notices for the DLLs that ship in mcp\bin (from the NuGet packages the build restored)
  $assets = Get-Content (Join-Path $repo 'mcp\SsisKit.Mcp\obj\project.assets.json') -Raw | ConvertFrom-Json
  $nuget = $assets.project.restore.packagesPath
  $shipped = @(Get-ChildItem $bin -Filter *.dll | ForEach-Object Name)
  $n = New-Object Text.StringBuilder
  [void]$n.AppendLine('SSIS Agent Kit - third-party notices')
  [void]$n.AppendLine('')
  [void]$n.AppendLine('The MCP server in mcp\bin includes the following NuGet packages. Their license texts follow the list.')
  [void]$n.AppendLine('')
  $licenses = @{}
  foreach ($prop in $assets.libraries.PSObject.Properties) {
    if ($prop.Value.type -ne 'package') { continue }
    $id, $ver = $prop.Name.Split('/')
    $dlls = @($prop.Value.files | Where-Object { $_ -like 'lib/*.dll' } | ForEach-Object { Split-Path $_ -Leaf } | Where-Object { $shipped -contains $_ } | Select-Object -Unique)
    if ($dlls.Count -eq 0) { continue }   # build-time only (reference assemblies, analyzers)
    $nuspec = [xml](Get-Content (Join-Path $nuget ($prop.Value.path + '\' + $id.ToLowerInvariant() + '.nuspec')) -Raw -Encoding UTF8)
    $md = $nuspec.package.metadata
    $lic = if ($md.license -and $md.license.type -eq 'expression') { $md.license.'#text' } elseif ($md.licenseUrl) { $md.licenseUrl } else { 'see package' }
    $licenses[$lic] = $true
    [void]$n.AppendLine("$id $ver")
    [void]$n.AppendLine("  License: $lic")
    if ($md.copyright) { [void]$n.AppendLine("  $($md.copyright)") }
    if ($md.projectUrl) { [void]$n.AppendLine("  $($md.projectUrl)") }
    [void]$n.AppendLine("  Files: $($dlls -join ', ')")
    [void]$n.AppendLine('')
  }
  $unknown = @($licenses.Keys | Where-Object { $_ -notin 'MIT', 'Apache-2.0' -and $_ -notmatch 'github.com/(Microsoft|dotnet)/' })
  if ($unknown) { throw "add the license text for: $($unknown -join ', ')" }
  [void]$n.AppendLine('=' * 78); [void]$n.AppendLine('MIT License (packages marked MIT; copyright as listed above)'); [void]$n.AppendLine('')
  $mit = (Get-Content (Join-Path $repo 'LICENSE') -Raw) -replace '(?m)^Copyright \(c\).*$', 'Copyright (c) <copyright holders as listed above>'
  [void]$n.AppendLine($mit.Trim()); [void]$n.AppendLine('')
  if ($licenses.ContainsKey('Apache-2.0')) {
    [void]$n.AppendLine('=' * 78); [void]$n.AppendLine('Apache License 2.0 (packages marked Apache-2.0)'); [void]$n.AppendLine('')
    [void]$n.AppendLine((Get-Content (Join-Path $repo 'licenses\Apache-2.0.txt') -Raw).Trim())
  }
  Set-Content (Join-Path $stage 'THIRD-PARTY-NOTICES.txt') $n.ToString() -Encoding utf8

  # 5. zip, checksum, web installer
  $zip = Join-Path $OutDir "$name.zip"
  if (Test-Path $zip) { Remove-Item $zip }
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  [IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
  $hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
  Set-Content "$zip.sha256" "$hash  $name.zip" -Encoding ascii
  Copy-Item (Join-Path $repo 'scripts\web-install.ps1') (Join-Path $OutDir 'web-install.ps1') -Force
  Write-Host ("{0} ({1:N1} MB)  sha256 {2}" -f $zip, ((Get-Item $zip).Length / 1MB), $hash)
} finally { Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue }
