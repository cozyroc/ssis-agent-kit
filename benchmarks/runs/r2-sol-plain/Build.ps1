$ErrorActionPreference='Stop'
$leaf='v4.0_17.0.0.0__89845dcd8080cc91'
$g="$env:windir\Microsoft.NET\assembly"
$refs=foreach($n in 'ManagedDTS','DTSPipelineWrap','PipelineHost','DTSRuntimeWrap'){
  Get-ChildItem "$g\GAC_MSIL\Microsoft.SqlServer.$n\$leaf\*.dll","$g\GAC_64\Microsoft.SqlServer.$n\$leaf\*.dll" -ErrorAction SilentlyContinue | ForEach-Object { '/r:'+$_.FullName }
}
& "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 $refs /out:Build.exe Build.cs
if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
& .\Build.exe @args
if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead((Join-Path $pwd 'CustomerSales.ispac'))
try {
    foreach ($entry in $archive.Entries) {
        if ($entry.Name -match '\.(dtsx|conmgr|params)$') {
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $pwd $entry.Name), $true)
        }
    }
    $reader = [IO.StreamReader]::new($archive.GetEntry('@Project.manifest').Open())
    try { $manifest = ([xml]$reader.ReadToEnd()).DocumentElement.OuterXml }
    finally { $reader.Dispose() }
} finally { $archive.Dispose() }
@"
<?xml version="1.0" encoding="utf-8"?>
<Project xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
  <DeploymentModel>Project</DeploymentModel>
  <ProductVersion>17.0.0.0</ProductVersion>
  <SchemaVersion>9.0.1.0</SchemaVersion>
  <State>$([Convert]::ToBase64String([byte[]](0,0,0,0)))</State>
  <Database>
    <Name>CustomerSales.database</Name>
    <FullPath>CustomerSales.database</FullPath>
  </Database>
  <DeploymentModelSpecificContent>
    <Manifest>
$manifest
    </Manifest>
  </DeploymentModelSpecificContent>
  <ControlFlowParts />
  <Miscellaneous />
  <Configurations>
    <Configuration>
      <Name>Development</Name>
      <Options>
        <OutputPath>bin\Development</OutputPath>
        <TargetServerVersion>SQLServer2025</TargetServerVersion>
      </Options>
    </Configuration>
  </Configurations>
</Project>
"@ | Set-Content -Encoding UTF8 CustomerSales.dtproj

