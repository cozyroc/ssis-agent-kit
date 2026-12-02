using System;
using System.IO;

static class Build
{
    const string Date = "@[$Project::LoadDate]";
    const string Folder = "@[$Project::ExportFolder]";

    static int Main()
    {
        string output = Path.GetFullPath("out");
        Directory.CreateDirectory(output);
        var project = new SsisProject("CustomerSales");
        project.Param("LoadDate", TypeCode.DateTime, new DateTime(2026, 11, 1));
        project.Param("ExportFolder", TypeCode.String, output);
        var source = project.OleDb("Source", "localhost", "SsisCmp_Source");
        var warehouse = project.OleDb("Warehouse", "localhost", "SsisCmp_R4_Sol");

        var stage = project.Package("Stg_Customer");
        stage.Var("RowsLoaded", 0);
        stage.Var("RowsRejected", 0);
        var truncate = stage.SqlTask("Clear staging", warehouse,
            "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");
        var stageFlow = stage.DataFlow("Stage customers");
        var customers = stageFlow.Source("Read customers", source, @"
SELECT c.CustomerID, c.AccountNumber, p.FirstName, p.LastName,
       c.StoreID, c.TerritoryID, e.EmailAddress
FROM Sales.Customer AS c
JOIN Person.Person AS p ON p.BusinessEntityID = c.PersonID
LEFT JOIN Person.EmailAddress AS e ON e.BusinessEntityID = p.BusinessEntityID");
        var derived = stageFlow.Derived("Normalize customer", customers.Out(),
            new Col("FullName", "wstr(110)", "(DT_WSTR,110)(UPPER(TRIM(LastName)) + " + Ssis.Str(", ") + " + TRIM(FirstName))"),
            new Col("CustomerType", "wstr(10)", "ISNULL(StoreID) ? " + Ssis.Str("Individual") + " : " + Ssis.Str("Store")),
            new Col("EmailDomain", "wstr(50)", "ISNULL(EmailAddress) ? " + Ssis.Str("(none)") +
                " : LOWER(SUBSTRING(EmailAddress, FINDSTRING(EmailAddress, " + Ssis.Str("@") + ", 1) + 1, 50))"),
            new Col("LoadDate", "dbdate", "(DT_DBDATE)" + Date));
        var split = stageFlow.Split("Check territory", derived.Out(), "Valid", "Missing", "ISNULL(TerritoryID)");
        var loaded = stageFlow.RowCount("Count loaded customers", split.Out("Valid"), "User::RowsLoaded");
        stageFlow.OleDbDest("Write customers", loaded.Out(), warehouse, "[stg].[Customer]");
        var reason = stageFlow.Derived("Set reject reason", split.Out("Missing"),
            new Col("RejectReason", "wstr(50)", Ssis.Str("Missing TerritoryID")));
        var rejected = stageFlow.RowCount("Count rejected customers", reason.Out(), "User::RowsRejected");
        stageFlow.OleDbDest("Write rejects", rejected.Out(), warehouse, "[stg].[CustomerReject]");
        stage.Chain(truncate, stageFlow.Task, Log(stage, warehouse));

        var export = project.Package("Export_TerritorySales");
        export.Var("RowsLoaded", 0);
        export.Var("RowsRejected", 0);
        export.ExprVar("Folder", output, Folder);
        string month = Ssis.YyyyMm(Date);
        string initialFile = Path.Combine(output, "TerritorySales_202611.csv");
        export.ExprVar("ExportFile", initialFile,
            Ssis.PathJoin(Folder, Ssis.Cat(Ssis.Str("TerritorySales_"), month, Ssis.Str(".csv"))));
        const string ordersQuery = "SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE ";
        export.ExprVar("SourceQuery", ordersQuery + "1 = 0",
            Ssis.Cat(Ssis.Str(ordersQuery + "OrderDate >= '"), month,
                Ssis.Str("01' AND OrderDate < DATEADD(month, 1, '"), month, Ssis.Str("01')")));
        var mkdir = export.CreateFolder("Create export folder", "User::Folder");
        var exportFlow = export.DataFlow("Export territory sales");
        var orders = exportFlow.SourceFromVariable("Read monthly orders", source, "User::SourceQuery");
        var lookup = exportFlow.Lookup("Find staged customer", orders.Out(), warehouse,
            "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",
            new[] { "CustomerID" }, new[] { "TerritoryID", "CustomerType" });
        exportFlow.RowCount("Count unmatched orders", lookup.NoMatch, "User::RowsRejected");
        var totals = exportFlow.Aggregate("Summarize territory sales", lookup.Match,
            Agg.GroupBy("TerritoryID"), Agg.GroupBy("CustomerType"),
            Agg.Count("SalesOrderID", "OrderCount"), Agg.Sum("TotalDue"));
        var metrics = exportFlow.Derived("Calculate sales metrics", totals.Out(),
            new Col("AvgOrderValue", "numeric(18,2)",
                "(DT_NUMERIC,18,2)ROUND((DT_R8)TotalDue / (DT_R8)OrderCount, 2)"),
            new Col("SalesBand", "wstr(6)", "TotalDue >= 50000 ? " + Ssis.Str("High") + " : " + Ssis.Str("Normal")));
        var sorted = exportFlow.Sort("Sort export rows", metrics.Out(), new[] { "TerritoryID", "CustomerType" });
        var fileRows = exportFlow.RowCount("Count exported groups", sorted.Out(), "User::RowsLoaded");
        exportFlow.FlatFileDest("Write territory CSV", fileRows.Out(), "Export CSV", initialFile,
            new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" });
        export.Connections["Export CSV"].Expr("ConnectionString", "@[User::ExportFile]");
        export.Chain(mkdir, exportFlow.Task, Log(export, warehouse));

        return project.Save(Path.GetFullPath("CustomerSales.ispac")) == 0 ? 0 : 2;
    }

    static Microsoft.SqlServer.Dts.Runtime.TaskHost Log(
        Microsoft.SqlServer.Dts.Runtime.Package package,
        Microsoft.SqlServer.Dts.Runtime.ConnectionManager warehouse)
    {
        return package.SqlTask("Log package run", warehouse, "SELECT 1").Expr("SqlStatementSource",
            Ssis.Cat(Ssis.Str("INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'"),
                "@[System::PackageName]", Ssis.Str("', '"), Ssis.IsoDate(Date), Ssis.Str("', "),
                "(DT_WSTR,12)@[User::RowsLoaded]", Ssis.Str(", "),
                "(DT_WSTR,12)@[User::RowsRejected]", Ssis.Str(");")));
    }
}
