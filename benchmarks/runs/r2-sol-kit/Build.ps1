# Compile the shared SSIS kit and Build.cs with the .NET SDK Roslyn compiler.
# The generator targets .NET Framework so it can load the installed SSIS runtime.
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $kit = Join-Path $PSScriptRoot '..\kit'
    $sdkVersion = & dotnet --version
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    $compiler = Join-Path (Split-Path (Get-Command dotnet.exe).Source) "sdk\$sdkVersion\Roslyn\bincore\csc.dll"
    $framework = "${env:ProgramFiles(x86)}\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8"
    $gac = Join-Path $env:WINDIR 'Microsoft.NET\assembly'
    $ssisVersion = 'v4.0_17.0.0.0__89845dcd8080cc91'
    $references = @(
        "$framework\mscorlib.dll",
        "$framework\System.dll",
        "$framework\System.Core.dll",
        "$framework\System.Xml.dll",
        "$gac\GAC_MSIL\Microsoft.SqlServer.ManagedDTS\$ssisVersion\Microsoft.SqlServer.ManagedDTS.dll",
        "$gac\GAC_MSIL\Microsoft.SqlServer.DTSPipelineWrap\$ssisVersion\Microsoft.SqlServer.DTSPipelineWrap.dll",
        "$gac\GAC_64\Microsoft.SqlServer.DTSRuntimeWrap\$ssisVersion\Microsoft.SqlServer.DTSRuntimeWrap.dll"
    )
    New-Item -ItemType Directory -Force obj | Out-Null
    $compilerArgs = $references | ForEach-Object { "/reference:$_" }
    & dotnet $compiler /noconfig /nostdlib+ /nologo /platform:x64 /runtimemetadataversion:v4.0.30319 /out:obj\Build.exe @compilerArgs "$kit\lib\SsisKit.cs" Build.cs
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    & .\obj\Build.exe
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    & python -I "$kit\scripts\dtproj.py" CustomerSales.ispac .
    exit $LASTEXITCODE
} finally {
    Pop-Location
}

