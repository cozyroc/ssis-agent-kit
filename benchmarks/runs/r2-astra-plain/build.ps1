$refs = 'ManagedDTS','DTSPipelineWrap','DTSRuntimeWrap' | % { (Get-ChildItem "C:/Windows/Microsoft.NET/assembly/GAC_*/Microsoft.SqlServer.$_/v4.0_17*/*.dll")[0].FullName }
& "$env:windir/Microsoft.NET/Framework64/v4.0.30319/csc.exe" /debug /nologo /platform:x64 ($refs | % { "/r:$_" }) Build.cs
if ($LASTEXITCODE -eq 0) { ./Build.exe }

