using System;
using System.IO;
static class Build
{
    static string Log(string pkgExtra, string rows)
    { return ""; }
    static int Main(string[] args)
    {
        string root = @"<bench>\r15-sonnet55low-skill";
        var proj = new SsisProject("CustomerSales");
        proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026, 11, 1));
        proj.Param("ExportFolder", TypeCode.String, Path.Combine(root, "out"));
        var src = proj.OleDb("Source", "localhost", "SsisCmp_Source");
        var dw = proj.OleDb("Warehouse", "localhost", "SsisCmp_r15_sonnet55low_skill");
        string logSql(string rl, string rr) =>
            "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\" + @[System::PackageName] + \"', '\" + "
            + Ssis.IsoDate("@[$Project::LoadDate]") + " + \"', \" + (DT_WSTR,12)@[User::RowsLoaded] + \", \" + (DT_WSTR,12)@[User::RowsRejected] + \");\"";

        var p = proj.Package("Stg_Customer");
        p.Var("RowsLoaded", 0); p.Var("RowsRejected", 0);
        var t = p.SqlTask("SQL Truncate", dw, "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");
        var f = p.DataFlow("DFT Load Customer");
        var s = f.Source("SRC Customer", src,
            "SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID, p.FirstName, p.LastName, e.EmailAddress FROM Sales.Customer c JOIN Person.Person p ON c.PersonID = p.BusinessEntityID LEFT JOIN Person.EmailAddress e ON e.BusinessEntityID = p.BusinessEntityID");
        var d = f.Derived("DER Customer", s.Out(),
            new Col("FullName", "wstr(110)", "UPPER(TRIM(LastName)) + \", \" + TRIM(FirstName)"),
            new Col("CustomerType", "wstr(10)", "ISNULL(StoreID) ? \"Individual\" : \"Store\""),
            new Col("EmailDomain", "wstr(50)", "ISNULL(EmailAddress) ? \"(none)\" : LOWER(SUBSTRING(EmailAddress, FINDSTRING(EmailAddress, \"@\", 1) + 1, LEN(EmailAddress)))"),
            new Col("LoadDate", "dbdate", "(DT_DBDATE)@[$Project::LoadDate]"));
        var sp = f.Split("SPL Territory", d.Out(), "Good", "Rejects", "ISNULL(TerritoryID)");
        var rcL = f.RowCount("CNT Loaded", sp.Out("Good"), "User::RowsLoaded");
        f.OleDbDest("DST Customer", rcL.Out(), dw, "[stg].[Customer]");
        var rcR = f.RowCount("CNT Rejected", sp.Out("Rejects"), "User::RowsRejected");
        var dr = f.Derived("DER Reject", rcR.Out(), new Col("RejectReason", "wstr(50)", "\"Missing TerritoryID\""));
        f.OleDbDest("DST Reject", dr.Out(), dw, "[stg].[CustomerReject]");
        var lg = p.SqlTask("SQL Log run", dw, "SELECT 1");
        lg.Expr("SqlStatementSource", logSql("", ""));
        p.Chain(t, f.Task, lg);

        var q = proj.Package("Export_TerritorySales");
        q.Var("RowsLoaded", 0); q.Var("RowsRejected", 0);
        string ym = Ssis.YyyyMm("@[$Project::LoadDate]");
        q.ExprVar("ExportFile", "", Ssis.PathJoin("@[$Project::ExportFolder]", Ssis.Cat(Ssis.Str("TerritorySales_"), ym, Ssis.Str(".csv"))));
        q.ExprVar("Folder", "", "@[$Project::ExportFolder]");
        q.ExprVar("SourceQuery", "SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE 1 = 0",
            "\"SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE OrderDate >= '\" + " + ym + " + \"01' AND OrderDate < DATEADD(month, 1, '\" + " + ym + " + \"01')\"");
        var mk = q.CreateFolder("FST Make export folder", "User::Folder");
        var g = q.DataFlow("DFT Export");
        var s2 = g.SourceFromVariable("SRC Orders", src, "User::SourceQuery");
        var lk = g.Lookup("LKP Customer", s2.Out(), dw, "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",
            new[] { "CustomerID" }, new[] { "TerritoryID", "CustomerType" }, noMatch: "redirect");
        g.RowCount("CNT Unmatched", lk.NoMatch, "User::RowsRejected");
        var ag = g.Aggregate("AGG", lk.Match, Agg.GroupBy("TerritoryID"), Agg.GroupBy("CustomerType"), Agg.CountAll("OrderCount"), Agg.Sum("TotalDue"));
        var d2 = g.Derived("DER Avg", ag.Out(),
            new Col("AvgOrderValue", "numeric(18,2)", "(DT_NUMERIC,18,2)ROUND((DT_NUMERIC,18,6)TotalDue / (DT_NUMERIC,18,6)OrderCount, 2)"),
            new Col("SalesBand", "wstr(10)", "TotalDue >= 50000 ? \"High\" : \"Normal\""));
        var so = g.Sort("SRT", d2.Out(), new[] { "TerritoryID", "CustomerType" });
        var rc2 = g.RowCount("CNT Loaded", so.Out(), "User::RowsLoaded");
        g.FlatFileDest("FF Export", rc2.Out(), "Export CSV", Path.Combine(root, "out", "x.csv"),
            new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" });
        q.Connections["Export CSV"].Expr("ConnectionString", "@[User::ExportFile]");
        var lg2 = q.SqlTask("SQL Log run", dw, "SELECT 1");
        lg2.Expr("SqlStatementSource", logSql("", ""));
        q.Chain(mk, g.Task, lg2);
        return proj.Save(Path.Combine(root, "CustomerSales.ispac")) == 0 ? 0 : 2;
    }
}
