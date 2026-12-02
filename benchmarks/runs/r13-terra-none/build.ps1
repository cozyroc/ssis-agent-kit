$ErrorActionPreference = 'Stop'
[Reflection.Assembly]::Load('Microsoft.SqlServer.ManagedDTS, Version=17.0.0.0, Culture=neutral, PublicKeyToken=89845dcd8080cc91') | Out-Null
$app = New-Object Microsoft.SqlServer.Dts.Runtime.Application
$project = [Microsoft.SqlServer.Dts.Runtime.Project]::CreateProject()
$project.Name = 'OrderIngest'
$project.TargetServerVersion = 'SQLServer2025'
foreach ($name in 'ImportFolder','ArchiveFolder') { $parameter = $project.Parameters.Add($name, [TypeCode]::String); $parameter.Value = '' }
function Add-Connection($package) {
  $c = $package.Connections.Add('OLEDB'); $c.Name = 'Warehouse'
  $c.ConnectionString = 'Provider=MSOLEDBSQL;Data Source=localhost;Initial Catalog=SsisCmp_r13_terra61low_none;Integrated Security=SSPI;Trust Server Certificate=True;'
  return $c
}
$batch = New-Object Microsoft.SqlServer.Dts.Runtime.Package
$batch.Name = 'Batch'
$bp = $batch.Parameters.Add('BatchNo',[TypeCode]::Int32); $bp.Value = 0
$c = Add-Connection $batch
$t = $batch.Executables.Add('STOCK:SQLTask'); $t.Name = 'Insert batch'
$t.InnerObject.Connection = $c.ID
$t.InnerObject.SqlStatementSource = "INSERT dbo.BatchLog (BatchNo, Kind) VALUES (0, 'batch')"
$t.SetExpression('SqlStatementSource', '"INSERT dbo.BatchLog (BatchNo, Kind) VALUES (" + (DT_WSTR, 12) @[$Package::BatchNo] + ", ''batch'')"')
$main = New-Object Microsoft.SqlServer.Dts.Runtime.Package
$main.Name = 'Main'
$c = Add-Connection $main
$t = $main.Executables.Add('STOCK:SQLTask'); $t.Name = 'Clear tables'
$t.InnerObject.Connection = $c.ID
$t.InnerObject.SqlStatementSource = 'DELETE FROM dbo.Orders; DELETE FROM dbo.OrderErrors; DELETE FROM dbo.CustomerAdo; DELETE FROM dbo.CustomerOdbc; DELETE FROM dbo.BatchLog;'
$app.SaveToXml((Join-Path $PWD 'Main.dtsx'),$main,$null)
$app.SaveToXml((Join-Path $PWD 'Batch.dtsx'),$batch,$null)
$project.PackageItems.Add($main,'Main.dtsx')
$project.PackageItems.Add($batch,'Batch.dtsx')
$project.SaveAs((Join-Path $PWD 'OrderIngest.ispac'))
$project.Dispose()
