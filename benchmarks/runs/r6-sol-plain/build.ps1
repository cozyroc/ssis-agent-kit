$ErrorActionPreference='Stop'
$assemblyNames='ManagedDTS','DTSPipelineWrap','DTSRuntimeWrap'
$refs=foreach($n in $assemblyNames) {
 Get-ChildItem "C:\Windows\Microsoft.NET\assembly\GAC*\Microsoft.SqlServer.$n\v4.0_17*\*.dll" | sort FullName -Descending | select -First 1 -ExpandProperty FullName
}
& C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /platform:x64 /reference:System.Core.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll ($refs | % {"/reference:$_"}) Build.cs
if($LASTEXITCODE){exit $LASTEXITCODE}
.\Build.exe
exit $LASTEXITCODE

