. "$PSScriptRoot\common.ps1"
$build = "$Root\build"
$proj  = "$build\proj"
if (Test-Path $proj) { Remove-Item -Recurse -Force $proj }
& "$PSScriptRoot\Proj.exe" "$build\skeleton.ispac" $OutFolder | Out-Null
[IO.Compression.ZipFile]::ExtractToDirectory("$build\skeleton.ispac", $proj)

# project connection manager GUIDs
$projGuid = @{}
foreach ($n in 'Source','Warehouse') {
  $x = Get-Content "$proj\$n.conmgr" -Raw
  $projGuid[$n] = [regex]::Match($x, 'DTS:DTSID="(\{[^}]+\})"').Groups[1].Value
}
# package identity from manifest
$man = Get-Content "$proj\@Project.manifest" -Raw

foreach ($pkgName in 'Stg_Customer','Export_TerritorySales') {
  $x = [IO.File]::ReadAllText("$build\$pkgName.raw.dtsx")
  # strip package-scoped OLEDB connection managers, remember their GUIDs
  $re = [regex]'(?s)\s*<DTS:ConnectionManager\s+DTS:refId="Package\.ConnectionManagers\[(Source|Warehouse)\]".*?</DTS:ConnectionManager>'
  foreach ($m in $re.Matches($x)) {
    $name = $m.Groups[1].Value
    $old = [regex]::Match($m.Value, 'DTS:DTSID="(\{[^}]+\})"').Groups[1].Value
    $x = $x.Replace($old, $projGuid[$name])
  }
  $x = $re.Replace($x, '')
  $x = [regex]::Replace($x, '(?s)\s*<DTS:ConnectionManagers>\s*</DTS:ConnectionManagers>', '')
  # package parameters -> project parameters
  $x = [regex]::Replace($x, '(?s)\s*<DTS:PackageParameters>.*?</DTS:PackageParameters>', '')
  $x = $x.Replace('$Package::', '$Project::')
  $x = $x.Replace('Package.ConnectionManagers[Source]', 'Project.ConnectionManagers[Source]').Replace('Package.ConnectionManagers[Warehouse]', 'Project.ConnectionManagers[Warehouse]')
  # connection manager IDs of data flow components -> project GUID form
  foreach ($n in 'Source','Warehouse') {
    $x = $x.Replace('connectionManagerID="Project.ConnectionManagers[' + $n + ']"', 'connectionManagerID="' + $projGuid[$n] + ':external"')
  }
  # align package ID / VersionGUID with the project manifest
  $mm = [regex]::Match($man, '(?s)<SSIS:PackageMetaData SSIS:Name="' + [regex]::Escape($pkgName) + '\.dtsx">.*?"ID">(\{[^}]+\}).*?"VersionGUID">(\{[^}]+\})')
  $x = [regex]::Replace($x, '(DTS:refId="Package"[^>]*?DTS:DTSID=")\{[^}]+\}', ('${1}' + $mm.Groups[1].Value))
  $x = [regex]::Replace($x, '(DTS:ObjectName="' + $pkgName + '"\s+DTS:ProtectionLevel="0"\s+DTS:VersionGUID=")\{[^}]+\}', ('${1}' + $mm.Groups[2].Value))
  [IO.File]::WriteAllText("$proj\$pkgName.dtsx", $x, (New-Object Text.UTF8Encoding($false)))
}

# assemble ispac
$ispacDir = "$Root\bin\Development"
New-Item -ItemType Directory -Force $ispacDir | Out-Null
$ispac = "$ispacDir\CustomerSales.ispac"
if (Test-Path $ispac) { Remove-Item $ispac }
$zip = [IO.Compression.ZipFile]::Open($ispac, 'Create')
foreach ($f in Get-ChildItem $proj -File) {
  [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $f.FullName, $f.Name)
}
$zip.Dispose()

# project source files in the working folder
foreach ($n in 'Stg_Customer.dtsx','Export_TerritorySales.dtsx','Project.params','Source.conmgr','Warehouse.conmgr') { Copy-Item "$proj\$n" "$Root\$n" -Force }
Copy-Item "$proj\@Project.manifest" "$Root\build\@Project.manifest" -Force
"ispac: $ispac"
