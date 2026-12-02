// CustomerSales SSIS project generator (SSIS 17 object model, project deployment model).
// Usage: build.ps1 -Source Build.cs <outDir> <warehouseDb>
using System;
using System.IO;
using Microsoft.SqlServer.Dts.Runtime;

static class Build
{
    static int Main(string[] args)
    {
        string outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "out");
        string wh = args.Length > 1 ? args[1] : "SsisCmp_R7_DeepseekKit";
        string exportFolder = outDir;

        var proj = new SsisProject("CustomerSales");
        proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026, 11, 1));
        proj.Param("ExportFolder", TypeCode.String, exportFolder);

        var src = proj.OleDb("Source", "localhost", "SsisCmp_Source");
        var dw = proj.OleDb("Warehouse", "localhost", wh);

        // ------------------------------------------------------------------
        // Package 1: Stg_Customer
        // ------------------------------------------------------------------
        var p1 = proj.Package("Stg_Customer");
        p1.Var("RowsLoaded", 0);
        p1.Var("RowsRejected", 0);

        var trunc = p1.SqlTask("SQL Clear staging", dw,
            "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");

        var f1 = p1.DataFlow("DFT Load customers");
        var s1 = f1.Source("SRC Customers", src,
            "SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID, p.FirstName, p.LastName, e.EmailAddress " +
            "FROM Sales.Customer c " +
            "JOIN Person.Person p ON p.BusinessEntityID = c.PersonID " +
            "LEFT JOIN Person.EmailAddress e ON e.BusinessEntityID = p.BusinessEntityID");

        var d1 = f1.Derived("DER Customer attributes", s1.Out(),
            new Col("FullName", "wstr(110)",
                "UPPER(TRIM(LastName)) + " + Ssis.Str(", ") + " + TRIM(FirstName)"),
            new Col("CustomerType", "wstr(10)",
                "ISNULL(StoreID) ? " + Ssis.Str("Individual") + " : " + Ssis.Str("Store")),
            new Col("EmailDomain", "wstr(50)",
                "ISNULL(EmailAddress) ? " + Ssis.Str("(none)") +
                " : LOWER(SUBSTRING(EmailAddress, FINDSTRING(EmailAddress, " + Ssis.Str("@") + ", 1) + 1, 50))"),
            new Col("LoadDate", "dbdate", "(DT_DBDATE)@[$Project::LoadDate]"));

        var sp1 = f1.Split("SPL Territory", d1.Out(), "Loaded", "Rejects", "ISNULL(TerritoryID)");

        var cntLoaded = f1.RowCount("CNT Loaded", sp1.Out("Loaded"), "User::RowsLoaded");
        f1.OleDbDest("DST Customer", cntLoaded.Out(), dw, "[stg].[Customer]");

        var dRej = f1.Derived("DER Reject reason", sp1.Out("Rejects"),
            new Col("RejectReason", "wstr(50)", Ssis.Str("Missing TerritoryID")));
        var cntRej = f1.RowCount("CNT Rejected", dRej.Out(), "User::RowsRejected");
        f1.OleDbDest("DST CustomerReject", cntRej.Out(), dw, "[stg].[CustomerReject]");

        var log1 = p1.SqlTask("SQL Log run", dw, "SELECT 1");
        log1.Expr("SqlStatementSource",
            "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\" + " +
            "@[System::PackageName] + \"', '\" + " + Ssis.IsoDate("@[$Project::LoadDate]") + " + \"', \" + " +
            "(DT_WSTR,12)@[User::RowsLoaded] + \", \" + (DT_WSTR,12)@[User::RowsRejected] + \");\"");

        p1.Chain(trunc, f1.Task, log1);

        // ------------------------------------------------------------------
        // Package 2: Export_TerritorySales
        // ------------------------------------------------------------------
        var p2 = proj.Package("Export_TerritorySales");
        p2.Var("RowsLoaded", 0);
        p2.Var("RowsRejected", 0);
        p2.ExprVar("Folder", "", "@[$Project::ExportFolder]");

        string ym = Ssis.YyyyMm("@[$Project::LoadDate]");
        p2.ExprVar("ExportFile", "",
            Ssis.PathJoin("@[$Project::ExportFolder]",
                Ssis.Cat(Ssis.Str("TerritorySales_"), ym, Ssis.Str(".csv"))));

        p2.ExprVar("SourceQuery",
            "SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE 1 = 0",
            "\"SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE OrderDate >= '\" + " + ym +
            " + \"01' AND OrderDate < DATEADD(month, 1, '\" + " + ym + " + \"01')\"");

        var mkFolder = p2.CreateFolder("FST Make export folder", "User::Folder");

        var f2 = p2.DataFlow("DFT Export territory sales");
        var s2 = f2.SourceFromVariable("SRC Orders", src, "User::SourceQuery");

        var lk = f2.Lookup("LKP Customer", s2.Out(), dw,
            "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",
            new[] { "CustomerID" }, new[] { "TerritoryID", "CustomerType" }, noMatch: "redirect");
        f2.RowCount("CNT Unmatched", lk.NoMatch, "User::RowsRejected");

        var ag = f2.Aggregate("AGG Territory sales", lk.Match,
            Agg.GroupBy("TerritoryID"), Agg.GroupBy("CustomerType"),
            Agg.Count("SalesOrderID", "OrderCount"),
            Agg.Sum("TotalDue", "TotalDue"));

        var d2 = f2.Derived("DER Export totals", ag.Out(),
            new Col("AvgOrderValue", "numeric(18,2)",
                "ROUND((DT_NUMERIC,18,2)TotalDue / (DT_NUMERIC,18,2)OrderCount, 2)"),
            new Col("SalesBand", "wstr(10)",
                "TotalDue >= 50000 ? " + Ssis.Str("High") + " : " + Ssis.Str("Normal")));

        var srt = f2.Sort("SRT Territory", d2.Out(), new[] { "TerritoryID", "CustomerType" });

        var cnt2 = f2.RowCount("CNT Export rows", srt.Out(), "User::RowsLoaded");
        f2.FlatFileDest("FF Territory CSV", cnt2.Out(), "Export CSV", Path.Combine(exportFolder, "TerritorySales.csv"),
            new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" });
        p2.Connections["Export CSV"].Expr("ConnectionString", "@[User::ExportFile]");

        var log2 = p2.SqlTask("SQL Log run", dw, "SELECT 1");
        log2.Expr("SqlStatementSource",
            "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\" + " +
            "@[System::PackageName] + \"', '\" + " + Ssis.IsoDate("@[$Project::LoadDate]") + " + \"', \" + " +
            "(DT_WSTR,12)@[User::RowsLoaded] + \", \" + (DT_WSTR,12)@[User::RowsRejected] + \");\"");

        p2.Chain(mkFolder, f2.Task, log2);

        Directory.CreateDirectory(outDir);
        return proj.Save(Path.Combine(outDir, "CustomerSales.ispac")) == 0 ? 0 : 2;
    }
}
