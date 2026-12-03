// CustomerSales SSIS project generator (SsisKit). Builds Stg_Customer.dtsx and Export_TerritorySales.dtsx,
// saves CustomerSales.ispac. Args: <projectFolder> <warehouseDb> <exportFolder>
using System;
using System.IO;

static class Build
{
    static int Main(string[] args)
    {
        string projDir = Path.GetFullPath(args.Length > 0 ? args[0] : "CustomerSales");
        string wh = args.Length > 1 ? args[1] : "SsisCmp_r15_haiku55low_skill";
        string exportDir = Path.GetFullPath(args.Length > 2 ? args[2] : "out");
        Directory.CreateDirectory(projDir);

        var proj = new SsisProject("CustomerSales");
        proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026, 11, 1));
        proj.Param("ExportFolder", TypeCode.String, exportDir);
        var src = proj.OleDb("Source", "localhost", "SsisCmp_Source");
        var dw = proj.OleDb("Warehouse", "localhost", wh);

        // ================= Package 1: Stg_Customer =================
        var p1 = proj.Package("Stg_Customer");
        p1.Var("RowsLoaded", 0);
        p1.Var("RowsRejected", 0);
        var empty = p1.SqlTask("SQL Empty staging tables", dw,
            "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");

        var f1 = p1.DataFlow("DFT Load Customers");
        var s1 = f1.Source("SRC Customers", src,
            "SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID, p.FirstName, p.LastName, e.EmailAddress " +
            "FROM Sales.Customer AS c " +
            "INNER JOIN Person.Person AS p ON p.BusinessEntityID = c.PersonID " +
            "LEFT JOIN Person.EmailAddress AS e ON e.BusinessEntityID = p.BusinessEntityID");

        var d1 = f1.Derived("DER Shape columns", s1.Out(),
            new Col("FullName", "wstr(110)", "UPPER(TRIM(LastName)) + " + Ssis.Str(", ") + " + TRIM(FirstName)"),
            new Col("CustomerType", "wstr(10)", "ISNULL(StoreID) ? " + Ssis.Str("Individual") + " : " + Ssis.Str("Store")),
            new Col("EmailDomain", "wstr(50)",
                "ISNULL(EmailAddress) ? " + Ssis.Str("(none)") + " : LOWER(SUBSTRING(EmailAddress, FINDSTRING(EmailAddress, " +
                Ssis.Str("@") + ", 1) + 1, LEN(EmailAddress) - FINDSTRING(EmailAddress, " + Ssis.Str("@") + ", 1)))"),
            new Col("LoadDate", "dbdate", "(DT_DBDATE)@[$Project::LoadDate]"));

        var sp1 = f1.Split("SPL Missing TerritoryID", d1.Out(), "Default", "Rejects", "ISNULL(TerritoryID)");

        var rowsOk = f1.RowCount("CNT Loaded", sp1.Out("Default"), "User::RowsLoaded");
        f1.OleDbDest("DST stg Customer", rowsOk.Out(), dw, "[stg].[Customer]");

        var rejReason = f1.Derived("DER Reject reason", sp1.Out("Rejects"),
            new Col("RejectReason", "wstr(50)", Ssis.Str("Missing TerritoryID")));
        var rowsRej = f1.RowCount("CNT Rejected", rejReason.Out(), "User::RowsRejected");
        f1.OleDbDest("DST stg CustomerReject", rowsRej.Out(), dw, "[stg].[CustomerReject]");

        var log1 = p1.SqlTask("SQL Log run", dw, "SELECT 1");
        log1.Expr("SqlStatementSource",
            Ssis.Cat(
                Ssis.Str("INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'"),
                "@[System::PackageName]",
                Ssis.Str("', '"),
                Ssis.IsoDate("@[$Project::LoadDate]"),
                Ssis.Str("', "),
                "(DT_WSTR,12)@[User::RowsLoaded]",
                Ssis.Str(", "),
                "(DT_WSTR,12)@[User::RowsRejected]",
                Ssis.Str(");")));

        p1.Chain(empty, f1.Task, log1);

        // ================= Package 2: Export_TerritorySales =================
        var p2 = proj.Package("Export_TerritorySales");
        p2.Var("RowsLoaded", 0);
        p2.Var("RowsRejected", 0);
        p2.ExprVar("ExportFile", "",
            Ssis.PathJoin("@[$Project::ExportFolder]",
                Ssis.Cat(Ssis.Str("TerritorySales_"), Ssis.YyyyMm("@[$Project::LoadDate]"), Ssis.Str(".csv"))));
        p2.ExprVar("Folder", "", "@[$Project::ExportFolder]");
        var mk = p2.CreateFolder("FST Make export folder", "User::Folder");

        string ym = Ssis.YyyyMm("@[$Project::LoadDate]");
        p2.ExprVar("SourceQuery",
            "SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE 1 = 0",
            Ssis.Cat(
                Ssis.Str("SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE OrderDate >= '"),
                ym,
                Ssis.Str("01' AND OrderDate < DATEADD(month, 1, '"),
                ym,
                Ssis.Str("01')")));

        var f2 = p2.DataFlow("DFT Territory Sales");
        var s2 = f2.SourceFromVariable("SRC Orders in LoadDate month", src, "User::SourceQuery");

        var lk = f2.Lookup("LKP Customer", s2.Out(), dw,
            "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",
            new[] { "CustomerID" }, new[] { "TerritoryID", "CustomerType" }, noMatch: "redirect");
        f2.RowCount("CNT Unmatched orders", lk.NoMatch, "User::RowsRejected");

        var ag = f2.Aggregate("AGG Territory and type", lk.Match,
            Agg.GroupBy("TerritoryID"), Agg.GroupBy("CustomerType"),
            Agg.CountAll("OrderCount"), Agg.Sum("TotalDue"));

        var dv = f2.Derived("DER Avg and band", ag.Out(),
            new Col("AvgOrderValue", "numeric(18,2)",
                "(DT_NUMERIC,18,2)ROUND((DT_NUMERIC,18,6)TotalDue / (DT_NUMERIC,18,6)OrderCount, 2)"),
            new Col("SalesBand", "wstr(10)", "TotalDue >= 50000 ? " + Ssis.Str("High") + " : " + Ssis.Str("Normal")));

        var so = f2.Sort("SRT TerritoryID CustomerType", dv.Out(), new[] { "TerritoryID", "CustomerType" });
        var rowsOut = f2.RowCount("CNT Exported", so.Out(), "User::RowsLoaded");
        f2.FlatFileDest("FF Territory sales CSV", rowsOut.Out(), "Export CSV",
            Path.Combine(exportDir, "TerritorySales_202611.csv"),
            new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" });
        p2.Connections["Export CSV"].Expr("ConnectionString", "@[User::ExportFile]");

        var log2 = p2.SqlTask("SQL Log run", dw, "SELECT 1");
        log2.Expr("SqlStatementSource",
            Ssis.Cat(
                Ssis.Str("INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'"),
                "@[System::PackageName]",
                Ssis.Str("', '"),
                Ssis.IsoDate("@[$Project::LoadDate]"),
                Ssis.Str("', "),
                "(DT_WSTR,12)@[User::RowsLoaded]",
                Ssis.Str(", "),
                "(DT_WSTR,12)@[User::RowsRejected]",
                Ssis.Str(");")));

        p2.Chain(mk, f2.Task, log2);

        string ispac = Path.Combine(projDir, "CustomerSales.ispac");
        return proj.Save(ispac) == 0 ? 0 : 2;
    }
}
