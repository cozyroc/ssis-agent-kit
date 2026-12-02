using System;
using System.IO;
using Microsoft.SqlServer.Dts.Runtime;

class Build
{
    const string DateParam = "@[$Project::LoadDate]";
    static TaskHost Audit(Package p, ConnectionManager warehouse)
    {
        return p.SqlTask("Log package run", warehouse, "SELECT 1").Expr("SqlStatementSource",
            Ssis.Cat(Ssis.Str("INSERT etl.PackageRun(PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES(N'"),
                "@[System::PackageName]", Ssis.Str("','"), Ssis.IsoDate(DateParam), Ssis.Str("',"),
                "(DT_WSTR,12)@[User::RowsLoaded]", Ssis.Str(","), "(DT_WSTR,12)@[User::RowsRejected]", Ssis.Str(")")));
    }
    static int Main(string[] args)
    {
        string root = args[0], folder = Path.Combine(root,"out");
        Directory.CreateDirectory(folder);
        var proj = new SsisProject("CustomerSales");
        proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026,11,1));
        proj.Param("ExportFolder", TypeCode.String, folder);
        var src = proj.OleDb("Source","localhost","SsisCmp_Source");
        var wh = proj.OleDb("Warehouse","localhost","SsisCmp_R10_Astra");
        var p = proj.Package("Stg_Customer");
        p.Var("RowsLoaded",0);
        p.Var("RowsRejected",0);
        var clear = p.SqlTask("Clear staging tables",wh,"TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");
        var f = p.DataFlow("Load customers");
        var customers = f.Source("Read customers",src,@"SELECT c.CustomerID,c.AccountNumber,c.StoreID,c.TerritoryID,p.LastName,p.FirstName,e.EmailAddress
            FROM Sales.Customer c JOIN Person.Person p ON p.BusinessEntityID=c.PersonID
            LEFT JOIN Person.EmailAddress e ON e.BusinessEntityID=p.BusinessEntityID");
        var derived = f.Derived("Prepare customer fields",customers.Out(),
            new Col("FullName","wstr(110)","(DT_WSTR,110)(UPPER(TRIM(LastName)) + \", \" + TRIM(FirstName))"),
            new Col("CustomerType","wstr(10)","(DT_WSTR,10)(ISNULL(StoreID) ? \"Individual\" : \"Store\")"),
            new Col("EmailDomain","wstr(50)","(DT_WSTR,50)(ISNULL(EmailAddress) ? \"(none)\" : LOWER(SUBSTRING(EmailAddress,FINDSTRING(EmailAddress,\"@\",1)+1,50)))"),
            new Col("LoadDate","dbdate","(DT_DBDATE)" + DateParam));
        var split = f.Split("Check territory",derived.Out(),"Accepted","Rejected","ISNULL(TerritoryID)");
        var accepted = f.RowCount("Count customers",split.Out("Accepted"),"User::RowsLoaded");
        f.OleDbDest("Write customers",accepted.Out(),wh,"[stg].[Customer]");
        var reason = f.Derived("Set reject reason",split.Out("Rejected"),new Col("RejectReason","wstr(50)","(DT_WSTR,50)\"Missing TerritoryID\""));
        var rejected = f.RowCount("Count rejects",reason.Out(),"User::RowsRejected");
        f.OleDbDest("Write rejects",rejected.Out(),wh,"[stg].[CustomerReject]");
        p.Chain(clear,f.Task,Audit(p,wh));

        var ex = proj.Package("Export_TerritorySales");
        ex.Var("RowsLoaded",0);
        ex.Var("RowsRejected",0);
        string month = Ssis.YyyyMm(DateParam);
        ex.ExprVar("ExportFile","",Ssis.PathJoin("@[$Project::ExportFolder]",Ssis.Cat(Ssis.Str("TerritorySales_"),month,Ssis.Str(".csv"))));
        string sql = "SELECT SalesOrderID,CustomerID,TotalDue FROM Sales.SalesOrderHeader WHERE ";
        ex.ExprVar("OrderQuery",sql+"1=0",Ssis.Cat(Ssis.Str(sql+"OrderDate >= '"),month,Ssis.Str("01' AND OrderDate < DATEADD(month,1,'"),month,Ssis.Str("01')")));
        ex.ExprVar("Folder",folder,"@[$Project::ExportFolder]");
        var mkdir = ex.CreateFolder("Create export folder","User::Folder");
        var export = ex.DataFlow("Export territory sales");
        var orders = export.SourceFromVariable("Read monthly orders",src,"User::OrderQuery");
        var lookup = export.Lookup("Find customer",orders.Out(),wh,"SELECT CustomerID,TerritoryID,CustomerType FROM stg.Customer",new[]{"CustomerID"},new[]{"TerritoryID","CustomerType"});
        export.RowCount("Count unmatched orders",lookup.NoMatch,"User::RowsRejected");
        var totals = export.Aggregate("Summarize orders",lookup.Match,Agg.GroupBy("TerritoryID"),Agg.GroupBy("CustomerType"),Agg.Count("SalesOrderID","OrderCount"),Agg.Sum("TotalDue"));
        var metrics = export.Derived("Calculate sales metrics",totals.Out(),
            new Col("AvgOrderValue","numeric(18,2)","(DT_NUMERIC,18,2)ROUND((DT_NUMERIC,28,8)TotalDue / (DT_NUMERIC,20,0)OrderCount,2)"),
            new Col("SalesBand","wstr(6)","(DT_WSTR,6)(TotalDue >= 50000 ? \"High\" : \"Normal\")"));
        var sorted = export.Sort("Sort territory sales",metrics.Out(),new[]{"TerritoryID","CustomerType"});
        var count = export.RowCount("Count exported groups",sorted.Out(),"User::RowsLoaded");
        export.FlatFileDest("Write CSV",count.Out(),"Sales CSV",Path.Combine(folder,"TerritorySales_202611.csv"),new[]{"TerritoryID","CustomerType","OrderCount","TotalDue","AvgOrderValue","SalesBand"});
        ex.Connections["Sales CSV"].Expr("ConnectionString","@[User::ExportFile]");
        ex.Chain(mkdir,export.Task,Audit(ex,wh));
        return proj.Save(Path.Combine(root,"CustomerSales.ispac")) == 0 ? 0 : 2;
    }
}
