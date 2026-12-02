$ErrorActionPreference = "Stop"
$root = "<bench>\r13-sonnet55low-none"
$DB = "SsisCmp_r13_sonnet55low_none"
$v = "17.0.0.0, Culture=neutral, PublicKeyToken=89845dcd8080cc91"
foreach ($n in "Microsoft.SqlServer.ManagedDTS","Microsoft.SqlServer.DTSPipelineWrap","Microsoft.SqlServer.DTSRuntimeWrap","Microsoft.SqlServer.PipelineHost") { [void][Reflection.Assembly]::Load("$n, Version=$v") }
Add-Type -AssemblyName System.IO.Compression.FileSystem
. "$PSScriptRoot\lib.ps1"
$app = New-Object Microsoft.SqlServer.Dts.Runtime.Application
$AdoType = "ADO.NET:System.Data.SqlClient.SqlConnection, System.Data, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089"

function Add-Conn($pkg, $type, $name, $cs) {
    $c = $pkg.Connections.Add($type); $c.Name = $name; $c.ConnectionString = $cs; $c
}
function SqlTask($parent, $name, $conn, $sql) {
    $t = $parent.Executables.Add("STOCK:SQLTask"); $t.Name = $name
    $i = $t.InnerObject
    $i.Connection = $conn.Name
    $i.SqlStatementSource = $sql
    $t
}

# ---------------- Batch.dtsx ----------------
$batch = New-Object Microsoft.SqlServer.Dts.Runtime.Package
$batch.Name = "Batch"
$bp = $batch.Parameters.Add("BatchNo", [TypeCode]::Int32); $bp.Value = 0; $bp.Required = $false
$bc = Add-Conn $batch $AdoType "WH_ADO" "Data Source=localhost;Initial Catalog=$DB;Integrated Security=True;TrustServerCertificate=True;"
$bt = SqlTask $batch "Insert batch row" $bc "INSERT INTO dbo.BatchLog (BatchNo, Kind) VALUES (0, 'batch')"
$bt.SetExpression("SqlStatementSource", '"INSERT INTO dbo.BatchLog (BatchNo, Kind) VALUES (" + (DT_WSTR, 12) @[$Package::BatchNo] + ", ''batch'')"')

# ---------------- Main.dtsx ----------------
$main = New-Object Microsoft.SqlServer.Dts.Runtime.Package
$main.Name = "Main"
$main.Variables.Add("BatchNo", $false, "User", 0) | Out-Null
$main.Variables.Add("BatchTotal", $false, "User", 0) | Out-Null
$main.Variables.Add("FileName", $false, "User", "") | Out-Null
$vs = $main.Variables.Add("SrcPath", $false, "User", ""); $vs.EvaluateAsExpression = $true; $vs.Expression = '@[$Project::ImportFolder] + "\\" + @[User::FileName]'
$va = $main.Variables.Add("ArchivePath", $false, "User", ""); $va.EvaluateAsExpression = $true; $va.Expression = '@[$Project::ArchiveFolder]'

$cs = "Data Source=localhost;Initial Catalog=$DB;Integrated Security=True;TrustServerCertificate=True;"
$whAdo  = Add-Conn $main $AdoType "WH_ADO" $cs
$srcAdo = Add-Conn $main $AdoType "SRC_ADO" "Data Source=localhost;Initial Catalog=SsisCmp_Source;Integrated Security=True;TrustServerCertificate=True;"
$whOdbc  = Add-Conn $main "ODBC" "WH_ODBC" "Driver={ODBC Driver 18 for SQL Server};Server=localhost;Database=$DB;Trusted_Connection=Yes;TrustServerCertificate=Yes;"
$srcOdbc = Add-Conn $main "ODBC" "SRC_ODBC" "Driver={ODBC Driver 18 for SQL Server};Server=localhost;Database=SsisCmp_Source;Trusted_Connection=Yes;TrustServerCertificate=Yes;"
$ff = New-FlatFileConn $main "OrdersCsv"
$ff.SetExpression("ConnectionString", '@[User::SrcPath]')

# 1 clear
$clear = SqlTask $main "Clear tables" $whAdo "DELETE FROM dbo.Orders; DELETE FROM dbo.OrderErrors; DELETE FROM dbo.CustomerAdo; DELETE FROM dbo.CustomerOdbc; DELETE FROM dbo.BatchLog;"

# 2 create archive folder
$mk = $main.Executables.Add("STOCK:FileSystemTask"); $mk.Name = "Create ArchiveFolder"
$mkI = $mk.InnerObject
$mkI.Operation = [Microsoft.SqlServer.Dts.Tasks.FileSystemTask.DTSFileSystemOperation]::CreateDirectory
$mkI.UseDirectoryIfExists = $true
$mkI.IsSourcePathVariable = $true
$mkI.Source = "User::ArchivePath"

