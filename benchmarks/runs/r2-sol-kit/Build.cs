using System;
using System.IO;
using Microsoft.SqlServer.Dts.Runtime;

static class Build
{
    const string LoadDate = "@[$Project::LoadDate]";
    const string FileName = "TerritorySales_202611.csv";

    static int Main()
    {
        string exportFolder = Path.GetFullPath("out");
        Directory.CreateDirectory(exportFolder);

        var project = new SsisProject("CustomerSales");
        project.Param("LoadDate", TypeCode.DateTime, new DateTime(2026, 11, 1));
        project.Param("ExportFolder", TypeCode.String, exportFolder);
        var source = project.OleDb("Source", "localhost", "SsisCmp_Source");
        var warehouse = project.OleDb("Warehouse", "localhost", "SsisCmp_R2_SolKit");

        BuildStaging(project, source, warehouse);
        BuildExport(project, source, warehouse, exportFolder);

        return project.Save("CustomerSales.ispac") == 0 ? 0 : 2;
    }

    static void BuildStaging(SsisProject project, ConnectionManager source, ConnectionManager warehouse)
    {
        var package = project.Package("Stg_Customer");
        AddCounters(package);
        var clear = package.SqlTask("Clear customer staging", warehouse,
            "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");

        var flow = package.DataFlow("Stage customers");
        var customers = flow.Source("Read customers and email addresses", source, @"
SELECT c.CustomerID, c.AccountNumber, p.FirstName, p.LastName, c.StoreID, c.TerritoryID, e.EmailAddress
FROM Sales.Customer AS c
INNER JOIN Person.Person AS p ON p.BusinessEntityID = c.PersonID
LEFT JOIN Person.EmailAddress AS e ON e.BusinessEntityID = p.BusinessEntityID");

        var details = flow.Derived("Derive customer details", customers.Out(),
            new Col("FullName", "wstr(110)", "(DT_WSTR,110)(UPPER(TRIM(LastName)) + \", \" + TRIM(FirstName))"),
            new Col("CustomerType", "wstr(10)", "(DT_WSTR,10)(ISNULL(StoreID) ? \"Individual\" : \"Store\")"),
            new Col("EmailDomain", "wstr(50)",
                "(DT_WSTR,50)(ISNULL(EmailAddress) ? \"(none)\" : LOWER(SUBSTRING(EmailAddress, FINDSTRING(EmailAddress,\"@\",1) + 1, 50)))"),
            new Col("LoadDate", "dbdate", "(DT_DBDATE)" + LoadDate));

        var split = flow.Split("Separate customers missing a territory", details.Out(),
            "Valid customers", "Missing territory", "ISNULL(TerritoryID)");
        var valid = flow.RowCount("Count staged customers", split.Out("Valid customers"), "User::RowsLoaded");
        flow.OleDbDest("Write customers", valid.Out(), warehouse, "[stg].[Customer]");

        var reasons = flow.Derived("Set reject reason", split.Out("Missing territory"),
            new Col("RejectReason", "wstr(50)", "(DT_WSTR,50)\"Missing TerritoryID\""));
        var rejected = flow.RowCount("Count rejected customers", reasons.Out(), "User::RowsRejected");
        flow.OleDbDest("Write customer rejects", rejected.Out(), warehouse, "[stg].[CustomerReject]");

        package.Chain(clear, flow.Task, LogRun(package, warehouse));
    }

    static void BuildExport(SsisProject project, ConnectionManager source, ConnectionManager warehouse,
        string exportFolder)
    {
        var package = project.Package("Export_TerritorySales");
        AddCounters(package);

        var file = Path.Combine(exportFolder, FileName);
        package.ExprVar("ExportFile", file,
            "@[$Project::ExportFolder] + \"\\\\TerritorySales_\" + " + Ssis.YyyyMm(LoadDate) + " + \".csv\"");

        const string select = "SELECT CustomerID, TotalDue FROM Sales.SalesOrderHeader";
        package.ExprVar("OrderQuery", select + " WHERE 1 = 0",
            "\"" + select + " WHERE OrderDate >= CONVERT(date,'\" + " + Ssis.YyyyMm(LoadDate) +
            " + \"01',112) AND OrderDate < DATEADD(month,1,CONVERT(date,'\" + " + Ssis.YyyyMm(LoadDate) +
            " + \"01',112))\"");

        var flow = package.DataFlow("Export monthly sales by territory and customer type");
        var orders = flow.SourceFromVariable("Read orders for the load month", source, "User::OrderQuery");
        var customers = flow.Lookup("Find staged customer", orders.Out(), warehouse,
            "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",
            new[] { "CustomerID" }, new[] { "TerritoryID", "CustomerType" }, noMatch: "redirect");
        flow.RowCount("Count orders without a staged customer", customers.NoMatch, "User::RowsRejected");

        var totals = flow.Aggregate("Aggregate sales by territory and customer type", customers.Match,
            Agg.GroupBy("TerritoryID"), Agg.GroupBy("CustomerType"), Agg.CountAll("OrderCount"), Agg.Sum("TotalDue"));
        var metrics = flow.Derived("Calculate average order value and sales band", totals.Out(),
            new Col("AvgOrderValue", "numeric(18,2)",
                "(DT_NUMERIC,18,2)ROUND((DT_NUMERIC,28,4)TotalDue / (DT_NUMERIC,20,0)OrderCount, 2)"),
            new Col("SalesBand", "wstr(6)", "(DT_WSTR,6)(TotalDue >= 50000 ? \"High\" : \"Normal\")"));
        var sorted = flow.Sort("Sort by territory and customer type", metrics.Out(), new[] { "TerritoryID", "CustomerType" });
        var counted = flow.RowCount("Count export rows", sorted.Out(), "User::RowsLoaded");
        flow.FlatFileDest("Write territory sales CSV", counted.Out(), "Territory Sales CSV", file,
            new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" });
        package.Connections["Territory Sales CSV"].Expr("ConnectionString", "@[User::ExportFile]");

        package.Chain(flow.Task, LogRun(package, warehouse));
    }

    static void AddCounters(Package package)
    {
        package.Var("RowsLoaded", 0);
        package.Var("RowsRejected", 0);
    }

    static TaskHost LogRun(Package package, ConnectionManager warehouse)
    {
        return package.SqlTask("Log package run", warehouse, "SELECT 1;")
            .Expr("SqlStatementSource",
                "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\" + " +
                "REPLACE(@[System::PackageName], \"'\", \"''\") + \"', CONVERT(date, '\" + " +
                Ssis.IsoDate(LoadDate) + " + \"', 23), \" + (DT_WSTR,12)@[User::RowsLoaded] + \", \" + " +
                "(DT_WSTR,12)@[User::RowsRejected] + \");\"");
    }
}
