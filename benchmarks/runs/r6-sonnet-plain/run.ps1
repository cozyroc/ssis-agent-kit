$r='<bench>\r6-sonnet-plain'
& "$r\build.cmd" 2>&1 | Select-String -NotMatch '^\s|^==' | select -First 15
python -I -X utf8 <bench>\shared\acceptance.py --ispac $r\CustomerSales.ispac --dtproj $r\CustomerSales.dtproj --warehouse SsisCmp_R6_Sonnet --export-folder $r\out 2>&1 | Select-String -NotMatch '^PASS'
