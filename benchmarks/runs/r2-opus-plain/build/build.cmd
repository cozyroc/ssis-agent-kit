@echo off
setlocal
set G=C:\Windows\Microsoft.NET\assembly
"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /out:%~dp0Builder.exe ^
 /r:%G%\GAC_MSIL\Microsoft.SqlServer.ManagedDTS\v4.0_17.0.0.0__89845dcd8080cc91\Microsoft.SqlServer.ManagedDTS.dll ^
 /r:%G%\GAC_MSIL\Microsoft.SqlServer.DTSPipelineWrap\v4.0_17.0.0.0__89845dcd8080cc91\Microsoft.SqlServer.DTSPipelineWrap.dll ^
 /r:%G%\GAC_64\Microsoft.SqlServer.DTSRuntimeWrap\v4.0_17.0.0.0__89845dcd8080cc91\Microsoft.SqlServer.DTSRuntimeWrap.dll ^
 %~dp0Builder.cs || exit /b 1
%~dp0Builder.exe "%~dp0.." SsisCmp_R2_OpusPlain
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Write-Dtproj.ps1" || exit /b 1
