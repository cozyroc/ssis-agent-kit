$ErrorActionPreference='Stop'
$refs=@('ManagedDTS','DTSPipelineWrap','DTSRuntimeWrap')|% {(Get-ChildItem "C:/Windows/Microsoft.NET/assembly/GAC_*/Microsoft.SqlServer.$_/v4.0_17*/*.dll").FullName}
& C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe /platform:x64 /nologo /out:build.exe ($refs|where {$_ -notmatch "GAC_32"}|% {"/r:$_"}) build.cs
if($LASTEXITCODE -eq 0){ .\build.exe }


