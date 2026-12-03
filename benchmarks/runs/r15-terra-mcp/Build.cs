using System;
using Microsoft.SqlServer.Dts.Runtime;
class Build {
 static string LogExpr() { return "\"INSERT INTO etl.PackageRun (PackageName,LoadDate,RowsLoaded,RowsRejected) VALUES (N'\" + @[System::PackageName] + \"','\" + " + Ssis.IsoDate("@[$Project::LoadDate]") + " + \"',\" + (DT_WSTR,12)@[User::RowsLoaded] + \",\" + (DT_WSTR,12)@[User::RowsRejected] + \" )\""; }
 static int Main() {
 var proj=new SsisProject("CustomerSales");
 proj.Param("LoadDate",TypeCode.DateTime,new DateTime(2026,11,1));
 proj.Param("ExportFolder",TypeCode.String,@"<bench>\r15-terra61low-mcp\out");
 var src=proj.OleDb("Source","localhost","SsisCmp_Source");
 var dw=proj.OleDb("Warehouse","localhost","SsisCmp_r15_terra61low_mcp");
 var p=proj.Package("Stg_Customer"); p.Var("RowsLoaded",0); p.Var("RowsRejected",0);
 var clear=p.SqlTask("Clear staging",dw,"DELETE FROM stg.Customer; DELETE FROM stg.CustomerReject;");
 var f=p.DataFlow("Load customers");
 var s=f.Source("Customers",src,"SELECT c.CustomerID,c.AccountNumber,c.StoreID,c.TerritoryID,p.FirstName,p.LastName,e.EmailAddress FROM Sales.Customer c INNER JOIN Person.Person p ON c.PersonID=p.BusinessEntityID LEFT JOIN Person.EmailAddress e ON p.BusinessEntityID=e.BusinessEntityID");
 var d=f.Derived("Derive customer",s.Out(),new Col("FullName","wstr(110)","(DT_WSTR,110)(UPPER(TRIM(LastName)) + \" , \" + TRIM(FirstName))".Replace(" , ",", ")),new Col("CustomerType","wstr(10)","ISNULL(StoreID) ? \"Individual\" : \"Store\""),new Col("EmailDomain","wstr(50)","ISNULL(EmailAddress) ? \"(none)\" : LOWER(SUBSTRING(EmailAddress,FINDSTRING(EmailAddress,\"@\",1) + 1,50))"),new Col("LoadDate","dbdate","(DT_DBDATE)@[$Project::LoadDate]"),new Col("RejectReason","wstr(50)","\"Missing TerritoryID\""));
 var split=f.Split("Split territory",d.Out(),"Valid","Reject","ISNULL(TerritoryID)");
 var good=f.RowCount("Count loaded",split.Out("Valid"),"User::RowsLoaded"); f.OleDbDest("Customer destination",good.Out(),dw,"[stg].[Customer]");
 var bad=f.RowCount("Count rejected",split.Out("Reject"),"User::RowsRejected"); f.OleDbDest("Reject destination",bad.Out(),dw,"[stg].[CustomerReject]");
 var log=p.SqlTask("Log staging",dw,"SELECT 1").Expr("SqlStatementSource",LogExpr()); p.Chain(clear,f.Task,log);
 var q=proj.Package("Export_TerritorySales"); q.Var("RowsLoaded",0); q.Var("RowsRejected",0);
 string ym=Ssis.YyyyMm("@[$Project::LoadDate]");
 q.ExprVar("Folder","","@[$Project::ExportFolder]");
 q.ExprVar("ExportFile","",Ssis.PathJoin("@[$Project::ExportFolder]",Ssis.Cat(Ssis.Str("TerritorySales_"),ym,Ssis.Str(".csv"))));
 q.ExprVar("SourceQuery","SELECT SalesOrderID,CustomerID,TotalDue FROM Sales.SalesOrderHeader WHERE 1=0","\"SELECT SalesOrderID,CustomerID,TotalDue FROM Sales.SalesOrderHeader WHERE OrderDate >= '\" + " + ym + " + \"01' AND OrderDate < DATEADD(month,1,'\" + " + ym + " + \"01')\"");
 var mk=q.CreateFolder("Create export folder","User::Folder");
 var g=q.DataFlow("Export sales"); var orders=g.SourceFromVariable("Orders",src,"User::SourceQuery");
 var lookup=g.Lookup("Customer lookup",orders.Out(),dw,"SELECT CustomerID,TerritoryID,CustomerType FROM stg.Customer",new[]{"CustomerID"},new[]{"TerritoryID","CustomerType"});
 g.RowCount("Count unmatched",lookup.NoMatch,"User::RowsRejected");
 var agg=g.Aggregate("Aggregate sales",lookup.Match,Agg.GroupBy("TerritoryID"),Agg.GroupBy("CustomerType"),Agg.Count("SalesOrderID","OrderCount"),Agg.Sum("TotalDue"));
 var calc=g.Derived("Calculate averages",agg.Out(),new Col("AvgOrderValue","numeric(18,2)","(DT_NUMERIC,18,2)ROUND((DT_NUMERIC,18,4)TotalDue / (DT_NUMERIC,18,4)OrderCount,2)"),new Col("SalesBand","wstr(6)","TotalDue >= 50000 ? \"High\" : \"Normal\""));
 var sort=g.Sort("Sort output",calc.Out(),new[]{"TerritoryID","CustomerType"}); var count=g.RowCount("Count exported",sort.Out(),"User::RowsLoaded");
 g.FlatFileDest("CSV destination",count.Out(),"Export CSV",@"<bench>\r15-terra61low-mcp\out\TerritorySales_202611.csv",new[]{"TerritoryID","CustomerType","OrderCount","TotalDue","AvgOrderValue","SalesBand"});
 q.Connections["Export CSV"].Expr("ConnectionString","@[User::ExportFile]");
 var log2=q.SqlTask("Log export",dw,"SELECT 1").Expr("SqlStatementSource",LogExpr()); q.Chain(mk,g.Task,log2);
 return proj.Save(@"<bench>\r15-terra61low-mcp\CustomerSales.ispac")==0?0:2;
 }
}
