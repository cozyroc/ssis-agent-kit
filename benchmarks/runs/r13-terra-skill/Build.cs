using System;
using System.IO;
static class Build {
 static int Main(string[] args) {
  string dir=Directory.GetCurrentDirectory(), wh="SsisCmp_r13_terra61low_skill";
  var proj=new SsisProject("OrderIngest");
  proj.Param("ImportFolder",TypeCode.String,Path.Combine(dir,"import"));
  proj.Param("ArchiveFolder",TypeCode.String,Path.Combine(dir,"archive"));
  var dw=proj.OleDb("Warehouse","localhost",wh);
  var aSrc=proj.AdoNet("ADO Source","localhost","SsisCmp_Source");
  var aDw=proj.AdoNet("ADO Warehouse","localhost",wh);
  var oSrc=proj.Odbc("ODBC Source","Driver={ODBC Driver 18 for SQL Server};Server=localhost;Database=SsisCmp_Source;Trusted_Connection=Yes;TrustServerCertificate=Yes;");
  var oDw=proj.Odbc("ODBC Warehouse","Driver={ODBC Driver 18 for SQL Server};Server=localhost;Database="+wh+";Trusted_Connection=Yes;TrustServerCertificate=Yes;");
  var child=proj.Package("Batch"); child.PackageParam("BatchNo",TypeCode.Int32,0);
  child.SqlTask("Insert batch",dw,"SELECT 1").Expr("SqlStatementSource", Ssis.Cat(Ssis.Str("INSERT dbo.BatchLog VALUES ("),"(DT_WSTR,12)@[$Package::BatchNo]",Ssis.Str(",'batch')")));
  var p=proj.Package("Main");
  p.Var("File",""); p.Var("BatchNo",0); p.Var("BatchTotal",0);
  p.ExprVar("Archive", "", "@[$Project::ArchiveFolder]");
  var clear=p.SqlTask("Clear tables",dw,"DELETE dbo.Orders; DELETE dbo.OrderErrors; DELETE dbo.CustomerAdo; DELETE dbo.CustomerOdbc; DELETE dbo.BatchLog;");
  var mkdir=p.CreateFolder("Create archive", "User::Archive");
  var loop=p.ForEachFile("For each CSV","@[$Project::ImportFolder]","*.csv","User::File");
  var f=loop.DataFlow(p,"Load orders");
  var ff=f.FlatFileSource("Orders CSV","Orders file",Path.Combine(dir,"sample.csv"),new[]{"OrderID:i4","NameRaw:str(60)","Amount:numeric(18,2)","OrderDate:dbdate"},pathExpression:"@[User::File]");
  var bad=f.RedirectErrors(ff);
  f.OleDbDest("Order errors",bad,dw,"[dbo].[OrderErrors]");
  var derived=f.Derived("Order values",ff.Out(),new Col("CustomerName","wstr(60)","(DT_WSTR,60)NameRaw"),new Col("SourceFile","wstr(260)","RIGHT(@[User::File], FINDSTRING(REVERSE(@[User::File]), " + Ssis.Str("\\") + ", 1) - 1)"));
  f.OleDbDest("Orders",derived.Out(),dw,"[dbo].[Orders]");
  var move=loop.FileTask("Archive file",FileOp.MoveFile,"User::File","User::Archive"); loop.Chain(f.Task,move);
  var ado=p.DataFlow("Copy customers ADO"); var s=ado.AdoNetSource("ADO source",aSrc,"SELECT CustomerID, AccountNumber, TerritoryID FROM Sales.Customer"); ado.AdoNetDest("ADO destination",s.Out(),aDw,"\"dbo\".\"CustomerAdo\"");
  var odbc=p.DataFlow("Copy customers ODBC"); var os=odbc.OdbcSource("ODBC source",oSrc,"SELECT CustomerID, AccountNumber, TerritoryID FROM Sales.Customer"); odbc.OdbcDest("ODBC destination",os.Out(),oDw,"dbo.CustomerOdbc");
  var batch=p.ForLoop("Batch loop","@[User::BatchNo] = 1","@[User::BatchNo] <= 3","@[User::BatchNo] = @[User::BatchNo] + 1");
  var sum=batch.ExpressionTask("Add batch", "@[User::BatchTotal] = @[User::BatchTotal] + @[User::BatchNo]"); var run=batch.ExecutePackage("Run Batch","Batch","BatchNo=User::BatchNo"); batch.Chain(sum,run);
  var total=p.SqlTask("Insert total",dw,"SELECT 1").Expr("SqlStatementSource", Ssis.Cat(Ssis.Str("INSERT dbo.BatchLog VALUES ("),"(DT_WSTR,12)@[User::BatchTotal]",Ssis.Str(",'total')")));
  p.Chain(clear,mkdir,loop,ado.Task,odbc.Task,batch,total);
  return proj.Save(Path.Combine(dir,"OrderIngest.ispac"))==0?0:2;
 }
}
