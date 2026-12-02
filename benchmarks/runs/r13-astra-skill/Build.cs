// Example + regression test for SsisKit: the CustomerSales project (2 packages, project params,
// project connections, Derived Column / Conditional Split / Row Count / Lookup / Aggregate / Sort /
// Flat File, expression variables and property expressions).
// Run: build.ps1 -Source Build.cs <outDir> <warehouseDb>
using System;
using System.IO;

static class Build
{
    static int Main(string[] args)
    {
        string outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "out");
        string wh = args.Length > 1 ? args[1] : "SsisCmp_WH_Kit";

        var proj = new SsisProject("CustomerSales");
        proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026, 11, 1));
        proj.Param("ExportFolder", TypeCode.String, Path.Combine(outDir, "export"));
        var src = proj.OleDb("Source", "localhost", "SsisCmp_Source");
        var dw = proj.OleDb("Warehouse", "localhost", wh);

        string runLog = "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\" + @[System::PackageName] + \"', '\" + "
                      + Ssis.IsoDate("@[$Project::LoadDate]") + " + \"', \" + (DT_WSTR,12)@[User::RowsLoaded] + \", \" + (DT_WSTR,12)@[User::RowsRejected] + \");\"";

        // ---------------- Package 1: Stg_Customer
        var p1 = proj.Package("Stg_Customer");
        p1.Var("RowsLoaded", 0); p1.Var("RowsRejected", 0);
        var truncate = p1.SqlTask("SQL Truncate staging", dw, "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");
        var f1 = p1.DataFlow("DFT Load stg Customer");
        var s1 = f1.Source("OLE_SRC Customer", src,
            "SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID, p.FirstName, p.LastName, e.EmailAddress " +
            "FROM Sales.Customer c JOIN Person.Person p ON p.BusinessEntityID = c.PersonID " +
            "LEFT JOIN Person.EmailAddress e ON e.BusinessEntityID = p.BusinessEntityID");
        var d1 = f1.Derived("DER Customer columns", s1.Out(),
            new Col("FullName", "wstr(110)", "UPPER(TRIM(LastName)) + \", \" + TRIM(FirstName)"),
            new Col("CustomerType", "wstr(10)", "ISNULL(StoreID) ? \"Individual\" : \"Store\""),
            new Col("EmailDomain", "wstr(50)", "ISNULL(EmailAddress) ? \"(none)\" : LOWER(SUBSTRING(EmailAddress, FINDSTRING(EmailAddress, \"@\", 1) + 1, 50))"),
            new Col("LoadDate", "dbdate", "(DT_DBDATE)@[$Project::LoadDate]"));
        var sp = f1.Split("CSPL Territory", d1.Out(), "Valid", "Missing TerritoryID", "ISNULL(TerritoryID)");
        var rcOk = f1.RowCount("CNT Loaded", sp.Out("Valid"), "User::RowsLoaded");
        f1.OleDbDest("OLE_DST stg Customer", rcOk.Out(), dw, "[stg].[Customer]");
        var rr = f1.Derived("DER RejectReason", sp.Out("Missing TerritoryID"), new Col("RejectReason", "wstr(50)", "\"Missing TerritoryID\""));
        var rcRej = f1.RowCount("CNT Rejected", rr.Out(), "User::RowsRejected");
        f1.OleDbDest("OLE_DST stg CustomerReject", rcRej.Out(), dw, "[stg].[CustomerReject]");
        var log1 = p1.SqlTask("SQL Log PackageRun", dw, "SELECT 1").Expr("SqlStatementSource", runLog);
        p1.Chain(truncate, f1.Task, log1);

        // ---------------- Package 2: Export_TerritorySales
        var p2 = proj.Package("Export_TerritorySales");
        p2.Var("RowsLoaded", 0); p2.Var("RowsRejected", 0);
        string ym = Ssis.YyyyMm("@[$Project::LoadDate]");
        p2.ExprVar("ExportFile", "", Ssis.PathJoin("@[$Project::ExportFolder]", Ssis.Cat(Ssis.Str("TerritorySales_"), ym, Ssis.Str(".csv"))));
        p2.ExprVar("SourceQuery", "SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE 1 = 0",
            "\"SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE OrderDate >= '\" + " + ym +
            " + \"01' AND OrderDate < DATEADD(month, 1, '\" + " + ym + " + \"01')\"");
        var f2 = p2.DataFlow("DFT Export TerritorySales");
        var s2 = f2.SourceFromVariable("OLE_SRC Orders in month", src, "User::SourceQuery");
        var lk = f2.Lookup("LKP stg Customer", s2.Out(), dw, "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",
            new[] { "CustomerID" }, new[] { "TerritoryID", "CustomerType" });
        f2.RowCount("CNT Unmatched", lk.NoMatch, "User::RowsRejected");
        var ag = f2.Aggregate("AGG Territory x Type", lk.Match,
            Agg.GroupBy("TerritoryID"), Agg.GroupBy("CustomerType"), Agg.Count("SalesOrderID", "OrderCount"), Agg.Sum("TotalDue"));
        var d2 = f2.Derived("DER Avg and Band", ag.Out(),
            new Col("AvgOrderValue", "numeric(18,2)", "(DT_NUMERIC,18,2)ROUND((DT_R8)TotalDue / (DT_R8)OrderCount, 2)"),
            new Col("SalesBand", "wstr(6)", "TotalDue >= 50000 ? \"High\" : \"Normal\""));
        var so = f2.Sort("SRT Territory, Type", d2.Out(), new[] { "TerritoryID", "CustomerType" });
        var rc2 = f2.RowCount("CNT Loaded", so.Out(), "User::RowsLoaded");
        f2.FlatFileDest("FF_DST TerritorySales", rc2.Out(), "TerritorySales CSV", Path.Combine(outDir, "export", "TerritorySales.csv"),
            new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" });
        p2.Connections["TerritorySales CSV"].Expr("ConnectionString", "@[User::ExportFile]");
        var log2 = p2.SqlTask("SQL Log PackageRun", dw, "SELECT 1").Expr("SqlStatementSource", runLog);
        p2.Chain(f2.Task, log2);

        return proj.Save(Path.Combine(outDir, "CustomerSales.ispac")) == 0 ? 0 : 2;
    }
}
