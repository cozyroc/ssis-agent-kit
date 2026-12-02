$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$gac = 'C:\Windows\Microsoft.NET\assembly'
$references = foreach ($name in 'ManagedDTS','PipelineHost','DTSPipelineWrap','DTSRuntimeWrap','ForEachFileEnumeratorWrap','FileSystemTask','ExpressionTask','ExecPackageTaskWrap','SQLTask') {
    $assembly = Get-ChildItem "$gac\GAC_MSIL\Microsoft.SqlServer.$name\v4.0_17*","$gac\GAC_64\Microsoft.SqlServer.$name\v4.0_17*" -Filter *.dll -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
    if (!$assembly) { throw "SSIS 17 assembly missing: $name" }
    "/reference:$($assembly.FullName)"
}
& "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /out:Build.exe $references Build.cs
if ($LASTEXITCODE) { exit $LASTEXITCODE }
& .\Build.exe
exit $LASTEXITCODE
