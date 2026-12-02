using System;
using System.IO;
using Microsoft.SqlServer.Dts.Runtime;

static class Build
{
    const string DateParam = "@[$Project::LoadDate]";

    static TaskHost Audit(Package p, ConnectionManager warehouse)
    {
        return p.SqlTask("Record package run", warehouse, "SELECT 1").Expr("SqlStatementSource",
            Ssis.Cat(Ssis.Str("INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'"),
                "@[System::PackageName]", Ssis.Str("','"), Ssis.IsoDate(DateParam), Ssis.Str("',"),
                "(DT_WSTR,12)@[User::RowsLoaded]", Ssis.Str(","), "(DT_WSTR,12)@[User::RowsRejected]", Ssis.Str(")")));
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
        var folder = Path.GetFullPath("out");
        Directory.CreateDirectory(folder);
        var project = new SsisProject("CustomerSales");
        project.Param("LoadDate", TypeCode.DateTime, new DateTime(2026,11,1));
        project.Param("ExportFolder", TypeCode.String, folder);
        var source = project.OleDb("Source", "localhost", "SsisCmp_Source");
        var wh = project.OleDb("Warehouse", "localhost", "SsisCmp_R4_Astra");

        var stage = PackageWithCounts(project, "Stg_Customer");
        var clear = stage.SqlTask("Clear staging tables", wh, "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");
        var load = stage.DataFlow("Stage customers");
        var customers = load.Source("Read customers", source, @"SELECT c.CustomerID,c.AccountNumber,c.TerritoryID,c.StoreID,p.FirstName,p.LastName,e.EmailAddress
            FROM Sales.Customer c JOIN Person.Person p ON p.BusinessEntityID=c.PersonID
            LEFT JOIN Person.EmailAddress e ON e.BusinessEntityID=c.PersonID");
        var fields = load.Derived("Format customers", customers.Out(),
            new Col("FullName","wstr(110)","(DT_WSTR,110)(UPPER(TRIM(LastName)) + \", \" + TRIM(FirstName))"),
            new Col("CustomerType","wstr(10)","(DT_WSTR,10)(ISNULL(StoreID) ? \"Individual\" : \"Store\")"),
            new Col("EmailDomain","wstr(50)","(DT_WSTR,50)(ISNULL(EmailAddress) ? \"(none)\" : LOWER(RIGHT(EmailAddress,LEN(EmailAddress)-FINDSTRING(EmailAddress,\"@\",1))))"),
            new Col("LoadDate","dbdate","(DT_DBDATE)" + DateParam),
            new Col("RejectReason","wstr(50)","(DT_WSTR,50)\"Missing TerritoryID\""));
        var split = load.Split("Check territory", fields.Out(), "Accepted", "Rejected", "ISNULL(TerritoryID)");
        load.OleDbDest("Write customers",load.RowCount("Count accepted", split.Out("Accepted"),"User::RowsLoaded").Out(),wh,"[stg].[Customer]");
        load.OleDbDest("Write rejects",load.RowCount("Count rejected", split.Out("Rejected"),"User::RowsRejected").Out(),wh,"[stg].[CustomerReject]");
        stage.Chain(clear,load.Task,Audit(stage,wh));

        var export = PackageWithCounts(project, "Export_TerritorySales");
        string ym = Ssis.YyyyMm(DateParam);
        export.ExprVar("ExportFile","",Ssis.PathJoin("@[$Project::ExportFolder]",Ssis.Cat(Ssis.Str("TerritorySales_"),ym,Ssis.Str(".csv"))));
        export.ExprVar("Folder","","@[$Project::ExportFolder]");
        var mkdir = export.CreateFolder("Create export folder","User::Folder");
        const string orders = "SELECT SalesOrderID,CustomerID,TotalDue FROM Sales.SalesOrderHeader WHERE ";
        export.ExprVar("OrderQuery",orders+"1=0",Ssis.Cat(Ssis.Str(orders+"OrderDate >= '"),ym,Ssis.Str("01' AND OrderDate < DATEADD(month,1,'"),ym,Ssis.Str("01')")));
        var flow = export.DataFlow("Export territory sales");
        var input = flow.SourceFromVariable("Read monthly orders",source,"User::OrderQuery");
        var lookup = flow.Lookup("Find customer",input.Out(),wh,"SELECT CustomerID,TerritoryID,CustomerType FROM stg.Customer",
            new[]{"CustomerID"},new[]{"TerritoryID","CustomerType"});
        flow.RowCount("Count unmatched orders",lookup.NoMatch,"User::RowsRejected");
        var totals = flow.Aggregate("Group sales",lookup.Match,Agg.GroupBy("TerritoryID"),Agg.GroupBy("CustomerType"),
            Agg.Count("SalesOrderID","OrderCount"),Agg.Sum("TotalDue"));
        var metrics = flow.Derived("Calculate sales metrics",totals.Out(),
            new Col("AvgOrderValue","numeric(18,2)","(DT_NUMERIC,18,2)ROUND((DT_NUMERIC,28,8)TotalDue / (DT_NUMERIC,18,0)OrderCount,2)"),
            new Col("SalesBand","wstr(6)","(DT_WSTR,6)(TotalDue >= 50000 ? \"High\" : \"Normal\")"));
        var sorted = flow.Sort("Sort sales",metrics.Out(),new[]{"TerritoryID","CustomerType"});
        var counted = flow.RowCount("Count export rows",sorted.Out(),"User::RowsLoaded");
        flow.FlatFileDest("Write sales",counted.Out(),"Sales CSV",Path.Combine(folder,"TerritorySales_202611.csv"),
            new[]{"TerritoryID","CustomerType","OrderCount","TotalDue","AvgOrderValue","SalesBand"});
        export.Connections["Sales CSV"].Expr("ConnectionString","@[User::ExportFile]");
        export.Chain(mkdir,flow.Task,Audit(export,wh));
        return project.Save(Path.GetFullPath("CustomerSales.ispac"));
    }
}
