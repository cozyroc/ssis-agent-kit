$ErrorActionPreference='Stop'
$refs = foreach ($name in 'ManagedDTS','DTSRuntimeWrap','DTSPipelineWrap','ExecPackageTaskWrap','ForEachFileEnumeratorWrap','FileSystemTask','ExpressionTask') {
 (Get-ChildItem "C:\Windows\Microsoft.NET\assembly\GAC_*\Microsoft.SqlServer.$name\v4.0_17*\*.dll").FullName
}
$refs = $refs | ? { $_ -notmatch "GAC_32" }
foreach($ref in $refs){[Reflection.Assembly]::LoadFrom($ref) | Out-Null}
