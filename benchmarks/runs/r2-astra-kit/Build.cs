using System;
using System.IO;
using Microsoft.SqlServer.Dts.Runtime;

static class Build
{
    const string DateParam = "@[$Project::LoadDate]";
    static TaskHost Log(Package p, ConnectionManager warehouse)
    {
        var log = p.SqlTask("Log package run", warehouse, "SELECT 1");
        log.Expr("SqlStatementSource", "\"INSERT etl.PackageRun(PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\" + @[System::PackageName] + \"','\" + " + Ssis.IsoDate(DateParam) + " + \"',\" + (DT_WSTR,12)@[User::RowsLoaded] + \",\" + (DT_WSTR,12)@[User::RowsRejected] + \")\"");
        return log;
    }

    static Package PackageWithCounts(SsisProject project, string name)
    {
        var p = project.Package(name);
        p.Var("RowsLoaded", 0);
        p.Var("RowsRejected", 0);
        return p;
    }

    static int Main()
    {
        var folder = Directory.CreateDirectory("out").FullName;
        var project = new SsisProject("CustomerSales");
        project.Param("LoadDate", TypeCode.DateTime, new DateTime(2026,11,1));
        project.Param("ExportFolder", TypeCode.String, folder);
        var src = project.OleDb("Source","localhost","SsisCmp_Source");
        var wh = project.OleDb("Warehouse","localhost","SsisCmp_R2_AstraKit");
        var p = PackageWithCounts(project,"Stg_Customer");
        var clear = p.SqlTask("Clear staging tables",wh,"TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");
        var f = p.DataFlow("Stage customers");
        var customers = f.Source("Read customers",src,@"SELECT c.CustomerID,c.AccountNumber,c.StoreID,c.TerritoryID,p.FirstName,p.LastName,e.EmailAddress
            FROM Sales.Customer c JOIN Person.Person p ON p.BusinessEntityID=c.PersonID
            LEFT JOIN Person.EmailAddress e ON e.BusinessEntityID=p.BusinessEntityID");
        var derived = f.Derived("Format customers",customers.Out(),
            new Col("FullName","wstr(110)","UPPER(TRIM(LastName)) + \", \" + TRIM(FirstName)"),
            new Col("CustomerType","wstr(10)","ISNULL(StoreID) ? \"Individual\" : \"Store\""),
            new Col("EmailDomain","wstr(50)","ISNULL(EmailAddress) ? \"(none)\" : LOWER(RIGHT(EmailAddress,LEN(EmailAddress)-FINDSTRING(EmailAddress,\"@\",1)))"),
            new Col("LoadDate","dbdate","(DT_DBDATE)" + DateParam));
        var split = f.Split("Check territory",derived.Out(),"Valid","Rejected","ISNULL(TerritoryID)");
        var rejects = f.Derived("Set reject reason",split.Out("Rejected"),new Col("RejectReason","wstr(50)","\"Missing TerritoryID\""));
        f.OleDbDest("Write rejects",f.RowCount("Count rejects",rejects.Out(),"User::RowsRejected").Out(),wh,"[stg].[CustomerReject]");
        f.OleDbDest("Write customers",f.RowCount("Count customers",split.Out("Valid"),"User::RowsLoaded").Out(),wh,"[stg].[Customer]");
        p.Chain(clear,f.Task,Log(p,wh));

        p = PackageWithCounts(project,"Export_TerritorySales");
        p.ExprVar("ExportFile","","@[$Project::ExportFolder] + \"\\\\TerritorySales_\" + " + Ssis.YyyyMm(DateParam) + " + \".csv\"");
        f = p.DataFlow("Export monthly sales");
        const string query = "SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE OrderDate >= '{0}01' AND OrderDate < DATEADD(month,1,CAST('{0}01' AS date))";
        p.ExprVar("OrderQuery",string.Format(query,"202611"),"\"" + string.Format(query,"\" + " + Ssis.YyyyMm(DateParam) + " + \"") + "\"");
        var orders = f.SourceFromVariable("Read monthly orders",src,"User::OrderQuery");
        var lookup = f.Lookup("Find staged customer",orders.Out(),wh,"SELECT CustomerID,TerritoryID,CustomerType FROM stg.Customer",new[]{"CustomerID=CustomerID"},new[]{"TerritoryID","CustomerType"},noMatch:"redirect");
        f.RowCount("Count unmatched orders",lookup.NoMatch,"User::RowsRejected");
        var totals = f.Aggregate("Group territory sales",lookup.Match,Agg.GroupBy("TerritoryID"),Agg.GroupBy("CustomerType"),Agg.Count("SalesOrderID","OrderCount"),Agg.Sum("TotalDue"));
        var metrics = f.Derived("Calculate sales metrics",totals.Out(),
            new Col("AvgOrderValue","numeric(18,2)","(DT_NUMERIC,18,2)ROUND((DT_NUMERIC,28,8)TotalDue / (DT_I8)OrderCount,2)"),
            new Col("SalesBand","wstr(6)","TotalDue >= 50000 ? \"High\" : \"Normal\""));
        var sorted = f.Sort("Sort territory sales",metrics.Out(),new[]{"TerritoryID","CustomerType"});
        var exported = f.RowCount("Count exported groups",sorted.Out(),"User::RowsLoaded");
        f.FlatFileDest("Write sales CSV",exported.Out(),"Sales CSV",Path.Combine(folder,"TerritorySales_202611.csv"),new[]{"TerritoryID","CustomerType","OrderCount","TotalDue","AvgOrderValue","SalesBand"});
        p.Connections["Sales CSV"].Expr("ConnectionString","@[User::ExportFile]");
        p.Chain(f.Task,Log(p,wh));
        return project.Save(Path.GetFullPath("CustomerSales.ispac")) == 0 ? 0 : 2;
    }
}

