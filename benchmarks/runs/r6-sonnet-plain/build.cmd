@echo off
setlocal
set G=C:\Windows\Microsoft.NET\assembly
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%~dp0bin" mkdir "%~dp0bin"
"%CSC%" /nologo /platform:x64 /out:"%~dp0bin\Build.exe" ^
 /r:"%G%\GAC_MSIL\Microsoft.SqlServer.ManagedDTS\v4.0_17.0.0.0__89845dcd8080cc91\Microsoft.SqlServer.ManagedDTS.dll" ^
 /r:"%G%\GAC_MSIL\Microsoft.SqlServer.DTSPipelineWrap\v4.0_17.0.0.0__89845dcd8080cc91\Microsoft.SQLServer.DTSPipelineWrap.dll" ^
 /r:"%G%\GAC_64\Microsoft.SqlServer.DTSRuntimeWrap\v4.0_17.0.0.0__89845dcd8080cc91\Microsoft.SqlServer.DTSRuntimeWrap.dll" ^
 "%~dp0Build.cs" || exit /b 1
"%~dp0bin\Build.exe" "%~dp0."
