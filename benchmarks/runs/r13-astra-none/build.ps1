. .\deps.ps1
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 ($refs | % {"/r:$_"}) Build.cs
if($LASTEXITCODE -eq 0){ .\Build.exe }