# 3 foreach
$fe = $main.Executables.Add("STOCK:FOREACHLOOP"); $fe.Name = "Foreach csv"
$fe.ForEachEnumerator = $app.ForEachEnumeratorInfos["DTS.ForEachFileEnumerator.9"].CreateNew()
$en = $fe.ForEachEnumerator
$en.Properties["FileSpec"].SetValue($en, "*.csv")
$en.Properties["FileNameRetrievalType"].SetValue($en, 1)   # name and extension
$en.Properties["Directory"].SetValue($en, "C:\")
$en.SetExpression("Directory", '@[$Project::ImportFolder]')
$vm = $fe.VariableMappings.Add(); $vm.VariableName = "User::FileName"; $vm.ValueIndex = 0

# data flow
$dft = $fe.Executables.Add("STOCK:PipelineTask"); $dft.Name = "Load orders"
Build-OrdersFlow $app $dft $ff $whAdo $main

# move file
$mv = $fe.Executables.Add("STOCK:FileSystemTask"); $mv.Name = "Move to archive"
$mvI = $mv.InnerObject
$mvI.Operation = [Microsoft.SqlServer.Dts.Tasks.FileSystemTask.DTSFileSystemOperation]::MoveFile
$mvI.IsSourcePathVariable = $true;      $mvI.Source = "User::SrcPath"
$mvI.IsDestinationPathVariable = $true; $mvI.Destination = "User::ArchivePath"
$mvI.OverwriteDestination = $true
$pc = $fe.PrecedenceConstraints.Add($dft, $mv); $pc.Value = 0

# 4 customer copies
$d1 = $main.Executables.Add("STOCK:PipelineTask"); $d1.Name = "Copy customers ADO.NET"
Build-CustFlow $app $d1 "ado" $srcAdo $whAdo "dbo.CustomerAdo"
$d2 = $main.Executables.Add("STOCK:PipelineTask"); $d2.Name = "Copy customers ODBC"
Build-CustFlow $app $d2 "odbc" $srcOdbc $whOdbc "dbo.CustomerOdbc"

# 5 for loop
$fl = $main.Executables.Add("STOCK:FORLOOP"); $fl.Name = "For batches"
$fl.InitExpression = '@[User::BatchNo] = 1'
$fl.EvalExpression = '@[User::BatchNo] <= 3'
$fl.AssignExpression = '@[User::BatchNo] = @[User::BatchNo] + 1'
$ex = $fl.Executables.Add("Microsoft.ExpressionTask"); $ex.Name = "Add BatchNo to total"
$ex.Properties["Expression"].SetValue($ex, '@[User::BatchTotal] = @[User::BatchTotal] + @[User::BatchNo]')
$ep = $fl.Executables.Add("Microsoft.ExecutePackageTask"); $ep.Name = "Run Batch"
$ep.Properties["UseProjectReference"].SetValue($ep, $true)
$ep.Properties["PackageName"].SetValue($ep, "Batch.dtsx")
$pa = $ep.InnerObject.ParameterAssignments.Add()
$pa.ParameterName = "BatchNo"; $pa.BindedVariableOrParameterName = "User::BatchNo"
$pc = $fl.PrecedenceConstraints.Add($ex, $ep); $pc.Value = 0

# 6 total
$tot = SqlTask $main "Insert total" $whAdo "INSERT INTO dbo.BatchLog (BatchNo, Kind) VALUES (0, 'total')"
$tot.SetExpression("SqlStatementSource", '"INSERT INTO dbo.BatchLog (BatchNo, Kind) VALUES (" + (DT_WSTR, 12) @[User::BatchTotal] + ", ''total'')"')

$chain = @($clear, $mk, $fe, $d1, $d2, $fl, $tot)
for ($i = 0; $i -lt $chain.Count - 1; $i++) { $c = $main.PrecedenceConstraints.Add($chain[$i], $chain[$i+1]); $c.Value = 0 }

# ---------------- project ----------------
$out = "$root\OrderIngest.ispac"
Remove-Item $out -ErrorAction SilentlyContinue
$p = [Microsoft.SqlServer.Dts.Runtime.Project]::CreateProject()
$p.Name = "OrderIngest"
$a = $p.Parameters.Add("ImportFolder", [TypeCode]::String); $a.Value = "<bench>\r13-sonnet55low-none\import"; $a.Required = $false
$b = $p.Parameters.Add("ArchiveFolder", [TypeCode]::String); $b.Value = "<bench>\r13-sonnet55low-none\archive"; $b.Required = $false
[void]$p.PackageItems.Add($main, "Main.dtsx")
[void]$p.PackageItems.Add($batch, "Batch.dtsx")
$p.SaveTo($out)
"saved $out"
