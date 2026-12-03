using System;
using System.IO;
using Microsoft.SqlServer.Dts.Runtime;

static class Build
{
    const string LoadDate = "@[$Project::LoadDate]";
    const string ExportFolder = "@[$Project::ExportFolder]";

    static int Main(string[] args)
    {
        string folder = Path.GetFullPath(args[0]);
        var project = new SsisProject("CustomerSales");
        project.Param("LoadDate", TypeCode.DateTime, new DateTime(2026, 11, 1));
        project.Param("ExportFolder", TypeCode.String, folder);
        var source = project.OleDb("Source", "localhost", "SsisCmp_Source");
        var warehouse = project.OleDb("Warehouse", "localhost", args[1]);

        StageCustomers(project.Package("Stg_Customer"), source, warehouse);
        ExportTerritorySales(project.Package("Export_TerritorySales"), source, warehouse, folder);

        return project.Save(Path.GetFullPath("CustomerSales.ispac")) == 0 ? 0 : 2;
    }

    static void StageCustomers(Package package, ConnectionManager source, ConnectionManager warehouse)
    {
        var log = AddRunLog(package, warehouse);
        var clear = package.SqlTask("Clear customer staging", warehouse,
            "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");
        var flow = package.DataFlow("Stage and reject customers");
        var customers = flow.Source("Read customers and email", source, @"
SELECT c.CustomerID, c.AccountNumber, p.FirstName, p.LastName, c.StoreID, c.TerritoryID, e.EmailAddress
FROM Sales.Customer AS c
JOIN Person.Person AS p ON c.PersonID = p.BusinessEntityID
LEFT JOIN Person.EmailAddress AS e ON p.BusinessEntityID = e.BusinessEntityID");
        var attributes = flow.Derived("Derive customer attributes", customers.Out(),
            new Col("FullName", "wstr(110)", "(DT_WSTR,110)(UPPER(TRIM(LastName)) + " + Ssis.Str(", ") + " + TRIM(FirstName))"),
            new Col("CustomerType", "wstr(10)", "(DT_WSTR,10)(ISNULL(StoreID) ? " + Ssis.Str("Individual") + " : " + Ssis.Str("Store") + ")"),
            new Col("EmailDomain", "wstr(50)", "(DT_WSTR,50)(ISNULL(EmailAddress) ? " + Ssis.Str("(none)") +
                " : LOWER(SUBSTRING(EmailAddress, FINDSTRING(EmailAddress, " + Ssis.Str("@") + ", 1) + 1, 50)))"),
            new Col("LoadDate", "dbdate", "(DT_DBDATE)" + LoadDate));
        var split = flow.Split("Split by territory availability", attributes.Out(), "Accepted",
            "Missing territory", "ISNULL(TerritoryID)");
        var loaded = flow.RowCount("Count staged customers", split.Out("Accepted"), "User::RowsLoaded");
        flow.OleDbDest("Write staged customers", loaded.Out(), warehouse, "[stg].[Customer]");

        var reasons = flow.Derived("Set reject reason", split.Out("Missing territory"),
            new Col("RejectReason", "wstr(50)", "(DT_WSTR,50)" + Ssis.Str("Missing TerritoryID")));
        var rejected = flow.RowCount("Count rejected customers", reasons.Out(), "User::RowsRejected");
        flow.OleDbDest("Write rejected customers", rejected.Out(), warehouse, "[stg].[CustomerReject]");
        package.Chain(clear, flow.Task, log);
    }

    static void ExportTerritorySales(Package package, ConnectionManager source, ConnectionManager warehouse, string folder)
    {
        var log = AddRunLog(package, warehouse);
        string month = Ssis.YyyyMm(LoadDate);
        package.ExprVar("Folder", folder, ExportFolder);
        package.ExprVar("ExportFile", "", Ssis.PathJoin(ExportFolder,
            Ssis.Cat(Ssis.Str("TerritorySales_"), month, Ssis.Str(".csv"))));
        var createFolder = package.CreateFolder("Ensure export folder exists", "User::Folder");
        const string select = "SELECT CustomerID, TotalDue FROM Sales.SalesOrderHeader";
        package.ExprVar("SourceQuery", select + " WHERE 1 = 0", Ssis.Cat(
            Ssis.Str(select + " WHERE OrderDate >= '"), month,
            Ssis.Str("01' AND OrderDate < DATEADD(month, 1, '"), month, Ssis.Str("01')")));

        var flow = package.DataFlow("Summarize and export monthly sales");
        var orders = flow.SourceFromVariable("Read orders in load month", source, "User::SourceQuery");
        var lookup = flow.Lookup("Find staged customer", orders.Out(), warehouse,
            "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",
            new[] { "CustomerID" }, new[] { "TerritoryID", "CustomerType" }, noMatch: "redirect");
        flow.RowCount("Count and drop unmatched orders", lookup.NoMatch, "User::RowsRejected");

        var totals = flow.Aggregate("Summarize territory and customer type", lookup.Match,
            Agg.GroupBy("TerritoryID"), Agg.GroupBy("CustomerType"), Agg.CountAll("OrderCount"), Agg.Sum("TotalDue"));
        var derives = flow.Derived("Calculate order average and sales band", totals.Out(),
            new Col("AvgOrderValue", "numeric(18,2)", "(DT_NUMERIC,18,2)ROUND((DT_NUMERIC,19,4)TotalDue / (DT_NUMERIC,12,0)OrderCount, 2)"),
            new Col("SalesBand", "wstr(6)", "TotalDue >= 50000 ? " + Ssis.Str("High") + " : " + Ssis.Str("Normal")));
        var sorted = flow.Sort("Sort by territory and customer type", derives.Out(), new[] { "TerritoryID", "CustomerType" });
        var loaded = flow.RowCount("Count exported groups", sorted.Out(), "User::RowsLoaded");
        flow.FlatFileDest("Write territory sales CSV", loaded.Out(), "Export CSV",
            Path.Combine(folder, "TerritorySales_202611.csv"),
            new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" });
        package.Connections["Export CSV"].Expr("ConnectionString", "@[User::ExportFile]");
        package.Chain(createFolder, flow.Task, log);
    }

    static TaskHost AddRunLog(Package package, ConnectionManager warehouse)
    {
        package.Var("RowsLoaded", 0);
        package.Var("RowsRejected", 0);
        return package.SqlTask("Log package run", warehouse, "SELECT 1").Expr("SqlStatementSource", Ssis.Cat(
            Ssis.Str("INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'"),
            "@[System::PackageName]", Ssis.Str("', '"), Ssis.IsoDate(LoadDate), Ssis.Str("', "),
            "(DT_WSTR,12)@[User::RowsLoaded]", Ssis.Str(", "), "(DT_WSTR,12)@[User::RowsRejected]", Ssis.Str(");")));
    }
}
