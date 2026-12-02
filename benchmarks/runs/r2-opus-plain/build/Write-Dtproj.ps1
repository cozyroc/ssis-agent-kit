# Extracts the built .ispac into the project folder and writes CustomerSales.dtproj around its manifest.
param([string]$Root = (Resolve-Path "$PSScriptRoot\..").Path)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$ispac = Join-Path $Root 'bin\CustomerSales.ispac'
$zip = [System.IO.Compression.ZipFile]::OpenRead($ispac)
$manifest = $null
try {
    foreach ($e in $zip.Entries) {
        if ($e.FullName -match '\.(dtsx|conmgr|params)$') {
            [System.IO.Compression.ZipFileExtensions]::ExtractToFile($e, (Join-Path $Root $e.FullName), $true)
        }
        if ($e.FullName -eq '@Project.manifest') {
            $r = New-Object System.IO.StreamReader($e.Open()); $manifest = $r.ReadToEnd(); $r.Close()
        }
    }
} finally { $zip.Dispose() }

$dtproj = @"
<?xml version="1.0" encoding="utf-8"?>
<Project xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
  <DeploymentModel>Project</DeploymentModel>
  <ProductVersion>17.0</ProductVersion>
  <SchemaVersion>9.0.1.0</SchemaVersion>
  <Database>
    <Name>CustomerSales.database</Name>
    <FullPath>CustomerSales.database</FullPath>
  </Database>
  <DataSources />
  <DataSourceViews />
  <DeploymentModelSpecificContent>
    <Manifest>
$manifest
    </Manifest>
  </DeploymentModelSpecificContent>
  <ServerProjectVersion>1</ServerProjectVersion>
  <ProtectionLevel>DontSaveSensitive</ProtectionLevel>
  <Configurations>
    <Configuration>
      <Name>Development</Name>
      <Options>
        <OutputPath>bin\Development</OutputPath>
        <ConnectionMappings />
        <ConnectionProviderMappings />
        <ConnectionSecurityMappings />
        <DatabaseStorageLocations />
        <TargetServerVersion>SQLServer2025</TargetServerVersion>
        <ParameterConfigurationValues />
      </Options>
    </Configuration>
  </Configurations>
</Project>
"@
[System.IO.File]::WriteAllText((Join-Path $Root 'CustomerSales.dtproj'), $dtproj, (New-Object System.Text.UTF8Encoding($false)))
$db = "<Database xmlns=`"http://schemas.microsoft.com/analysisservices/2003/engine`">`r`n  <ID>CustomerSales</ID>`r`n  <Name>CustomerSales</Name>`r`n</Database>`r`n"
[System.IO.File]::WriteAllText((Join-Path $Root 'CustomerSales.database'), $db, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "Wrote $Root\CustomerSales.dtproj"
