// CustomerSales project: Stg_Customer.dtsx and Export_TerritorySales.dtsx (built-in components only).
// Args: <projectFolder> <exportFolder> <warehouseDb>
using System;
using System.IO;

static class Build
{
    static int Main(string[] args)
    {
        string projDir = Path.GetFullPath(args.Length > 0 ? args[0] : "CustomerSales");
        string exportDir = Path.GetFullPath(args.Length > 1 ? args[1] : "out");
        string wh = args.Length > 2 ? args[2] : "SsisCmp_R3_Haiku";

        var proj = new SsisProject("CustomerSales");
        proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026, 11, 1));
        proj.Param("ExportFolder", TypeCode.String, exportDir);
        var src = proj.OleDb("Source", "localhost", "SsisCmp_Source");
        var dw = proj.OleDb("Warehouse", "localhost", wh);

        // ================= Package 1: Stg_Customer =================
        var p1 = proj.Package("Stg_Customer");
        p1.Var("RowsLoaded", 0);
        p1.Var("RowsRejected", 0);
        var empty = p1.SqlTask("SQL Empty staging", dw,
            "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");

        var f1 = p1.DataFlow("DFT Load customers");
        var s1 = f1.Source("SRC Customer person email", src,
            "SELECT c.CustomerID, c.AccountNumber, c.TerritoryID, c.StoreID, p.FirstName, p.LastName, e.EmailAddress " +
            "FROM Sales.Customer AS c " +
            "INNER JOIN Person.Person AS p ON p.BusinessEntityID = c.PersonID " +
            "LEFT JOIN Person.EmailAddress AS e ON e.BusinessEntityID = p.BusinessEntityID");

        var d1 = f1.Derived("DER Shape columns", s1.Out(),
            new Col("FullName", "wstr(110)", @"UPPER(TRIM(LastName)) + "", "" + TRIM(FirstName)"),
            new Col("CustomerType", "wstr(10)", @"ISNULL(StoreID) ? ""Individual"" : ""Store"""),
            new Col("EmailDomain", "wstr(50)",
                @"ISNULL(EmailAddress) ? ""(none)"" : LOWER(SUBSTRING(EmailAddress, FINDSTRING(EmailAddress, ""@"", 1) + 1, LEN(EmailAddress)))"),
            new Col("LoadDate", "dbdate", "(DT_DBDATE)@[$Project::LoadDate]"));

        var sp1 = f1.Split("SPL Missing TerritoryID", d1.Out(), "Valid", "Rejects", "ISNULL(TerritoryID)");

        var rj = f1.Derived("DER Reject reason", sp1.Out("Rejects"),
            new Col("RejectReason", "wstr(50)", @"""Missing TerritoryID"""));
        var cntRej = f1.RowCount("CNT Rejected", rj.Out(), "User::RowsRejected");
        f1.OleDbDest("DST stg CustomerReject", cntRej.Out(), dw, "[stg].[CustomerReject]");

        var cntLoaded = f1.RowCount("CNT Loaded", sp1.Out("Valid"), "User::RowsLoaded");
        f1.OleDbDest("DST stg Customer", cntLoaded.Out(), dw, "[stg].[Customer]");

        var log1 = p1.SqlTask("SQL Log PackageRun", dw, "SELECT 1");
        log1.Expr("SqlStatementSource",
            @"""INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'"" + @[System::PackageName] + ""', '"" + "
            + Ssis.IsoDate("@[$Project::LoadDate]") + @" + ""', "" + (DT_WSTR,12)@[User::RowsLoaded] + "", "" + (DT_WSTR,12)@[User::RowsRejected] + "");""");

        p1.Chain(empty, f1.Task, log1);

        // ================= Package 2: Export_TerritorySales =================
        var p2 = proj.Package("Export_TerritorySales");
        p2.Var("RowsLoaded", 0);
        p2.Var("RowsRejected", 0);
        string ym = Ssis.YyyyMm("@[$Project::LoadDate]");
        p2.ExprVar("Folder", "", "@[$Project::ExportFolder]");
        p2.ExprVar("ExportFile", "",
            @"@[$Project::ExportFolder] + ""\\TerritorySales_"" + " + ym + @" + "".csv""");
        p2.ExprVar("SourceQuery", "SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE 1 = 0",
            @"""SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE OrderDate >= '"" + " + ym +
            @" + ""01' AND OrderDate < DATEADD(month, 1, '"" + " + ym + @" + ""01')""");
        var mk2 = p2.CreateFolder("FST Make export folder", "User::Folder");

        var f2 = p2.DataFlow("DFT Territory sales");
        var so = f2.SourceFromVariable("SRC Orders in LoadDate month", src, "User::SourceQuery");
        var lk = f2.Lookup("LKP Customer territory", so.Out(), dw,
            "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",
            new[] { "CustomerID" }, new[] { "TerritoryID", "CustomerType" }, noMatch: "redirect");
        f2.RowCount("CNT Unmatched orders", lk.NoMatch, "User::RowsRejected");   // dropped after counting

        var ag = f2.Aggregate("AGG Territory and type", lk.Match,
            Agg.GroupBy("TerritoryID"), Agg.GroupBy("CustomerType"),
            Agg.CountAll("OrderCountU"), Agg.Sum("TotalDue"));
        var cv = f2.Convert("CNV OrderCount", ag.Out(), new Col("OrderCount", "i8", "OrderCountU"));
        var der2 = f2.Derived("DER AvgOrderValue and SalesBand", cv.Out(),
            new Col("AvgOrderValue", "numeric(18,2)", "(DT_NUMERIC,18,2)ROUND((DT_R8)TotalDue / (DT_R8)OrderCount, 2)"),
            new Col("SalesBand", "wstr(10)", @"TotalDue >= 50000 ? ""High"" : ""Normal"""));
        var srt = f2.Sort("SRT TerritoryID CustomerType", der2.Out(), new[] { "TerritoryID", "CustomerType" });
        var cntFile = f2.RowCount("CNT File rows", srt.Out(), "User::RowsLoaded");
        f2.FlatFileDest("FF Territory sales CSV", cntFile.Out(), "Export CSV",
            Path.Combine(exportDir, "TerritorySales_202611.csv"),
            new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" });
        p2.Connections["Export CSV"].Expr("ConnectionString", "@[User::ExportFile]");

        var log2 = p2.SqlTask("SQL Log PackageRun", dw, "SELECT 1");
        log2.Expr("SqlStatementSource",
            @"""INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'"" + @[System::PackageName] + ""', '"" + "
            + Ssis.IsoDate("@[$Project::LoadDate]") + @" + ""', "" + (DT_WSTR,12)@[User::RowsLoaded] + "", "" + (DT_WSTR,12)@[User::RowsRejected] + "");""");

        p2.Chain(mk2, f2.Task, log2);

        return proj.Save(Path.Combine(projDir, "CustomerSales.ispac")) == 0 ? 0 : 2;
    }
}
