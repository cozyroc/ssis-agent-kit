using System;
using System.IO;
public static class B {
 public static int Main(string[] args) {
  string db="SsisCmp_r13_sonnet55low_mcp";
  var proj=new SsisProject("OrderIngest");
  proj.Param("ImportFolder",TypeCode.String,@"C:\in");
  proj.Param("ArchiveFolder",TypeCode.String,@"C:\arch");
  var dw=proj.OleDb("Dw","localhost",db);
  var ado=proj.AdoNet("AdoSrc","localhost","SsisCmp_Source");
  var adoDw=proj.AdoNet("AdoDw","localhost",db);
  var odS=proj.Odbc("OdbcSrc","Driver={ODBC Driver 18 for SQL Server};Server=localhost;Database=SsisCmp_Source;Trusted_Connection=Yes;TrustServerCertificate=Yes;");
  var odD=proj.Odbc("OdbcDw","Driver={ODBC Driver 18 for SQL Server};Server=localhost;Database="+db+";Trusted_Connection=Yes;TrustServerCertificate=Yes;");
  var c=proj.Package("Batch");
  c.PackageParam("BatchNo",TypeCode.Int32,0);
  c.SqlTask("SQL Log",dw,"SELECT 1").Expr("SqlStatementSource","\"INSERT INTO dbo.BatchLog (BatchNo, Kind) VALUES (\" + (DT_WSTR,12)@[$Package::BatchNo] + \", 'batch')\"");
  var p=proj.Package("Main");
  p.Var("File",""); p.Var("BatchNo",0); p.Var("BatchTotal",0);
  p.ExprVar("ArchiveDir","",  "@[$Project::ArchiveFolder]");
  p.ExprVar("FileName","", "RIGHT(@[User::File], FINDSTRING(REVERSE(@[User::File]), \"\\\\\", 1) - 1)");
  var clr=p.SqlTask("SQL Clear",dw,"DELETE FROM dbo.Orders; DELETE FROM dbo.OrderErrors; DELETE FROM dbo.CustomerAdo; DELETE FROM dbo.CustomerOdbc; DELETE FROM dbo.BatchLog;");
  var mk=p.CreateFolder("FST Make archive","User::ArchiveDir");
  var loop=p.ForEachFile("FEL Files","@[$Project::ImportFolder]","*.csv","User::File");
  var lf=loop.DataFlow(p,"DFT Load file");
  var ff=lf.FlatFileSource("FFS","Orders File",@"<bench>\task-r13\sample.csv",new[]{"OrderID:i4","NameRaw:str(60)","Amount:numeric(18,2)","OrderDate:dbdate"},pathExpression:"@[User::File]");
  var bad=lf.RedirectErrors(ff);
  var d=lf.Derived("DER",ff.Out(),new Col("CustomerName","wstr(60)","(DT_WSTR,60)NameRaw"),new Col("SourceFile","wstr(260)","(DT_WSTR,260)@[User::FileName]"));
  lf.OleDbDest("DST Orders",d.Out(),dw,"[dbo].[Orders]");
  lf.OleDbDest("DST Errors",bad,dw,"[dbo].[OrderErrors]");
  loop.Chain(lf.Task,loop.FileTask("FST Archive",FileOp.MoveFile,"User::File","User::ArchiveDir"));
  var f1=p.DataFlow("DFT Ado");
  f1.AdoNetDest("DST",f1.AdoNetSource("SRC",ado,"SELECT CustomerID, AccountNumber, TerritoryID FROM Sales.Customer").Out(),adoDw,"\"dbo\".\"CustomerAdo\"");
  var f2=p.DataFlow("DFT Odbc");
  f2.OdbcDest("DST",f2.OdbcSource("SRC",odS,"SELECT CustomerID, AccountNumber, TerritoryID FROM Sales.Customer").Out(),odD,"dbo.CustomerOdbc");
  var fl=p.ForLoop("FLC","@[User::BatchNo] = 1","@[User::BatchNo] <= 3","@[User::BatchNo] = @[User::BatchNo] + 1");
  var ex=fl.ExpressionTask("EXP Sum","@[User::BatchTotal] = @[User::BatchTotal] + @[User::BatchNo]");
  var ep=fl.ExecutePackage("EPT Batch","Batch","BatchNo=User::BatchNo");
  fl.Chain(ex,ep);
  var lg=p.SqlTask("SQL Total",dw,"SELECT 1");
  lg.Expr("SqlStatementSource","\"INSERT INTO dbo.BatchLog (BatchNo, Kind) VALUES (\" + (DT_WSTR,12)@[User::BatchTotal] + \", 'total')\"");
  p.Chain(clr,mk,loop,f1.Task,f2.Task,fl,lg);
  return proj.Save(@"<bench>\r13-sonnet55low-mcp\OrderIngest.ispac")==0?0:2;
 }
}
