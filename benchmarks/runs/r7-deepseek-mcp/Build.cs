// Build.cs - CustomerSales SSIS project (SSIS 17, project deployment model)
// Usage: ssis_build source_path=Build.cs args=<outDir> <warehouseDb>
using System;
using System.IO;

static class Build
{
    static int Main(string[] args)
    {
        string outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "out");
        string wh = args.Length > 1 ? args[1] : "SsisCmp_R7_DeepseekMcp";
        Directory.CreateDirectory(outDir);

        var proj = new SsisProject("CustomerSales");
        proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026, 11, 1));
        proj.Param("ExportFolder", TypeCode.String, outDir);
        var src = proj.OleDb("Source", "localhost", "SsisCmp_Source");
        var dw = proj.OleDb("Warehouse", "localhost", wh);

        // ---------------------------------------------------------------- P1
        var p1 = proj.Package("Stg_Customer");
        p1.Var("RowsLoaded", 0);
        p1.Var("RowsRejected", 0);

        var trunc = p1.SqlTask("SQL Empty staging", dw,
            "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");

        var f1 = p1.DataFlow("DFT Load Customer");
        var s1 = f1.Source("SRC Customer", src,
            "SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID, p.FirstName, p.LastName, e.EmailAddress " +
            "FROM Sales.Customer c " +
            "JOIN Person.Person p ON p.BusinessEntityID = c.PersonID " +
            "LEFT JOIN Person.EmailAddress e ON e.BusinessEntityID = p.BusinessEntityID");

        var d1 = f1.Derived("DER Customer",
            s1.Out(),
            new Col("FullName", "wstr(110)", Ssis.Cat("UPPER(TRIM(LastName))", Ssis.Str(", "), "TRIM(FirstName)")),
            new Col("CustomerType", "wstr(10)",
                "ISNULL(StoreID) ? " + Ssis.Str("Individual") + " : " + Ssis.Str("Store")),
            new Col("EmailDomain", "wstr(50)",
                "ISNULL(EmailAddress) ? " + Ssis.Str("(none)") +
                " : LOWER(SUBSTRING(EmailAddress, FINDSTRING(EmailAddress, " + Ssis.Str("@") + ", 1) + 1, 50))"),
            new Col("LoadDate", "dbdate", "(DT_DBDATE)@[$Project::LoadDate]"));

        var sp1 = f1.Split("SPL Territory", d1.Out(), "Loaded", "Rejects", "ISNULL(TerritoryID)");

        var rcLoaded = f1.RowCount("CNT Loaded", sp1.Out("Loaded"), "User::RowsLoaded");
        f1.OleDbDest("DST stg Customer", rcLoaded.Out(), dw, "[stg].[Customer]");

        var d1r = f1.Derived("DER Reject reason", sp1.Out("Rejects"),
            new Col("RejectReason", "wstr(50)", Ssis.Str("Missing TerritoryID")));
        var rcRejected = f1.RowCount("CNT Rejected", d1r.Out(), "User::RowsRejected");
        f1.OleDbDest("DST stg CustomerReject", rcRejected.Out(), dw, "[stg].[CustomerReject]");

        var log1 = p1.SqlTask("SQL Log PackageRun", dw, "SELECT 1");
        log1.Expr("SqlStatementSource", Ssis.Cat(
            Ssis.Str("INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'"),
            "@[System::PackageName]",
            Ssis.Str("', '"),
            Ssis.IsoDate("@[$Project::LoadDate]"),
            Ssis.Str("', "),
            "(DT_WSTR,12)@[User::RowsLoaded]",
            Ssis.Str(", "),
            "(DT_WSTR,12)@[User::RowsRejected]",
            Ssis.Str(")")));

        p1.Chain(trunc, f1.Task, log1);

        // ---------------------------------------------------------------- P2
        var p2 = proj.Package("Export_TerritorySales");
        p2.Var("RowsLoaded", 0);
        p2.Var("RowsRejected", 0);
        p2.ExprVar("Folder", "", "@[$Project::ExportFolder]");
        string ym = Ssis.YyyyMm("@[$Project::LoadDate]");
        p2.ExprVar("ExportFile", Path.Combine(outDir, "TerritorySales_202610.csv"),
            Ssis.PathJoin("@[$Project::ExportFolder]", Ssis.Cat(Ssis.Str("TerritorySales_"), ym, Ssis.Str(".csv"))));
        p2.ExprVar("SourceQuery",
            "SELECT SalesOrderID, CustomerID, OrderDate, TotalDue FROM Sales.SalesOrderHeader WHERE 1 = 0",
            Ssis.Cat(
                Ssis.Str("SELECT SalesOrderID, CustomerID, OrderDate, TotalDue FROM Sales.SalesOrderHeader WHERE OrderDate >= '"),
                ym,
                Ssis.Str("01' AND OrderDate < DATEADD(month, 1, '"),
                ym,
                Ssis.Str("01')")));

        var mk = p2.CreateFolder("FST Create export folder", "User::Folder");

        var f2 = p2.DataFlow("DFT Export Territory Sales");
        var s2 = f2.SourceFromVariable("SRC Orders in month", src, "User::SourceQuery");
        var lk = f2.Lookup("LKP Customer", s2.Out(), dw,
            "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",
            new[] { "CustomerID" }, new[] { "TerritoryID", "CustomerType" }, noMatch: "redirect");
        f2.RowCount("CNT Unmatched", lk.NoMatch, "User::RowsRejected");

        var ag = f2.Aggregate("AGG Territory Sales", lk.Match,
            Agg.GroupBy("TerritoryID"),
            Agg.GroupBy("CustomerType"),
            Agg.Count("SalesOrderID", "OrderCount"),
            Agg.Sum("TotalDue", "TotalDue"));

        var d2 = f2.Derived("DER Averages", ag.Out(),
            new Col("AvgOrderValue", "cy", "ROUND(TotalDue / (DT_CY)OrderCount, 2)"),
            new Col("SalesBand", "wstr(10)",
                "TotalDue >= 50000 ? " + Ssis.Str("High") + " : " + Ssis.Str("Normal")));

        var so = f2.Sort("SRT Territory", d2.Out(), new[] { "TerritoryID", "CustomerType" });
        var rc2 = f2.RowCount("CNT Exported", so.Out(), "User::RowsLoaded");
        f2.FlatFileDest("FF Territory CSV", rc2.Out(), "Export CSV",
            Path.Combine(outDir, "TerritorySales_202610.csv"),
            new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" },
            ",", true);
        p2.Connections["Export CSV"].Expr("ConnectionString", "@[User::ExportFile]");

        var log2 = p2.SqlTask("SQL Log PackageRun", dw, "SELECT 1");
        log2.Expr("SqlStatementSource", Ssis.Cat(
            Ssis.Str("INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'"),
            "@[System::PackageName]",
            Ssis.Str("', '"),
            Ssis.IsoDate("@[$Project::LoadDate]"),
            Ssis.Str("', "),
            "(DT_WSTR,12)@[User::RowsLoaded]",
            Ssis.Str(", "),
            "(DT_WSTR,12)@[User::RowsRejected]",
            Ssis.Str(")")));

        p2.Chain(mk, f2.Task, log2);

        return proj.Save(Path.Combine(outDir, "CustomerSales.ispac")) == 0 ? 0 : 2;
    }
}
