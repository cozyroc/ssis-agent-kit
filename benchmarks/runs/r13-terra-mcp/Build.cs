using System;
using Microsoft.SqlServer.Dts.Runtime;
class Build {
 static int Main() {
  var proj = new SsisProject("OrderIngest");
  proj.Param("ImportFolder", TypeCode.String, @"<bench>\r13-terra61low-mcp\input");
  proj.Param("ArchiveFolder", TypeCode.String, @"<bench>\r13-terra61low-mcp\archive");
  var dw = proj.OleDb("Warehouse", "localhost", "SsisCmp_r13_terra61low_mcp");
  var ads = proj.AdoNet("AdoSource", "localhost", "SsisCmp_Source");
  var add = proj.AdoNet("AdoWarehouse", "localhost", "SsisCmp_r13_terra61low_mcp");
  var ods = proj.Odbc("OdbcSource", "Driver={ODBC Driver 18 for SQL Server};Server=localhost;Database=SsisCmp_Source;Trusted_Connection=Yes;TrustServerCertificate=Yes;");
  var odd = proj.Odbc("OdbcWarehouse", "Driver={ODBC Driver 18 for SQL Server};Server=localhost;Database=SsisCmp_r13_terra61low_mcp;Trusted_Connection=Yes;TrustServerCertificate=Yes;");
  var child = proj.Package("Batch");
  child.PackageParam("BatchNo", TypeCode.Int32, 0);
  child.SqlTask("Insert batch", dw, "SELECT 1").Expr("SqlStatementSource", "\"INSERT INTO dbo.BatchLog (BatchNo, Kind) VALUES (\" + (DT_WSTR,12)@[$Package::BatchNo] + \", 'batch')\"");
  var p = proj.Package("Main");
  p.Var("File", ""); p.Var("BatchNo", 0); p.Var("BatchTotal", 0);
  p.ExprVar("ArchiveFolder", "", "@[$Project::ArchiveFolder]");
  p.ExprVar("FileName", "", "RIGHT(@[User::File], FINDSTRING(REVERSE(@[User::File]), \"\\\\\", 1) - 1)");
  var clear = p.SqlTask("Clear tables", dw, "DELETE FROM dbo.Orders; DELETE FROM dbo.OrderErrors; DELETE FROM dbo.CustomerAdo; DELETE FROM dbo.CustomerOdbc; DELETE FROM dbo.BatchLog;");
  var mkdir = p.CreateFolder("Create archive folder", "User::ArchiveFolder");
  var loop = p.ForEachFile("For each CSV", "@[$Project::ImportFolder]", "*.csv", "User::File");
  var f = loop.DataFlow(p, "Load orders");
  var ff = f.FlatFileSource("Orders CSV", "Orders file", @"<bench>\r13-terra61low-mcp\sample.csv", new[]{"OrderID:i4", "NameRaw:str(60)", "Amount:numeric(18,2)", "OrderDate:dbdate"}, pathExpression:"@[User::File]");
  var bad = f.RedirectErrors(ff);
  var good = f.Derived("Order columns", ff.Out(), new Col("CustomerName", "wstr(60)", "(DT_WSTR,60)NameRaw"), new Col("SourceFile", "wstr(260)", "(DT_WSTR,260)@[User::FileName]"));
  f.OleDbDest("Orders destination", good.Out(), dw, "dbo.Orders");
  f.OleDbDest("Errors destination", bad, dw, "dbo.OrderErrors");
  var move = loop.FileTask("Archive file", FileOp.MoveFile, "User::File", "User::ArchiveFolder", true);
  loop.Chain(f.Task, move);
  var af = p.DataFlow("Copy customers ADO");
  af.AdoNetDest("ADO destination", af.AdoNetSource("ADO source", ads, "SELECT CustomerID, AccountNumber, TerritoryID FROM Sales.Customer").Out(), add, "\"dbo\".\"CustomerAdo\"");
  var of = p.DataFlow("Copy customers ODBC");
  of.OdbcDest("ODBC destination", of.OdbcSource("ODBC source", ods, "SELECT CustomerID, AccountNumber, TerritoryID FROM Sales.Customer").Out(), odd, "dbo.CustomerOdbc");
  var fl = p.ForLoop("Batch loop", "@[User::BatchNo] = 1", "@[User::BatchNo] <= 3", "@[User::BatchNo] = @[User::BatchNo] + 1");
  var exp = fl.ExpressionTask("Add batch total", "@[User::BatchTotal] = @[User::BatchTotal] + @[User::BatchNo]");
  var exec = fl.ExecutePackage("Run Batch", "Batch", "BatchNo=User::BatchNo"); fl.Chain(exp, exec);
  var total = p.SqlTask("Insert total", dw, "SELECT 1").Expr("SqlStatementSource", "\"INSERT INTO dbo.BatchLog (BatchNo, Kind) VALUES (\" + (DT_WSTR,12)@[User::BatchTotal] + \", 'total')\"");
  p.Chain(clear, mkdir, loop, af.Task, of.Task, fl, total);
  return proj.Save(@"<bench>\r13-terra61low-mcp\OrderIngest.ispac") == 0 ? 0 : 2;
 }
}
