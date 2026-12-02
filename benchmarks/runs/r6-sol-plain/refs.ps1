foreach($n in 'ManagedDTS','DTSPipelineWrap','DTSRuntimeWrap','SQLTaskConnectionsWrap') {
 $p=Get-ChildItem "C:\Windows\Microsoft.NET\assembly\GAC_MSIL\Microsoft.SqlServer.$n\v4.0_17*" -Recurse -Filter *.dll | select -First 1
 if($p){[void][Reflection.Assembly]::LoadFrom($p.FullName)}
}
