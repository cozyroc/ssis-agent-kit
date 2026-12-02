using System;
using System.IO;
using Microsoft.SqlServer.Dts.Runtime;

static class Build
{
    static int Main(string[] args)
    {
        string root = Path.GetFullPath(args.Length > 0 ? args[0] : ".");
        string export = Path.Combine(root, "out");
        string wh = args.Length > 1 ? args[1] : "SsisCmp_R3_LunaHigh";
        Directory.CreateDirectory(export);

        var proj = new SsisProject("CustomerSales");
        proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026, 11, 1));
        proj.Param("ExportFolder", TypeCode.String, export);
        var src = proj.OleDb("Source", "localhost", "SsisCmp_Source");
        var dw = proj.OleDb("Warehouse", "localhost", wh);

        BuildStaging(proj, src, dw);
        BuildExport(proj, src, dw, export);
        return proj.Save(Path.Combine(root, "CustomerSales.ispac")) == 0 ? 0 : 2;
    }

    static void BuildStaging(SsisProject proj, ConnectionManager src, ConnectionManager dw)
    {
        var p = proj.Package("Stg_Customer");
        p.Var("RowsLoaded", 0);
        p.Var("RowsRejected", 0);
        var trunc = p.SqlTask("SQL Clear staging", dw,
            "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");

        var f = p.DataFlow("DFT Load customers");
        var s = f.Source("SRC Customers", src,
            "SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID, p.FirstName, p.LastName, e.EmailAddress " +
            "FROM Sales.Customer c INNER JOIN Person.Person p ON p.BusinessEntityID = c.PersonID " +
            "LEFT JOIN Person.EmailAddress e ON e.BusinessEntityID = p.BusinessEntityID");
        var d = f.Derived("DER Customer values", s.Out(),
            new Col("FullName", "wstr(110)", "UPPER(TRIM(LastName)) + \", \" + TRIM(FirstName)"),
            new Col("CustomerType", "wstr(10)", "ISNULL(StoreID) ? \"Individual\" : \"Store\""),
            new Col("EmailDomain", "wstr(50)", "ISNULL(EmailAddress) ? \"(none)\" : LOWER(SUBSTRING(EmailAddress, FINDSTRING(EmailAddress, \"@\", 1) + 1, 50))"),
            new Col("LoadDate", "dbdate", "(DT_DBDATE)@[$Project::LoadDate]"));
        var split = f.Split("SPL Territory", d.Out(), "Loaded", "Rejected", "ISNULL(TerritoryID)");
        var rcGood = f.RowCount("CNT Loaded", split.Out("Loaded"), "User::RowsLoaded");
        f.OleDbDest("DST Customer", rcGood.Out(), dw, "[stg].[Customer]");

        var rejected = f.Derived("DER Reject reason", split.Out("Rejected"),
            new Col("RejectReason", "wstr(50)", "\"Missing TerritoryID\""));
        var rcBad = f.RowCount("CNT Rejected", rejected.Out(), "User::RowsRejected");
        f.OleDbDest("DST CustomerReject", rcBad.Out(), dw, "[stg].[CustomerReject]");

        var log = p.SqlTask("SQL Log run", dw, "SELECT 1");
        log.Expr("SqlStatementSource",
            "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\" + @[System::PackageName] + \"', '\" + " +
            Ssis.IsoDate("@[$Project::LoadDate]") + " + \"', \" + (DT_WSTR,12)@[User::RowsLoaded] + \", \" + (DT_WSTR,12)@[User::RowsRejected] + \" );\"");
        p.Chain(trunc, f.Task, log);
    }

    static void BuildExport(SsisProject proj, ConnectionManager src, ConnectionManager dw, string export)
    {
        var p = proj.Package("Export_TerritorySales");
        p.Var("RowsLoaded", 0);
        p.Var("RowsRejected", 0);
        p.ExprVar("ExportFile", "", "@[$Project::ExportFolder] + \"\\\\TerritorySales_\" + " +
            Ssis.YyyyMm("@[$Project::LoadDate]") + " + \".csv\"");
        p.ExprVar("ExportFolder", "", "@[$Project::ExportFolder]");

        var mk = p.CreateFolder("FST Ensure export folder", "User::ExportFolder");
        var f = p.DataFlow("DFT Export territory sales");
        string ym = Ssis.YyyyMm("@[$Project::LoadDate]");
        string query = "SELECT SalesOrderID, CustomerID, TotalDue, OrderDate FROM Sales.SalesOrderHeader WHERE OrderDate >= '20261001' AND OrderDate < '20261101'";
        p.ExprVar("OrderQuery", query,
            "\"SELECT SalesOrderID, CustomerID, TotalDue, OrderDate FROM Sales.SalesOrderHeader WHERE OrderDate >= '\" + " + ym +
            " + \"01' AND OrderDate < DATEADD(month, 1, '\" + " + ym + " + \"01')\"");
        var s = f.SourceFromVariable("SRC Orders in month", src, "User::OrderQuery");
        var lk = f.Lookup("LKP Customer", s.Out(), dw,
            "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",
            new[] { "CustomerID" }, new[] { "TerritoryID", "CustomerType" });
        f.RowCount("CNT Unmatched orders", lk.NoMatch, "User::RowsRejected");
        var ag = f.Aggregate("AGG Territory totals", lk.Match,
            Agg.GroupBy("TerritoryID"), Agg.GroupBy("CustomerType"),
            Agg.CountAll("OrderCountRaw"), Agg.Sum("TotalDue", "TotalDue"));
        var cv = f.Convert("CNV Order count", ag.Out(), new Col("OrderCount", "i8", "OrderCountRaw"));
        var d = f.Derived("DER Sales metrics", cv.Out(),
            new Col("AvgOrderValue", "numeric(18,2)", "(DT_NUMERIC,18,2)ROUND((DT_R8)TotalDue / (DT_R8)OrderCount, 2)"),
            new Col("SalesBand", "wstr(10)", "TotalDue >= 50000 ? \"High\" : \"Normal\""));
        var sorted = f.Sort("SRT Territory customer", d.Out(), new[] { "TerritoryID", "CustomerType" });
        var rc = f.RowCount("CNT Export rows", sorted.Out(), "User::RowsLoaded");
        f.FlatFileDest("DST Territory CSV", rc.Out(), "Territory CSV", Path.Combine(export, "TerritorySales_202610.csv"),
            new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" });
        p.Chain(mk, f.Task);

        var log = p.SqlTask("SQL Log run", dw, "SELECT 1");
        log.Expr("SqlStatementSource",
            "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\" + @[System::PackageName] + \"', '\" + " +
            Ssis.IsoDate("@[$Project::LoadDate]") + " + \"', \" + (DT_WSTR,12)@[User::RowsLoaded] + \", \" + (DT_WSTR,12)@[User::RowsRejected] + \" );\"");
        p.Chain(f.Task, log);
        p.Connections["Territory CSV"].Expr("ConnectionString", "@[User::ExportFile]");
    }
}
