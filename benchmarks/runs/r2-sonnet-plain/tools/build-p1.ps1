. "$PSScriptRoot\common.ps1"
$pkg = New-Object Microsoft.SqlServer.Dts.Runtime.Package
$pkg.Name = 'Stg_Customer'
$pkg.ProtectionLevel = [Microsoft.SqlServer.Dts.Runtime.DTSProtectionLevel]::DontSaveSensitive
$p = $pkg.Parameters.Add('LoadDate', [TypeCode]::DateTime); $p.Value = [datetime]'2026-11-01'
$p = $pkg.Parameters.Add('ExportFolder', [TypeCode]::String); $p.Value = $OutFolder
$cmS = New-OleDbCm $pkg 'Source' $ConnStrSource
$cmW = New-OleDbCm $pkg 'Warehouse' $ConnStrWH
[void]$pkg.Variables.Add('RowsLoaded', $false, 'User', 0)
[void]$pkg.Variables.Add('RowsRejected', $false, 'User', 0)

# 1. truncate
$t1 = [Microsoft.SqlServer.Dts.Runtime.TaskHost]$pkg.Executables.Add('STOCK:SQLTask')
$t1.Name = 'Truncate staging tables'
$t1.Properties['Connection'].SetValue($t1, $cmW.ID)
$t1.Properties['SqlStatementSource'].SetValue($t1, 'TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;')

# 2. data flow
$dft = [Microsoft.SqlServer.Dts.Runtime.TaskHost]$pkg.Executables.Add('STOCK:PipelineTask')
$dft.Name = 'Load Customer'
$pipe = $dft.InnerObject

$src = Add-Comp $pipe 'OLE DB Source' 'Customer Source'
Set-Conn $src $cmS
$src.Inst.SetComponentProperty('AccessMode', 2)
$sql = "SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID, p.FirstName, p.LastName, e.EmailAddress`r`nFROM Sales.Customer AS c`r`nJOIN Person.Person AS p ON c.PersonID = p.BusinessEntityID`r`nLEFT JOIN Person.EmailAddress AS e ON e.BusinessEntityID = p.BusinessEntityID"
$src.Inst.SetComponentProperty('SqlCommand', $sql)
Reinit $src

$der = Add-Comp $pipe 'Derived Column' 'Derive Customer Columns'
Connect $pipe $src 0 $der
Use-Cols $der $null
Add-DerivedCol $der 'FullName' 'UPPER(TRIM({LastName})) + ", " + TRIM({FirstName})' $DT.WSTR 110 0 0 0
Add-DerivedCol $der 'CustomerType' 'ISNULL({StoreID}) ? "Individual" : "Store"' $DT.WSTR 10 0 0 0
Add-DerivedCol $der 'EmailDomain' 'ISNULL({EmailAddress}) ? "(none)" : LOWER(SUBSTRING({EmailAddress}, FINDSTRING({EmailAddress}, "@", 1) + 1, 50))' $DT.WSTR 50 0 0 0
Add-DerivedCol $der 'LoadDate' '(DT_DBDATE)@[$Package::LoadDate]' $DT.DBDATE 0 0 0 0

$spl = Add-Comp $pipe 'Conditional Split' 'Split Missing Territory'
Connect $pipe $der 0 $spl
Use-Cols $spl $null
$defOut = $spl.Md.OutputCollection[0]
$rejOut = $spl.Inst.InsertOutput(1, $defOut.ID)
$rejOut.Name = 'Missing TerritoryID'
$tl = Lineage $spl 'TerritoryID'
$rejOut.CustomPropertyCollection['Expression'].Value = "ISNULL(#{$tl})"
$rejOut.CustomPropertyCollection['FriendlyExpression'].Value = 'ISNULL(TerritoryID)'
$rejOut.CustomPropertyCollection['EvaluationOrder'].Value = 0
$defOut.Name = 'Loaded'

# reject branch
$rd = Add-Comp $pipe 'Derived Column' 'Add Reject Reason'
Connect $pipe $spl $rejOut $rd
Use-Cols $rd $null
Add-DerivedCol $rd 'RejectReason' '"Missing TerritoryID"' $DT.WSTR 50 0 0 0
$rc1 = Add-Comp $pipe 'Row Count' 'Count Rejected'
Connect $pipe $rd 0 $rc1
$rc1.Inst.SetComponentProperty('VariableName', 'User::RowsRejected')
$dr = Add-Comp $pipe 'OLE DB Destination' 'Insert CustomerReject'
Connect $pipe $rc1 0 $dr
Set-Conn $dr $cmW
$dr.Inst.SetComponentProperty('AccessMode', 3)
$dr.Inst.SetComponentProperty('OpenRowset', '[stg].[CustomerReject]')
Reinit $dr
Map-Dest $dr @{ CustomerID='CustomerID'; RejectReason='RejectReason'; LoadDate='LoadDate' }

# loaded branch
$rc2 = Add-Comp $pipe 'Row Count' 'Count Loaded'
Connect $pipe $spl $defOut $rc2
$rc2.Inst.SetComponentProperty('VariableName', 'User::RowsLoaded')
$dl = Add-Comp $pipe 'OLE DB Destination' 'Insert Customer'
Connect $pipe $rc2 0 $dl
Set-Conn $dl $cmW
$dl.Inst.SetComponentProperty('AccessMode', 3)
$dl.Inst.SetComponentProperty('OpenRowset', '[stg].[Customer]')
Reinit $dl
Map-Dest $dl @{ CustomerID='CustomerID'; AccountNumber='AccountNumber'; FullName='FullName'; CustomerType='CustomerType'; TerritoryID='TerritoryID'; EmailDomain='EmailDomain'; LoadDate='LoadDate' }

# 3. log
$t3 = [Microsoft.SqlServer.Dts.Runtime.TaskHost]$pkg.Executables.Add('STOCK:SQLTask')
$t3.Name = 'Log package run'
$t3.Properties['Connection'].SetValue($t3, $cmW.ID)
$t3.Properties['SqlStatementSource'].SetValue($t3, 'SELECT 1')
$expr = '"INSERT etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N''" + @[System::PackageName] + "'', ''" + SUBSTRING((DT_WSTR, 30)(DT_DBDATE)@[$Package::LoadDate], 1, 10) + "'', " + (DT_WSTR, 12)@[User::RowsLoaded] + ", " + (DT_WSTR, 12)@[User::RowsRejected] + ")"'
$expr = $expr.Replace("''", "'")
$t3.SetExpression('SqlStatementSource', $expr)

[void]$pkg.PrecedenceConstraints.Add($t1, $dft)
[void]$pkg.PrecedenceConstraints.Add($dft, $t3)
New-Item -ItemType Directory -Force "$Root\build" | Out-Null
$app.SaveToXml("$Root\build\Stg_Customer.raw.dtsx", $pkg, $null)
"saved"

