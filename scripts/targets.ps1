# Dot-sourced by build.ps1, run.ps1 and doctor.ps1: which SSIS versions are installed, and the default target.
$SsisTargets = [ordered]@{ '2016' = 13; '2017' = 14; '2019' = 15; '2022' = 16; '2025' = 17 }

function Test-SsisAssemblies([int]$major) {   # the three files build.ps1 and the MCP server compile against
  $gac = 'C:\Windows\Microsoft.NET\assembly'; $ver = "v4.0_$major.0.0.0__89845dcd8080cc91"
  (Test-Path "$gac\GAC_MSIL\Microsoft.SqlServer.ManagedDTS\$ver\Microsoft.SqlServer.ManagedDTS.dll") -and
    (Test-Path "$gac\GAC_MSIL\Microsoft.SqlServer.DTSPipelineWrap\$ver\Microsoft.SqlServer.DTSPipelineWrap.dll") -and
    (Test-Path "$gac\GAC_64\Microsoft.SqlServer.DTSRuntimeWrap\$ver\Microsoft.SqlServer.DTSRuntimeWrap.dll")
}
function Test-SsisDtexec([int]$major) { Test-Path "C:\Program Files\Microsoft SQL Server\${major}0\DTS\Binn\DTExec.exe" }

# The newest SQL Server version whose SSIS can build and run (assemblies + dtexec), else the newest that can build, else 2025.
function Get-SsisDefaultTarget {
  $years = @($SsisTargets.Keys); [array]::Reverse($years)
  foreach ($y in $years) { if ((Test-SsisAssemblies $SsisTargets[$y]) -and (Test-SsisDtexec $SsisTargets[$y])) { return $y } }
  foreach ($y in $years) { if (Test-SsisAssemblies $SsisTargets[$y]) { return $y } }
  '2025'
}
