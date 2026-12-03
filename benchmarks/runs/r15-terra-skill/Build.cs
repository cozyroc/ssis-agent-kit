using System;
using System.IO;
static class Build {
 static int Main() {
  string root = @"<bench>\r15-terra61low-skill";
  var proj = new SsisProject("CustomerSales");
  proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026,11,1));
  proj.Param("ExportFolder", TypeCode.String, Path.Combine(root,"out"));
  var src = proj.OleDb("Source", "localhost", "SsisCmp_Source");
  var dw = proj.OleDb("Warehouse", "localhost", "SsisCmp_r15_terra61low_skill");
  var p = proj.Package("Stg_Customer");
  p.Var("RowsLoaded",0); p.Var("RowsRejected",0);
  var clear = p.SqlTask("Clear staging", dw, "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");
  var f = p.DataFlow("Load customers");
  var s = f.Source("Customers",src,"SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID, p.FirstName, p.LastName, e.EmailAddress FROM Sales.Customer c INNER JOIN Person.Person p ON c.PersonID=p.BusinessEntityID LEFT JOIN Person.EmailAddress e ON e.BusinessEntityID=p.BusinessEntityID");
  var d = f.Derived("Customer values",s.Out(),
   new Col("FullName","wstr(110)","(DT_WSTR,110)(UPPER(TRIM(LastName)) + \", \" + TRIM(FirstName))"),
   new Col("CustomerType","wstr(10)","ISNULL(StoreID) ? \"Individual\" : \"Store\""),
   new Col("EmailDomain","wstr(50)","ISNULL(EmailAddress) ? \"(none)\" : LOWER(SUBSTRING(EmailAddress,FINDSTRING(EmailAddress,\"@\",1) + 1,50))"),
   new Col("LoadDate","dbdate","(DT_DBDATE)@[$Project::LoadDate]"),
   new Col("RejectReason","wstr(50)","\"Missing TerritoryID\""));
  var sp = f.Split("Split territory",d.Out(),"Valid","Rejected","ISNULL(TerritoryID)");
  var good = f.RowCount("Count loaded",sp.Out("Valid"),"User::RowsLoaded");
  f.OleDbDest("Customer destination",good.Out(),dw,"[stg].[Customer]");
  var bad = f.RowCount("Count rejected",sp.Out("Rejected"),"User::RowsRejected");
  f.OleDbDest("Reject destination",bad.Out(),dw,"[stg].[CustomerReject]");
  var log = Log(p,dw); p.Chain(clear,f.Task,log);
  p = proj.Package("Export_TerritorySales");
  p.Var("RowsLoaded",0); p.Var("RowsRejected",0);
  string ym = Ssis.YyyyMm("@[$Project::LoadDate]");
  p.ExprVar("Folder","","@[$Project::ExportFolder]");
  p.ExprVar("ExportFile","",Ssis.PathJoin("@[$Project::ExportFolder]",Ssis.Cat(Ssis.Str("TerritorySales_"),ym,Ssis.Str(".csv"))));
  p.ExprVar("SourceQuery","SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE 1=0", "\"SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE OrderDate >= '\" + " + ym + " + \"01' AND OrderDate < DATEADD(month, 1, '\" + " + ym + " + \"01')\"");
  var mk = p.CreateFolder("Create export folder","User::Folder");
  f = p.DataFlow("Export territory sales");
  s = f.SourceFromVariable("Orders for month",src,"User::SourceQuery");
  var lk = f.Lookup("Find customer",s.Out(),dw,"SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",new[]{"CustomerID"},new[]{"TerritoryID","CustomerType"},noMatch:"redirect");
  f.RowCount("Count unmatched",lk.NoMatch,"User::RowsRejected");
  var ag = f.Aggregate("Aggregate sales",lk.Match,Agg.GroupBy("TerritoryID"),Agg.GroupBy("CustomerType"),Agg.Count("SalesOrderID","OrderCount"),Agg.Sum("TotalDue"));
  d = f.Derived("Average and band",ag.Out(),new Col("AvgOrderValue","numeric(18,2)","(DT_NUMERIC,18,2)ROUND((DT_NUMERIC,18,4)TotalDue / (DT_NUMERIC,18,4)OrderCount,2)"),new Col("SalesBand","wstr(10)","TotalDue >= 50000 ? \"High\" : \"Normal\""));
  var sort = f.Sort("Sort territory and type",d.Out(),new[]{"TerritoryID","CustomerType"});
  good = f.RowCount("Count exported",sort.Out(),"User::RowsLoaded");
  f.FlatFileDest("Write CSV",good.Out(),"Export CSV",Path.Combine(root,"out","TerritorySales_202611.csv"),new[]{"TerritoryID","CustomerType","OrderCount","TotalDue","AvgOrderValue","SalesBand"});
  p.Connections["Export CSV"].Expr("ConnectionString","@[User::ExportFile]");
  log = Log(p,dw); p.Chain(mk,f.Task,log);
  return proj.Save(Path.Combine(root,"CustomerSales.ispac")) == 0 ? 0 : 2;
 }
 static Microsoft.SqlServer.Dts.Runtime.TaskHost Log(Microsoft.SqlServer.Dts.Runtime.Package p, Microsoft.SqlServer.Dts.Runtime.ConnectionManager dw) {
  return p.SqlTask("Log run",dw,"SELECT 1").Expr("SqlStatementSource", "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\" + @[System::PackageName] + \"', '\" + " + Ssis.IsoDate("@[$Project::LoadDate]") + " + \"', \" + (DT_WSTR,12)@[User::RowsLoaded] + \", \" + (DT_WSTR,12)@[User::RowsRejected] + \" );\"");
 }
}
