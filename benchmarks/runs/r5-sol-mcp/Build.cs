using System;
using System.IO;
using Microsoft.SqlServer.Dts.Runtime;

static class Build
{
    const string LoadDate = "@[$Project::LoadDate]";
    const string ExportFolder = "@[$Project::ExportFolder]";
    const string Loaded = "User::RowsLoaded";
    const string Rejected = "User::RowsRejected";

    static void AddCounts(Package package)
    {
        package.Var("RowsLoaded", 0);
        package.Var("RowsRejected", 0);
    }

    static TaskHost LogRun(Package package, ConnectionManager warehouse)
    {
        return package.SqlTask("Log run", warehouse, "SELECT 1").Expr("SqlStatementSource",
            Ssis.Cat(
                Ssis.Str("INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'"),
                "@[System::PackageName]", Ssis.Str("', '"), Ssis.IsoDate(LoadDate), Ssis.Str("', "),
                "(DT_WSTR,12)@[" + Loaded + "]", Ssis.Str(", "),
                "(DT_WSTR,12)@[" + Rejected + "]", Ssis.Str(");")));
    }

    static void BuildStaging(Package package, ConnectionManager source, ConnectionManager warehouse)
    {
        AddCounts(package);
        var clear = package.SqlTask("Clear staging", warehouse,
            "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");
        var flow = package.DataFlow("Stage customers");
        var customers = flow.Source("Read customers", source, @"
SELECT c.CustomerID, c.AccountNumber, p.FirstName, p.LastName, c.StoreID, c.TerritoryID, e.EmailAddress
FROM Sales.Customer AS c
JOIN Person.Person AS p ON p.BusinessEntityID = c.PersonID
LEFT JOIN Person.EmailAddress AS e ON e.BusinessEntityID = p.BusinessEntityID");
        var derived = flow.Derived("Derive customer details", customers.Out(),
            new Col("FullName", "wstr(110)", "(DT_WSTR,110)(UPPER(TRIM(LastName)) + \", \" + TRIM(FirstName))"),
            new Col("CustomerType", "wstr(10)", "(DT_WSTR,10)(ISNULL(StoreID) ? \"Individual\" : \"Store\")"),
            new Col("EmailDomain", "wstr(50)", "(DT_WSTR,50)(ISNULL(EmailAddress) ? \"(none)\" : LOWER(SUBSTRING(EmailAddress, FINDSTRING(EmailAddress, \"@\", 1) + 1, 50)))"),
            new Col("LoadDate", "dbdate", "(DT_DBDATE)" + LoadDate));
        var split = flow.Split("Check territory", derived.Out(), "Valid", "Missing territory", "ISNULL(TerritoryID)");
        var rejected = flow.Derived("Set reject reason", split.Out("Missing territory"),
            new Col("RejectReason", "wstr(50)", "(DT_WSTR,50)\"Missing TerritoryID\""));
        var rejectedCount = flow.RowCount("Count customer rejects", rejected.Out(), Rejected);
        flow.OleDbDest("Write customer rejects", rejectedCount.Out(), warehouse, "[stg].[CustomerReject]");
        var loadedCount = flow.RowCount("Count staged customers", split.Out("Valid"), Loaded);
        flow.OleDbDest("Write staged customers", loadedCount.Out(), warehouse, "[stg].[Customer]");
        package.Chain(clear, flow.Task, LogRun(package, warehouse));
    }

    static void BuildExport(Package package, ConnectionManager source, ConnectionManager warehouse, string folder)
    {
        AddCounts(package);
        string month = Ssis.YyyyMm(LoadDate);
        string initialFile = Path.Combine(folder, "TerritorySales_202611.csv");
        package.ExprVar("Folder", folder, ExportFolder);
        package.ExprVar("ExportFile", initialFile, Ssis.PathJoin(ExportFolder,
            Ssis.Cat(Ssis.Str("TerritorySales_"), month, Ssis.Str(".csv"))));
        var createFolder = package.CreateFolder("Create export folder", "User::Folder");
        const string orderQuery = "SELECT CustomerID, TotalDue FROM Sales.SalesOrderHeader";
        package.ExprVar("SourceQuery", orderQuery + " WHERE 1 = 0", Ssis.Cat(
            Ssis.Str(orderQuery + " WHERE OrderDate >= '"), month,
            Ssis.Str("01' AND OrderDate < DATEADD(month, 1, '"), month, Ssis.Str("01')")));

        var flow = package.DataFlow("Export territory sales");
        var orders = flow.SourceFromVariable("Read orders for month", source, "User::SourceQuery");
        var customer = flow.Lookup("Find staged customer", orders.Out(), warehouse,
            "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",
            new[] { "CustomerID" }, new[] { "TerritoryID", "CustomerType" });
        flow.RowCount("Count unmatched orders", customer.NoMatch, Rejected);
        var totals = flow.Aggregate("Summarize orders", customer.Match,
            Agg.GroupBy("TerritoryID"), Agg.GroupBy("CustomerType"),
            Agg.CountAll("OrderCount"), Agg.Sum("TotalDue"));
        var derived = flow.Derived("Calculate sales measures", totals.Out(),
            new Col("AvgOrderValue", "numeric(18,2)", "(DT_NUMERIC,18,2)ROUND((DT_NUMERIC,24,4)TotalDue / (DT_NUMERIC,20,0)OrderCount, 2)"),
            new Col("SalesBand", "wstr(6)", "(DT_WSTR,6)(TotalDue >= 50000 ? \"High\" : \"Normal\")"));
        var sort = flow.Sort("Sort territory sales", derived.Out(), new[] { "TerritoryID", "CustomerType" });
        var count = flow.RowCount("Count exported rows", sort.Out(), Loaded);
        flow.FlatFileDest("Write territory CSV", count.Out(), "Territory CSV", initialFile,
            new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" });
        package.Connections["Territory CSV"].Expr("ConnectionString", "@[User::ExportFile]");
        package.Chain(createFolder, flow.Task, LogRun(package, warehouse));
    }

    static int Main(string[] args)
    {
        string folder = Path.GetFullPath("out");
        var project = new SsisProject("CustomerSales");
        project.Param("LoadDate", TypeCode.DateTime, new DateTime(2026, 11, 1));
        project.Param("ExportFolder", TypeCode.String, folder);
        var source = project.OleDb("Source", "localhost", "SsisCmp_Source");
        var warehouse = project.OleDb("Warehouse", "localhost", "SsisCmp_R5_Sol");
        BuildStaging(project.Package("Stg_Customer"), source, warehouse);
        BuildExport(project.Package("Export_TerritorySales"), source, warehouse, folder);
        return project.Save(Path.GetFullPath("CustomerSales.ispac")) == 0 ? 0 : 2;
    }
}
