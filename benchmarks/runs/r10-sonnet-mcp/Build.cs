using System;
using System.IO;

static class B
{
    static string Log(string pkgName)
    {
        return "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\" + @[System::PackageName] + \"', '\" + "
            + Ssis.IsoDate("@[$Project::LoadDate]") + " + \"', \" + (DT_WSTR,12)@[User::RowsLoaded] + \", \" + (DT_WSTR,12)@[User::RowsRejected] + \");\"";
    }

    static int Main(string[] args)
    {
        string root = @"<bench>\r10-sonnet-mcp";
        var proj = new SsisProject("CustomerSales");
        proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026, 11, 1));
        proj.Param("ExportFolder", TypeCode.String, root + @"\out");
        var src = proj.OleDb("Source", "localhost", "SsisCmp_Source");
        var dw = proj.OleDb("Warehouse", "localhost", "SsisCmp_R10_Sonnet");

        // Package 1
        var p = proj.Package("Stg_Customer");
        p.Var("RowsLoaded", 0);
        p.Var("RowsRejected", 0);
        var t1 = p.SqlTask("SQL Truncate staging", dw, "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");
        var f = p.DataFlow("DFT Load customers");
        var s = f.Source("SRC Customer", src,
            "SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID, pp.FirstName, pp.LastName, e.EmailAddress " +
            "FROM Sales.Customer c JOIN Person.Person pp ON c.PersonID = pp.BusinessEntityID " +
            "LEFT JOIN Person.EmailAddress e ON e.BusinessEntityID = pp.BusinessEntityID");
        var d = f.Derived("DER Customer", s.Out(),
            new Col("FullName", "wstr(110)", "UPPER(TRIM(LastName)) + \", \" + TRIM(FirstName)"),
            new Col("CustomerType", "wstr(10)", "ISNULL(StoreID) ? \"Individual\" : \"Store\""),
            new Col("EmailDomain", "wstr(50)", "ISNULL(EmailAddress) ? \"(none)\" : LOWER(SUBSTRING(EmailAddress, FINDSTRING(EmailAddress, \"@\", 1) + 1, 50))"),
            new Col("LoadDate", "dbdate", "(DT_DBDATE)@[$Project::LoadDate]"));
        var sp = f.Split("SPL Territory", d.Out(), "Loaded", "Rejected", "ISNULL(TerritoryID)");
        var rcL = f.RowCount("CNT Loaded", sp.Out("Loaded"), "User::RowsLoaded");
        f.OleDbDest("DST stg Customer", rcL.Out(), dw, "[stg].[Customer]");
        var rcR = f.RowCount("CNT Rejected", sp.Out("Rejected"), "User::RowsRejected");
        var dr = f.Derived("DER Reason", rcR.Out(), new Col("RejectReason", "wstr(50)", "\"Missing TerritoryID\""));
        f.OleDbDest("DST stg CustomerReject", dr.Out(), dw, "[stg].[CustomerReject]");
        var t2 = p.SqlTask("SQL Log run", dw, "SELECT 1");
        t2.Expr("SqlStatementSource", Log("Stg_Customer"));
        p.Chain(t1, f.Task, t2);

        // Package 2
        var q = proj.Package("Export_TerritorySales");
        q.Var("RowsLoaded", 0);
        q.Var("RowsRejected", 0);
        string ym = Ssis.YyyyMm("@[$Project::LoadDate]");
        q.ExprVar("ExportFile", "", Ssis.PathJoin("@[$Project::ExportFolder]", Ssis.Cat(Ssis.Str("TerritorySales_"), ym, Ssis.Str(".csv"))));
        q.ExprVar("SourceQuery", "SELECT CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE 1 = 0",
            "\"SELECT CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE OrderDate >= '\" + " + ym + " + \"01' AND OrderDate < DATEADD(month, 1, '\" + " + ym + " + \"01')\"");
        var g = q.DataFlow("DFT Export");
        var s2 = g.SourceFromVariable("SRC Orders in month", src, "User::SourceQuery");
        var lk = g.Lookup("LKP Customer", s2.Out(), dw, "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",
            new[] { "CustomerID" }, new[] { "TerritoryID", "CustomerType" });
        g.RowCount("CNT Unmatched", lk.NoMatch, "User::RowsRejected");
        var ag = g.Aggregate("AGG Territory", lk.Match, Agg.GroupBy("TerritoryID"), Agg.GroupBy("CustomerType"),
            Agg.Count("CustomerID", "OrderCount"), Agg.Sum("TotalDue"));
        var dd = g.Derived("DER Metrics", ag.Out(),
            new Col("AvgOrderValue", "numeric(18,2)", "(DT_NUMERIC,18,2)ROUND((DT_NUMERIC,18,6)TotalDue / (DT_NUMERIC,18,0)OrderCount, 2)"),
            new Col("SalesBand", "wstr(10)", "TotalDue >= 50000 ? \"High\" : \"Normal\""));
        var so = g.Sort("SRT", dd.Out(), new[] { "TerritoryID", "CustomerType" });
        var rc2 = g.RowCount("CNT Loaded", so.Out(), "User::RowsLoaded");
        g.FlatFileDest("FF Export", rc2.Out(), "Export CSV", root + @"\out\TerritorySales.csv",
            new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" });
        q.Connections["Export CSV"].Expr("ConnectionString", "@[User::ExportFile]");
        var mk = q.CreateFolder("FST Make export folder", "User::Folder");
        var t3 = q.SqlTask("SQL Log run", dw, "SELECT 1");
        t3.Expr("SqlStatementSource", Log("Export_TerritorySales"));
        q.ExprVar("Folder", "", "@[$Project::ExportFolder]");
        q.Chain(mk, g.Task, t3);

        Directory.CreateDirectory(root + @"\out");
        return proj.Save(root + @"\CustomerSales.ispac") == 0 ? 0 : 2;
    }
}
