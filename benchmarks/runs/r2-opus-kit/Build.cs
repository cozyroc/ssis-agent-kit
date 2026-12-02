// CustomerSales SSIS project generator (SsisKit).
// Run: build.ps1 -Source Build.cs <ispacPath> <warehouseDb> <exportFolder>
using System;
using System.IO;

static class Build
{
    static int Main(string[] args)
    {
        string ispac = Path.GetFullPath(args.Length > 0 ? args[0] : @"bin\CustomerSales.ispac");
        string wh = args.Length > 1 ? args[1] : "SsisCmp_R2_OpusKit";
        string exportFolder = args.Length > 2 ? args[2] : @"<bench>\r2-opus-kit\out";

        var proj = new SsisProject("CustomerSales");
        proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026, 11, 1));
        proj.Param("ExportFolder", TypeCode.String, exportFolder);
        var src = proj.OleDb("Source", "localhost", "SsisCmp_Source");
        var dw = proj.OleDb("Warehouse", "localhost", wh);

        string isoLoadDate = Ssis.IsoDate("@[$Project::LoadDate]");

        // ---------------------------------------------------------------- Package 1
        {
            var p = proj.Package("Stg_Customer");
            p.Var("RowsLoaded", 0);
            p.Var("RowsRejected", 0);

            var trunc = p.SqlTask("SQL Truncate staging", dw, "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");

            var f = p.DataFlow("DFT Load Customer");
            var s = f.Source("SRC Customer", src,
                "SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID, p.FirstName, p.LastName, e.EmailAddress " +
                "FROM Sales.Customer c JOIN Person.Person p ON p.BusinessEntityID = c.PersonID " +
                "LEFT JOIN Person.EmailAddress e ON e.BusinessEntityID = p.BusinessEntityID");
            var d = f.Derived("DER Customer", s.Out(),
                new Col("FullName", "wstr(110)", "UPPER(TRIM(LastName)) + \", \" + TRIM(FirstName)"),
                new Col("CustomerType", "wstr(10)", "ISNULL(StoreID) ? \"Individual\" : \"Store\""),
                new Col("EmailDomain", "wstr(50)",
                    "ISNULL(EmailAddress) ? \"(none)\" : LOWER(SUBSTRING(EmailAddress, FINDSTRING(EmailAddress, \"@\", 1) + 1, 50))"),
                new Col("LoadDate", "dbdate", "(DT_DBDATE)@[$Project::LoadDate]"),
                new Col("RejectReason", "wstr(50)", "\"Missing TerritoryID\""));
            var sp = f.Split("SPL Territory", d.Out(), "Valid", "Rejects", "ISNULL(TerritoryID)");
            var rcOk = f.RowCount("CNT Loaded", sp.Out("Valid"), "User::RowsLoaded");
            f.OleDbDest("DST stg Customer", rcOk.Out(), dw, "[stg].[Customer]");
            var rcRej = f.RowCount("CNT Rejected", sp.Out("Rejects"), "User::RowsRejected");
            f.OleDbDest("DST stg CustomerReject", rcRej.Out(), dw, "[stg].[CustomerReject]");

            var log = p.SqlTask("SQL Log run", dw, "SELECT 1");
            log.Expr("SqlStatementSource",
                "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\" + @[System::PackageName] + \"', '\" + " +
                isoLoadDate + " + \"', \" + (DT_WSTR,12)@[User::RowsLoaded] + \", \" + (DT_WSTR,12)@[User::RowsRejected] + \")\"");
            p.Chain(trunc, f.Task, log);
        }

        // ---------------------------------------------------------------- Package 2
        {
            var p = proj.Package("Export_TerritorySales");
            p.Var("RowsLoaded", 0);
            p.Var("RowsRejected", 0);
            p.ExprVar("ExportFile", Path.Combine(exportFolder, "TerritorySales_202611.csv"),
                "@[$Project::ExportFolder] + \"\\\\TerritorySales_\" + " + Ssis.YyyyMm("@[$Project::LoadDate]") + " + \".csv\"");
            // first day of the LoadDate month, as yyyy-MM-01 text
            string monthStart = "(DT_WSTR,4)YEAR(@[$Project::LoadDate]) + \"-\" + RIGHT(\"0\" + (DT_WSTR,2)MONTH(@[$Project::LoadDate]), 2) + \"-01\"";
            p.ExprVar("SourceQuery",
                "SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE 1 = 0",
                "\"SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE OrderDate >= '\" + " + monthStart +
                " + \"' AND OrderDate < DATEADD(month, 1, CAST('\" + " + monthStart + " + \"' AS date))\"");

            var f = p.DataFlow("DFT Export");
            var s = f.SourceFromVariable("SRC Orders", src, "User::SourceQuery");
            var lk = f.Lookup("LKP Customer", s.Out(), dw, "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",
                new[] { "CustomerID" }, new[] { "TerritoryID", "CustomerType" }, noMatch: "redirect");
            f.RowCount("CNT Unmatched", lk.NoMatch, "User::RowsRejected");
            var ag = f.Aggregate("AGG Territory", lk.Match,
                Agg.GroupBy("TerritoryID"), Agg.GroupBy("CustomerType"),
                Agg.Count("SalesOrderID", "OrderCount"), Agg.Sum("TotalDue"));
            var d = f.Derived("DER Avg and band", ag.Out(),
                new Col("AvgOrderValue", "numeric(18,2)", "(DT_NUMERIC,18,2)ROUND(TotalDue / (DT_CY)OrderCount, 2)"),
                new Col("SalesBand", "wstr(6)", "TotalDue >= 50000 ? \"High\" : \"Normal\""));
            var so = f.Sort("SRT Territory", d.Out(), new[] { "TerritoryID", "CustomerType" });
            var rc = f.RowCount("CNT Rows", so.Out(), "User::RowsLoaded");
            f.FlatFileDest("FF TerritorySales", rc.Out(), "Export CSV", Path.Combine(exportFolder, "TerritorySales_202611.csv"),
                new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" });
            p.Connections["Export CSV"].Expr("ConnectionString", "@[User::ExportFile]");

            var log = p.SqlTask("SQL Log run", dw, "SELECT 1");
            log.Expr("SqlStatementSource",
                "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\" + @[System::PackageName] + \"', '\" + " +
                isoLoadDate + " + \"', \" + (DT_WSTR,12)@[User::RowsLoaded] + \", \" + (DT_WSTR,12)@[User::RowsRejected] + \")\"");
            p.Chain(f.Task, log);
        }

        return proj.Save(ispac) == 0 ? 0 : 2;
    }
}
