$ErrorActionPreference='Stop'
$root='C:\Windows\Microsoft.NET\assembly\GAC_MSIL'
function Load-Dts($name) {
  $dll=Get-ChildItem "$root\Microsoft.SqlServer.$name\v4.0_17*" -Filter *.dll -Recurse | Select-Object -First 1
  [void][Reflection.Assembly]::LoadFrom($dll.FullName)
}
'ManagedDTS','PipelineHost','DTSPipelineWrap','ForEachFileEnumeratorWrap','FileSystemTask','ExpressionTask','ExecPackageTaskWrap' | ForEach-Object { Load-Dts $_ }

