param($x)
$r='<bench>\r6-sonnet-plain'; $env:AVGX=$x
& "$r\bin\Build.exe" $r | Out-Null
$o = & 'C:\Program Files\Microsoft SQL Server\170\DTS\Binn\DTExec.exe' /Project "$r\CustomerSales.ispac" /Package Export_TerritorySales.dtsx /Set '\Package.Variables[$Project::LoadDate];2026-10-15' /Set "\Package.Variables[`$Project::ExportFolder];$r\out" 2>&1
"$x => " + (($o | ? { $_ -match 'Description:' } | select -First 2) -join ' | ')
"lines=" + (Get-Content "$r\out\TerritorySales_202610.csv").Count
