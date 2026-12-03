using System;
using System.IO;
using Microsoft.SqlServer.Dts.Runtime;

internal static class Build
{
    private const string LoadDate = "@[$Project::LoadDate]";
    private const string ExportFolder = "@[$Project::ExportFolder]";

    private static int Main(string[] args)
    {
        string root = Directory.GetCurrentDirectory();
        string output = Path.Combine(root, "out");
        var project = new SsisProject("CustomerSales");
        project.Param("LoadDate", TypeCode.DateTime, new DateTime(2026, 11, 1));
        project.Param("ExportFolder", TypeCode.String, output);
        var source = project.OleDb("Source", "localhost", "SsisCmp_Source");
        var warehouse = project.OleDb("Warehouse", "localhost", "SsisCmp_r15_sol62low_mcp");

        AddStagePackage(project, source, warehouse);
        AddExportPackage(project, source, warehouse, output);
        return project.Save(Path.Combine(root, "CustomerSales.ispac")) == 0 ? 0 : 2;
    }

    private static void AddStagePackage(SsisProject project, ConnectionManager source, ConnectionManager warehouse)
    {
        var package = project.Package("Stg_Customer");
        package.Var("RowsLoaded", 0);
        package.Var("RowsRejected", 0);
        var clear = package.SqlTask("Clear customer staging", warehouse,
            "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");
        var flow = package.DataFlow("Stage customers");
        var customers = flow.Source("Read customers and people", source, @"
SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID,
       p.FirstName, p.LastName, e.EmailAddress
FROM Sales.Customer AS c
JOIN Person.Person AS p ON c.PersonID = p.BusinessEntityID
LEFT JOIN Person.EmailAddress AS e ON p.BusinessEntityID = e.BusinessEntityID;");
        var derived = flow.Derived("Derive customer attributes", customers.Out(),
            new Col("FullName", "wstr(110)", "(DT_WSTR,110)(UPPER(TRIM(LastName)) + " + Ssis.Str(", ") + " + TRIM(FirstName))"),
            new Col("CustomerType", "wstr(10)", "(DT_WSTR,10)(ISNULL(StoreID) ? " + Ssis.Str("Individual") + " : " + Ssis.Str("Store") + ")"),
            new Col("EmailDomain", "wstr(50)", "(DT_WSTR,50)(ISNULL(EmailAddress) ? " + Ssis.Str("(none)") +
                " : LOWER(SUBSTRING(EmailAddress, FINDSTRING(EmailAddress, " + Ssis.Str("@") + ", 1) + 1, 50)))"),
            new Col("LoadDate", "dbdate", "(DT_DBDATE)" + LoadDate));
        var split = flow.Split("Separate missing territories", derived.Out(), "Accepted",
            "Rejected", "ISNULL(TerritoryID)");
        var accepted = flow.RowCount("Count staged customers", split.Out("Accepted"), "User::RowsLoaded");
        flow.OleDbDest("Write staged customers", accepted.Out(), warehouse, "[stg].[Customer]");

        var reason = flow.Derived("Add rejection reason", split.Out("Rejected"),
            new Col("RejectReason", "wstr(50)", "(DT_WSTR,50)" + Ssis.Str("Missing TerritoryID")));
        var rejected = flow.RowCount("Count rejected customers", reason.Out(), "User::RowsRejected");
        flow.OleDbDest("Write rejected customers", rejected.Out(), warehouse, "[stg].[CustomerReject]");
        package.Chain(clear, flow.Task, AddRunLog(package, warehouse));
    }

    private static void AddExportPackage(SsisProject project, ConnectionManager source, ConnectionManager warehouse, string output)
    {
        var package = project.Package("Export_TerritorySales");
        package.Var("RowsLoaded", 0);
        package.Var("RowsRejected", 0);
        string month = Ssis.YyyyMm(LoadDate);
        string initialFile = Path.Combine(output, "TerritorySales_202611.csv");
        package.ExprVar("ExportDirectory", output, ExportFolder);
        package.ExprVar("ExportFile", initialFile,
            Ssis.PathJoin(ExportFolder, Ssis.Cat(Ssis.Str("TerritorySales_"), month, Ssis.Str(".csv"))));
        var createFolder = package.CreateFolder("Ensure export folder exists", "User::ExportDirectory");

        const string select = "SELECT CustomerID, TotalDue FROM Sales.SalesOrderHeader";
        package.ExprVar("OrderQuery", select + " WHERE 1 = 0", Ssis.Cat(
            Ssis.Str(select + " WHERE OrderDate >= '"), month,
            Ssis.Str("01' AND OrderDate < DATEADD(month, 1, '"), month, Ssis.Str("01')")));

        var flow = package.DataFlow("Export monthly territory sales");
        flow.Task.DelayValidation = true;
        var orders = flow.SourceFromVariable("Read orders in load month", source, "User::OrderQuery");
        var lookup = flow.Lookup("Find staged customers", orders.Out(), warehouse,
            "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",
            new[] { "CustomerID" }, new[] { "TerritoryID", "CustomerType" });
        flow.RowCount("Count unmatched orders", lookup.NoMatch, "User::RowsRejected");
        var grouped = flow.Aggregate("Summarize sales by territory and customer type", lookup.Match,
            Agg.GroupBy("TerritoryID"), Agg.GroupBy("CustomerType"), Agg.CountAll("OrderCount"), Agg.Sum("TotalDue"));
        var derived = flow.Derived("Calculate average and sales band", grouped.Out(),
            new Col("AvgOrderValue", "numeric(18,2)", "(DT_NUMERIC,18,2)ROUND((DT_NUMERIC,24,8)TotalDue / (DT_NUMERIC,20,0)OrderCount, 2)"),
            new Col("SalesBand", "wstr(6)", "(DT_WSTR,6)(TotalDue >= 50000 ? " + Ssis.Str("High") + " : " + Ssis.Str("Normal") + ")"));
        var sorted = flow.Sort("Sort territory sales", derived.Out(), new[] { "TerritoryID", "CustomerType" });
        var counted = flow.RowCount("Count exported groups", sorted.Out(), "User::RowsLoaded");
        flow.FlatFileDest("Write territory sales CSV", counted.Out(), "Territory Sales CSV", initialFile,
            new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" });
        package.Connections["Territory Sales CSV"].Expr("ConnectionString", "@[User::ExportFile]");
        package.Chain(createFolder, flow.Task, AddRunLog(package, warehouse));
    }

    private static TaskHost AddRunLog(Package package, ConnectionManager warehouse)
    {
        return package.SqlTask("Log package run", warehouse, "SELECT 1").Expr("SqlStatementSource", Ssis.Cat(
            Ssis.Str("INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'"),
            "@[System::PackageName]", Ssis.Str("', CONVERT(date, '"), Ssis.IsoDate(LoadDate),
            Ssis.Str("', 23), "), "(DT_WSTR,12)@[User::RowsLoaded]", Ssis.Str(", "),
            "(DT_WSTR,12)@[User::RowsRejected]", Ssis.Str(");")));
    }
}
