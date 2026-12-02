// CustomerSales project generator. Run: build.ps1 -Source Build.cs <ispacPath> <warehouseDb> <exportFolder>
using System;
using System.IO;

static class Build
{
    static int Main(string[] args)
    {
        string ispac = Path.GetFullPath(args.Length > 0 ? args[0] : "bin\\CustomerSales.ispac");
        string wh = args.Length > 1 ? args[1] : "SsisCmp_R2_SonnetKit";
        string exportFolder = args.Length > 2 ? args[2] : @"<bench>\r2-sonnet-kit\out";

        var proj = new SsisProject("CustomerSales");
        proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026, 11, 1));
        proj.Param("ExportFolder", TypeCode.String, exportFolder);
        var src = proj.OleDb("Source", "localhost", "SsisCmp_Source");
        var dw = proj.OleDb("Warehouse", "localhost", wh);

        string logSql =
            "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\" + @[System::PackageName] + \"', '\" + " +
            Ssis.IsoDate("@[$Project::LoadDate]") +
            " + \"', \" + (DT_WSTR,12)@[User::RowsLoaded] + \", \" + (DT_WSTR,12)@[User::RowsRejected] + \");\"";
        string logDesign = "INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'X', '2026-11-01', 0, 0);";

        // ---------------------------------------------------------------- Package 1
        {
            var p = proj.Package("Stg_Customer");
            p.Var("RowsLoaded", 0);
            p.Var("RowsRejected", 0);
            var trunc = p.SqlTask("SQL Truncate staging", dw, "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");
            var f = p.DataFlow("DFT Load Customer");
            var s = f.Source("SRC Customer", src,
                "SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID, p.FirstName, p.LastName, e.EmailAddress " +
                "FROM Sales.Customer c JOIN Person.Person p ON c.PersonID = p.BusinessEntityID " +
                "LEFT JOIN Person.EmailAddress e ON e.BusinessEntityID = p.BusinessEntityID");
            var d = f.Derived("DER Customer columns", s.Out(),
                new Col("FullName", "wstr(110)", "UPPER(TRIM(LastName)) + \", \" + TRIM(FirstName)"),
                new Col("CustomerType", "wstr(10)", "ISNULL(StoreID) ? \"Individual\" : \"Store\""),
                new Col("EmailDomain", "wstr(50)", "ISNULL(EmailAddress) ? \"(none)\" : LOWER(SUBSTRING(EmailAddress, FINDSTRING(EmailAddress, \"@\", 1) + 1, 50))"),
                new Col("LoadDate", "dbdate", "(DT_DBDATE)@[$Project::LoadDate]"));
            var sp = f.Split("SPL Territory", d.Out(), "Loaded", "Rejects", "ISNULL(TerritoryID)");
            var rcL = f.RowCount("CNT Loaded", sp.Out("Loaded"), "User::RowsLoaded");
            f.OleDbDest("DST stg Customer", rcL.Out(), dw, "[stg].[Customer]");
            var dr = f.Derived("DER Reject reason", sp.Out("Rejects"),
                new Col("RejectReason", "wstr(50)", "\"Missing TerritoryID\""));
            var rcR = f.RowCount("CNT Rejected", dr.Out(), "User::RowsRejected");
            f.OleDbDest("DST stg CustomerReject", rcR.Out(), dw, "[stg].[CustomerReject]");

            var log = p.SqlTask("SQL Log run", dw, logDesign);
            log.Expr("SqlStatementSource", logSql);
            p.Chain(trunc, f.Task, log);
        }

        // ---------------------------------------------------------------- Package 2
        {
            var p = proj.Package("Export_TerritorySales");
            p.Var("RowsLoaded", 0);
            p.Var("RowsRejected", 0);
            p.ExprVar("ExportFile", "",
                "@[$Project::ExportFolder] + \"\\\\TerritorySales_\" + " + Ssis.YyyyMm("@[$Project::LoadDate]") + " + \".csv\"");
            string monthStart = "(DT_WSTR,4)YEAR(@[$Project::LoadDate]) + RIGHT(\"0\" + (DT_WSTR,2)MONTH(@[$Project::LoadDate]), 2) + \"01\"";
            p.ExprVar("SourceQuery",
                "SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE OrderDate >= '20261101' AND OrderDate < '20261201'",
                "\"SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE OrderDate >= '\" + " + monthStart +
                " + \"' AND OrderDate < DATEADD(month, 1, CAST('\" + " + monthStart + " + \"' AS datetime))\"");

            var f = p.DataFlow("DFT Export Territory");
            var s = f.SourceFromVariable("SRC Orders", src, "User::SourceQuery");
            var lk = f.Lookup("LKP Customer", s.Out(), dw,
                "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",
                new[] { "CustomerID" }, new[] { "TerritoryID", "CustomerType" }, noMatch: "redirect");
            f.RowCount("CNT Unmatched", lk.NoMatch, "User::RowsRejected");
            var ag = f.Aggregate("AGG Territory", lk.Match,
                Agg.GroupBy("TerritoryID"), Agg.GroupBy("CustomerType"),
                Agg.Count("SalesOrderID", "OrderCountU"), Agg.Sum("TotalDue"));
            var cv = f.Convert("CNV Count", ag.Out(), new Col("OrderCount", "i4", "OrderCountU"));
            var d = f.Derived("DER Avg and band", cv.Out(),
                new Col("AvgOrderValue", "numeric(18,2)", "(DT_NUMERIC,18,2)ROUND((DT_R8)TotalDue / (DT_R8)OrderCount, 2)"),
                new Col("SalesBand", "wstr(10)", "TotalDue >= 50000 ? \"High\" : \"Normal\""));
            var so = f.Sort("SRT Territory", d.Out(), new[] { "TerritoryID", "CustomerType" });
            var rc = f.RowCount("CNT Loaded", so.Out(), "User::RowsLoaded");
            f.FlatFileDest("DST Territory csv", rc.Out(), "Territory CSV", exportFolder + "\\TerritorySales.csv",
                new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" });
            p.Connections["Territory CSV"].Expr("ConnectionString", "@[User::ExportFile]");

            var log = p.SqlTask("SQL Log run", dw, logDesign);
            log.Expr("SqlStatementSource", logSql);
            p.Chain(f.Task, log);
        }

        return proj.Save(ispac) == 0 ? 0 : 2;
    }
}
