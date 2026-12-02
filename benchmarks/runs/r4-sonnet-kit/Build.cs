using System;
using System.IO;
static class Build
{
    static string Log(string pkgName, bool rejected) =>
        "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\" + @[System::PackageName] + \"', '\" + "
        + Ssis.IsoDate("@[$Project::LoadDate]") + " + \"', \" + (DT_WSTR,12)@[User::RowsLoaded] + \", \" + (DT_WSTR,12)@[User::RowsRejected] + \");\"";
    static int Main(string[] args)
    {
        string outDir = Path.GetFullPath(args[0]);
        var proj = new SsisProject("CustomerSales");
        proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026, 11, 1));
        proj.Param("ExportFolder", TypeCode.String, outDir);
        var src = proj.OleDb("Source", "localhost", "SsisCmp_Source");
        var dw = proj.OleDb("Warehouse", "localhost", "SsisCmp_R4_Sonnet");

        var p = proj.Package("Stg_Customer");
        p.Var("RowsLoaded", 0); p.Var("RowsRejected", 0);
        var t1 = p.SqlTask("SQL Empty staging", dw, "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");
        var f = p.DataFlow("DFT Load customers");
        var s = f.Source("SRC Customer", src,
            "SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID, p.LastName, p.FirstName, e.EmailAddress " +
            "FROM Sales.Customer c JOIN Person.Person p ON c.PersonID = p.BusinessEntityID " +
            "LEFT JOIN Person.EmailAddress e ON e.BusinessEntityID = p.BusinessEntityID");
        string em = "TRIM(EmailAddress)";
        var d = f.Derived("DER Customer", s.Out(),
            new Col("FullName", "wstr(110)", "UPPER(TRIM(LastName)) + \", \" + TRIM(FirstName)"),
            new Col("CustomerType", "wstr(10)", "ISNULL(StoreID) ? \"Individual\" : \"Store\""),
            new Col("EmailDomain", "wstr(50)", "ISNULL(EmailAddress) ? \"(none)\" : LOWER(SUBSTRING(" + em + ", FINDSTRING(" + em + ", \"@\", 1) + 1, LEN(" + em + ")))"),
            new Col("LoadDate", "dbdate", "(DT_DBDATE)@[$Project::LoadDate]"));
        var sp = f.Split("SPL Territory", d.Out(), "Loaded", "Rejects", "ISNULL(TerritoryID)");
        var rcL = f.RowCount("CNT Loaded", sp.Out("Loaded"), "User::RowsLoaded");
        f.OleDbDest("DST stg Customer", rcL.Out(), dw, "[stg].[Customer]");
        var rcR = f.RowCount("CNT Rejected", sp.Out("Rejects"), "User::RowsRejected");
        var dr = f.Derived("DER Reason", rcR.Out(), new Col("RejectReason", "wstr(50)", "\"Missing TerritoryID\""));
        f.OleDbDest("DST stg CustomerReject", dr.Out(), dw, "[stg].[CustomerReject]");
        var t3 = p.SqlTask("SQL Log run", dw, "SELECT 1");
        t3.Expr("SqlStatementSource", Log("", true));
        p.Chain(t1, f.Task, t3);

        var q = proj.Package("Export_TerritorySales");
        q.Var("RowsLoaded", 0); q.Var("RowsRejected", 0);
        string ym = Ssis.YyyyMm("@[$Project::LoadDate]");
        q.ExprVar("Folder", "", "@[$Project::ExportFolder]");
        q.ExprVar("ExportFile", "", Ssis.PathJoin("@[$Project::ExportFolder]", Ssis.Cat(Ssis.Str("TerritorySales_"), ym, Ssis.Str(".csv"))));
        string cols = "SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE ";
        q.ExprVar("SourceQuery", "", "\"" + cols + "OrderDate >= '\" + " + ym + " + \"01' AND OrderDate < DATEADD(month, 1, '\" + " + ym + " + \"01')\"");
        q.Variables["SourceQuery"].Value = cols + "1 = 0";
        var mk = q.CreateFolder("FST Make export folder", "User::Folder");
        var g = q.DataFlow("DFT Export");
        var gs = g.SourceFromVariable("SRC Orders", src, "User::SourceQuery");
        var lk = g.Lookup("LKP Customer", gs.Out(), dw, "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",
            new[] { "CustomerID" }, new[] { "TerritoryID", "CustomerType" });
        g.RowCount("CNT Unmatched", lk.NoMatch, "User::RowsRejected");
        var ag = g.Aggregate("AGG", lk.Match, Agg.GroupBy("TerritoryID"), Agg.GroupBy("CustomerType"),
            Agg.Count("SalesOrderID", "OrderCount_u"), Agg.Sum("TotalDue"));
        var cv = g.Convert("CNV", ag.Out(), new Col("OrderCount", "i4", "OrderCount_u"));
        var dd = g.Derived("DER Avg", cv.Out(),
            new Col("AvgOrderValue", "numeric(18,2)", "(DT_NUMERIC,18,2)ROUND((DT_R8)TotalDue / (DT_R8)OrderCount, 2)"),
            new Col("SalesBand", "wstr(10)", "TotalDue >= 50000 ? \"High\" : \"Normal\""));
        var so = g.Sort("SRT", dd.Out(), new[] { "TerritoryID", "CustomerType" });
        var rc = g.RowCount("CNT Loaded", so.Out(), "User::RowsLoaded");
        g.FlatFileDest("FF TerritorySales", rc.Out(), "Export CSV", Path.Combine(outDir, "TerritorySales_202611.csv"),
            new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" });
        q.Connections["Export CSV"].Expr("ConnectionString", "@[User::ExportFile]");
        var lg = q.SqlTask("SQL Log run", dw, "SELECT 1");
        lg.Expr("SqlStatementSource", Log("", true));
        q.Chain(mk, g.Task, lg);
        return proj.Save(Path.Combine(outDir, "..", "CustomerSales.ispac")) == 0 ? 0 : 2;
    }
}
