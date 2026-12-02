using System;
using System.IO;
static class Build
{
    static int Main(string[] args)
    {
        string outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "out");
        string wh = args.Length > 1 ? args[1] : "SsisCmp_R3_Sonnet";
        var proj = new SsisProject("CustomerSales");
        proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026, 11, 1));
        proj.Param("ExportFolder", TypeCode.String, outDir);
        var src = proj.OleDb("Source", "localhost", "SsisCmp_Source");
        var dw = proj.OleDb("Warehouse", "localhost", wh);
        string iso = Ssis.IsoDate("@[$Project::LoadDate]");
        string log = "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\" + @[System::PackageName] + \"', '\" + " + iso
            + " + \"', \" + (DT_WSTR,12)@[User::RowsLoaded] + \", \" + (DT_WSTR,12)@[User::RowsRejected] + \");\"";

        // Package 1
        var p = proj.Package("Stg_Customer");
        p.Var("RowsLoaded", 0); p.Var("RowsRejected", 0);
        var t = p.SqlTask("SQL Truncate staging", dw, "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");
        var f = p.DataFlow("DFT Load customers");
        var s = f.Source("SRC Customer", src,
            "SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID, p.FirstName, p.LastName, e.EmailAddress " +
            "FROM Sales.Customer c JOIN Person.Person p ON c.PersonID = p.BusinessEntityID " +
            "LEFT JOIN Person.EmailAddress e ON e.BusinessEntityID = p.BusinessEntityID");
        var d = f.Derived("DER Customer", s.Out(),
            new Col("FullName", "wstr(110)", "UPPER(TRIM(LastName)) + \", \" + TRIM(FirstName)"),
            new Col("CustomerType", "wstr(10)", "ISNULL(StoreID) ? \"Individual\" : \"Store\""),
            new Col("EmailDomain", "wstr(50)", "ISNULL(EmailAddress) ? \"(none)\" : LOWER(SUBSTRING(EmailAddress, FINDSTRING(EmailAddress, \"@\", 1) + 1, 50))"),
            new Col("LoadDate", "dbdate", "(DT_DBDATE)@[$Project::LoadDate]"));
        var sp = f.Split("SPL Territory", d.Out(), "Default", "Rejects", "ISNULL(TerritoryID)");
        var rl = f.RowCount("CNT Loaded", sp.Out("Default"), "User::RowsLoaded");
        f.OleDbDest("DST Customer", rl.Out(), dw, "[stg].[Customer]");
        var rd = f.Derived("DER Reject reason", sp.Out("Rejects"), new Col("RejectReason", "wstr(50)", "\"Missing TerritoryID\""));
        var rr = f.RowCount("CNT Rejected", rd.Out(), "User::RowsRejected");
        f.OleDbDest("DST Reject", rr.Out(), dw, "[stg].[CustomerReject]");
        var lg = p.SqlTask("SQL Log run", dw, "SELECT 1");
        lg.Expr("SqlStatementSource", log);
        p.Chain(t, f.Task, lg);

        // Package 2
        var q = proj.Package("Export_TerritorySales");
        string ym = Ssis.YyyyMm("@[$Project::LoadDate]");
        q.Var("RowsLoaded", 0); q.Var("RowsRejected", 0);
        q.ExprVar("Folder", "", "@[$Project::ExportFolder]");
        q.ExprVar("ExportFile", "", "@[$Project::ExportFolder] + \"\\\\TerritorySales_\" + " + ym + " + \".csv\"");
        string cols = "SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader";
        q.ExprVar("SourceQuery", cols + " WHERE 1 = 0",
            "\"" + cols + " WHERE OrderDate >= '\" + " + ym + " + \"01' AND OrderDate < DATEADD(month, 1, '\" + " + ym + " + \"01')\"");
        var mk = q.CreateFolder("FST Make export folder", "User::Folder");
        var g = q.DataFlow("DFT Export");
        var gs = g.SourceFromVariable("SRC Orders in month", src, "User::SourceQuery");
        var lk = g.Lookup("LKP Customer", gs.Out(), dw, "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",
            new[] { "CustomerID" }, new[] { "TerritoryID", "CustomerType" }, noMatch: "redirect");
        g.RowCount("CNT Unmatched", lk.NoMatch, "User::RowsRejected");
        var ag = g.Aggregate("AGG Territory", lk.Match, Agg.GroupBy("TerritoryID"), Agg.GroupBy("CustomerType"),
            Agg.Count("SalesOrderID", "OrderCount_u"), Agg.Sum("TotalDue"));
        var cv = g.Convert("CNV Count", ag.Out(), new Col("OrderCount", "i4", "OrderCount_u"));
        var gd = g.Derived("DER Avg and band", cv.Out(),
            new Col("AvgOrderValue", "numeric(18,2)", "ROUND((DT_NUMERIC,18,4)TotalDue / OrderCount, 2)"),
            new Col("SalesBand", "wstr(10)", "TotalDue >= 50000 ? \"High\" : \"Normal\""));
        var so = g.Sort("SRT", gd.Out(), new[] { "TerritoryID", "CustomerType" });
        var rc = g.RowCount("CNT Loaded", so.Out(), "User::RowsLoaded");
        g.FlatFileDest("FF Export", rc.Out(), "Export CSV", Path.Combine(outDir, "TerritorySales.csv"),
            new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" });
        q.Connections["Export CSV"].Expr("ConnectionString", "@[User::ExportFile]");
        var lg2 = q.SqlTask("SQL Log run", dw, "SELECT 1");
        lg2.Expr("SqlStatementSource", log);
        q.Chain(mk, g.Task, lg2);
        return proj.Save(Path.Combine(outDir, "CustomerSales.ispac")) == 0 ? 0 : 2;
    }
}
