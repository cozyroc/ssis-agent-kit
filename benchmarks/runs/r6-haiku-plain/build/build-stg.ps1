. "$PSScriptRoot\common.ps1"

$pkg = New-Object Microsoft.SqlServer.Dts.Runtime.Package
$pkg.Name = 'Stg_Customer'
$pkg.ProtectionLevel = [Microsoft.SqlServer.Dts.Runtime.DTSProtectionLevel]::DontSaveSensitive

$cmSrc = $pkg.Connections.Add('OLEDB'); $cmSrc.Name = 'Source';    $cmSrc.ConnectionString = $SrcCS
$cmWh  = $pkg.Connections.Add('OLEDB'); $cmWh.Name  = 'Warehouse'; $cmWh.ConnectionString  = $WhCS

[void]$pkg.Variables.Add('RowsLoaded', $false, 'User', [int]0)
[void]$pkg.Variables.Add('RowsRejected', $false, 'User', [int]0)

# 1. Truncate staging
$t1 = $pkg.Executables.Add('Microsoft.ExecuteSQLTask')
$t1.Name = 'Truncate staging'
$s1 = $t1.InnerObject
$s1.Connection = $cmWh.ID
$s1.SqlStatementSource = 'TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;'

# 2. Data flow
$dft = $pkg.Executables.Add('STOCK:PipelineTask')
$dft.Name = 'Load customers'
$th = [Microsoft.SqlServer.Dts.Runtime.TaskHost]$dft
$df = $th.InnerObject

$src = Add-Comp $df 'Microsoft.OLEDBSource' 'Customer source'
Set-Conn $src $cmSrc
$src.W.SetComponentProperty('AccessMode', 2)
$src.W.SetComponentProperty('SqlCommand', 'SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID, p.FirstName, p.LastName, e.EmailAddress FROM Sales.Customer AS c INNER JOIN Person.Person AS p ON p.BusinessEntityID = c.PersonID LEFT JOIN Person.EmailAddress AS e ON e.BusinessEntityID = p.BusinessEntityID')
Refresh-Meta $src

$dc = Add-Comp $df 'Microsoft.DerivedColumn' 'Derive columns'
[void](Connect-Path $df (Get-Out $src.Meta 'OLE DB Source Output') $dc.Meta.InputCollection[0])
$dcOut = $dc.Meta.OutputCollection[0]
$exprs = [ordered]@{
  'FullName'     = @(130, 110, 0, 0, 'UPPER(TRIM([LastName])) + ", " + TRIM([FirstName])')
  'CustomerType' = @(130, 10, 0, 0, 'ISNULL([StoreID]) ? "Individual" : "Store"')
  'EmailDomain'  = @(130, 50, 0, 0, 'ISNULL([EmailAddress]) ? "(none)" : LOWER(SUBSTRING([EmailAddress], FINDSTRING([EmailAddress], "@", 1) + 1, LEN([EmailAddress]) - FINDSTRING([EmailAddress], "@", 1)))')
  'LoadDate'     = @(133, 0, 0, 0, '(DT_DBDATE)$Project::LoadDate')
  'RejectReason' = @(130, 50, 0, 0, '"Missing TerritoryID"')
}
foreach ($k in $exprs.Keys) {
  $v = $exprs[$k]
  $oc = $dcOut.OutputColumnCollection.New()
  $oc.Name = $k
  Set-DT $oc $v[0] $v[1] $v[2] $v[3]
  Set-CP $oc 'Expression' $v[4]
  Set-CP $oc 'FriendlyExpression' $v[4]
}

$cs = Add-Comp $df 'Microsoft.ConditionalSplit' 'Split missing territory'
[void](Connect-Path $df $dcOut $cs.Meta.InputCollection[0])
$rej = $cs.Meta.OutputCollection.New()
$rej.Name = 'Missing TerritoryID'
Set-CP $rej 'Expression' 'ISNULL([TerritoryID])'
Set-CP $rej 'EvaluationOrder' 0
$cs.W.ReinitializeMetaData()
$defOut = $null
foreach ($o in $cs.Meta.OutputCollection) { if ($o.IsDefaultOut) { $defOut = $o } }

$rc1 = Add-Comp $df 'Microsoft.RowCount' 'Count loaded'
$rc1.W.SetComponentProperty('VariableName', 'User::RowsLoaded')
[void](Connect-Path $df $defOut $rc1.Meta.InputCollection[0])

$rc2 = Add-Comp $df 'Microsoft.RowCount' 'Count rejected'
$rc2.W.SetComponentProperty('VariableName', 'User::RowsRejected')
[void](Connect-Path $df (Get-Out $cs.Meta 'Missing TerritoryID') $rc2.Meta.InputCollection[0])

$dstCust = Add-Comp $df 'Microsoft.OLEDBDestination' 'stg.Customer'
Set-Conn $dstCust $cmWh
$dstCust.W.SetComponentProperty('AccessMode', 0)
$dstCust.W.SetComponentProperty('OpenRowset', '[stg].[Customer]')
[void](Connect-Path $df (Get-Out $rc1.Meta 'RowCount Output') $dstCust.Meta.InputCollection[0])
Refresh-Meta $dstCust
Map-Inputs $dstCust

$dstRej = Add-Comp $df 'Microsoft.OLEDBDestination' 'stg.CustomerReject'
Set-Conn $dstRej $cmWh
$dstRej.W.SetComponentProperty('AccessMode', 0)
$dstRej.W.SetComponentProperty('OpenRowset', '[stg].[CustomerReject]')
[void](Connect-Path $df (Get-Out $rc2.Meta 'RowCount Output') $dstRej.Meta.InputCollection[0])
Refresh-Meta $dstRej
Map-Inputs $dstRej

# 3. Log run
$t2 = $pkg.Executables.Add('Microsoft.ExecuteSQLTask')
$t2.Name = 'Log package run'
$s2 = $t2.InnerObject
$s2.Connection = $cmWh.ID
$s2.SqlStatementSource = 'SELECT 1'
$t2.PropertyExpressions | Get-Member | Select-Object -ExpandProperty Name | Out-Host
$t2.PropertyExpressions.GetType().Assembly.FullName | Out-Host

[void]$pkg.PrecedenceConstraints.Add($t1, $dft)
[void]$pkg.PrecedenceConstraints.Add($dft, $t2)

$app = New-Object Microsoft.SqlServer.Dts.Runtime.Application
New-Item -ItemType Directory -Force -Path $Raw | Out-Null
$app.SaveToXml((Join-Path $Raw 'Stg_Customer.dtsx'), $pkg, $null)
"saved"
