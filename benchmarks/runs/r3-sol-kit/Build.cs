using System;
using System.IO;
using Microsoft.SqlServer.Dts.Runtime;

static class Build
{
    const string Date = "@[$Project::LoadDate]";

    static int Main(string[] args)
    {
        string folder = Path.GetFullPath("out");
        Directory.CreateDirectory(folder);
        var project = new SsisProject("CustomerSales");
        project.Param("LoadDate", TypeCode.DateTime, new DateTime(2026, 11, 1));
        project.Param("ExportFolder", TypeCode.String, folder);
        var source = project.OleDb("Source", "localhost", "SsisCmp_Source");
        var warehouse = project.OleDb("Warehouse", "localhost", "SsisCmp_R3_Sol");
        Stage(project.Package("Stg_Customer"), source, warehouse);
        Export(project.Package("Export_TerritorySales"), source, warehouse, folder);
        try { return project.Save(Path.GetFullPath("CustomerSales.ispac")) == 0 ? 0 : 2; } catch (Exception ex) { Console.Error.WriteLine(ex); return 3; }
    }

    static TaskHost Audit(Package package, ConnectionManager warehouse)
    {
        return package.SqlTask("Log package run", warehouse, "SELECT 1").Expr("SqlStatementSource",
            "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\" + " +
            "@[System::PackageName] + \"', '\" + " + Ssis.IsoDate(Date) +
            " + \"', \" + (DT_WSTR,12)@[User::RowsLoaded] + \", \" + (DT_WSTR,12)@[User::RowsRejected] + \");\"");
    }

    static void Stage(Package package, ConnectionManager source, ConnectionManager warehouse)
    {
        package.Var("RowsLoaded", 0);
        package.Var("RowsRejected", 0);
        var clear = package.SqlTask("Clear customer staging", warehouse,
            "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");
        var flow = package.DataFlow("Stage customers");
        var customers = flow.Source("Read customers", source,
            @"SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID, p.LastName, p.FirstName, e.EmailAddress
              FROM Sales.Customer c JOIN Person.Person p ON p.BusinessEntityID = c.PersonID
              LEFT JOIN Person.EmailAddress e ON e.BusinessEntityID = p.BusinessEntityID");
        var derived = flow.Derived("Normalize customer attributes", customers.Out(),
            new Col("FullName", "wstr(110)", "(DT_WSTR,110)(UPPER(TRIM(LastName)) + \", \" + TRIM(FirstName))"),
            new Col("CustomerType", "wstr(10)", "(DT_WSTR,10)(ISNULL(StoreID) ? \"Individual\" : \"Store\")"),
            new Col("EmailDomain", "wstr(50)", "(DT_WSTR,50)(ISNULL(EmailAddress) ? \"(none)\" : LOWER(SUBSTRING(EmailAddress,FINDSTRING(EmailAddress,\"@\",1) + 1,50)))"),
            new Col("LoadDate", "dbdate", "(DT_DBDATE)" + Date));
        var split = flow.Split("Check territory", derived.Out(), "Valid", "Missing", "ISNULL(TerritoryID)");
        var rejected = flow.Derived("Set reject reason", split.Out("Missing"),
            new Col("RejectReason", "wstr(50)", "(DT_WSTR,50)\"Missing TerritoryID\""));
        var loadedCount = flow.RowCount("Count staged customers", split.Out("Valid"), "User::RowsLoaded");
        var rejectCount = flow.RowCount("Count rejected customers", rejected.Out(), "User::RowsRejected");
        flow.OleDbDest("Write staged customers", loadedCount.Out(), warehouse, "[stg].[Customer]");
        flow.OleDbDest("Write rejected customers", rejectCount.Out(), warehouse, "[stg].[CustomerReject]");
        package.Chain(clear, flow.Task, Audit(package, warehouse));
    }

    static void Export(Package package, ConnectionManager source, ConnectionManager warehouse, string folder)
    {
        package.Var("RowsLoaded", 0);
        package.Var("RowsRejected", 0);
        string month = Ssis.YyyyMm(Date);
        package.ExprVar("Folder", "", "@[$Project::ExportFolder]");
        package.ExprVar("ExportFile", "", "@[$Project::ExportFolder] + \"\\\\TerritorySales_\" + " + month + " + \".csv\"");
        const string select = "SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader";
        package.ExprVar("SourceQuery", select + " WHERE 1 = 0",
            "\"" + select + " WHERE OrderDate >= '\" + " + month +
            " + \"01' AND OrderDate < DATEADD(month, 1, '\" + " + month + " + \"01')\"");
        var create = package.CreateFolder("Ensure export folder exists", "User::Folder");
        var flow = package.DataFlow("Export territory sales");
        var orders = flow.SourceFromVariable("Read orders for month", source, "User::SourceQuery");
        var lookup = flow.Lookup("Find staged customer", orders.Out(), warehouse,
            "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",
            new[] { "CustomerID" }, new[] { "TerritoryID", "CustomerType" });
        flow.RowCount("Count unmatched orders", lookup.NoMatch, "User::RowsRejected");
        var totals = flow.Aggregate("Group orders by territory and customer type", lookup.Match,
            Agg.GroupBy("TerritoryID"), Agg.GroupBy("CustomerType"), Agg.CountAll("OrderCount"), Agg.Sum("TotalDue"));
        var derived = flow.Derived("Calculate average and sales band", totals.Out(),
            new Col("AvgOrderValue", "numeric(18,2)", "(DT_NUMERIC,18,2)ROUND((DT_NUMERIC,24,4)TotalDue / (DT_NUMERIC,19,0)OrderCount,2)"),
            new Col("SalesBand", "wstr(6)", "(DT_WSTR,6)(TotalDue >= 50000 ? \"High\" : \"Normal\")"));
        var sorted = flow.Sort("Sort territory sales", derived.Out(), new[] { "TerritoryID", "CustomerType" });
        var counted = flow.RowCount("Count exported groups", sorted.Out(), "User::RowsLoaded");
        flow.FlatFileDest("Write territory sales CSV", counted.Out(), "Territory Sales CSV",
            Path.Combine(folder, "TerritorySales_202611.csv"),
            new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" });
        package.Connections["Territory Sales CSV"].Expr("ConnectionString", "@[User::ExportFile]");
        package.Chain(create, flow.Task, Audit(package, warehouse));
    }
}

