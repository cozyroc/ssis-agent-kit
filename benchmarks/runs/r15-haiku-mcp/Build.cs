using System;
using System.IO;

static class Build
{
    static int Main(string[] args)
    {
        string root = @"<bench>\r15-haiku55low-mcp";
        string warehouseDb = "SsisCmp_r15_haiku55low_mcp";

        var proj = new SsisProject("CustomerSales");
        proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026, 11, 1));
        proj.Param("ExportFolder", TypeCode.String, Path.Combine(root, "out"));

        var src = proj.OleDb("Source", "localhost", "SsisCmp_Source");
        var wh = proj.OleDb("Warehouse", "localhost", warehouseDb);

        // ---------------- Package 1: Stg_Customer ----------------
        var p1 = proj.Package("Stg_Customer");
        p1.Var("RowsLoaded", 0);
        p1.Var("RowsRejected", 0);

        var truncate = p1.SqlTask("SQL Empty staging", wh,
            "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");

        var f1 = p1.DataFlow("DFT Load Customer");
        var s1 = f1.Source("SRC Customers", src,
            "SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID, p.FirstName, p.LastName, e.EmailAddress " +
            "FROM Sales.Customer c " +
            "JOIN Person.Person p ON p.BusinessEntityID = c.PersonID " +
            "LEFT JOIN Person.EmailAddress e ON e.BusinessEntityID = p.BusinessEntityID");

        var d1 = f1.Derived("DER Shape columns", s1.Out(),
            new Col("FullName", "wstr(110)",
                "UPPER(TRIM(LastName)) + " + Ssis.Str(", ") + " + TRIM(FirstName)"),
            new Col("CustomerType", "wstr(10)",
                "ISNULL(StoreID) ? " + Ssis.Str("Individual") + " : " + Ssis.Str("Store")),
            new Col("EmailDomain", "wstr(50)",
                "ISNULL(EmailAddress) ? " + Ssis.Str("(none)") + " : LOWER(SUBSTRING(EmailAddress, FINDSTRING(EmailAddress, " + Ssis.Str("@") + ", 1) + 1, LEN(EmailAddress)))"),
            new Col("LoadDate", "dbdate", "(DT_DBDATE)@[$Project::LoadDate]"));

        var spl = f1.Split("SPL Territory", d1.Out(), "Default", "Rejects", "ISNULL(TerritoryID)");

        var rcLoaded = f1.RowCount("CNT Loaded", spl.Out("Default"), "User::RowsLoaded");
        f1.OleDbDest("DST Customer", rcLoaded.Out(), wh, "[stg].[Customer]");

        var rejDer = f1.Derived("DER Reject reason", spl.Out("Rejects"),
            new Col("RejectReason", "wstr(50)", Ssis.Str("Missing TerritoryID")));
        var rcRejected = f1.RowCount("CNT Rejected", rejDer.Out(), "User::RowsRejected");
        f1.OleDbDest("DST CustomerReject", rcRejected.Out(), wh, "[stg].[CustomerReject]");

        var log1 = p1.SqlTask("SQL Log run", wh, "SELECT 1");
        log1.Expr("SqlStatementSource", Ssis.Cat(
            Ssis.Str("INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'"),
            "@[System::PackageName]",
            Ssis.Str("', '"),
            Ssis.IsoDate("@[$Project::LoadDate]"),
            Ssis.Str("', "),
            "(DT_WSTR,12)@[User::RowsLoaded]",
            Ssis.Str(", "),
            "(DT_WSTR,12)@[User::RowsRejected]",
            Ssis.Str(");")));

        p1.Chain(truncate, f1.Task, log1);

        // ---------------- Package 2: Export_TerritorySales ----------------
        var p2 = proj.Package("Export_TerritorySales");
        p2.Var("RowsLoaded", 0);
        p2.Var("RowsRejected", 0);
        p2.ExprVar("Folder", "", "@[$Project::ExportFolder]");
        string ym = Ssis.YyyyMm("@[$Project::LoadDate]");
        p2.ExprVar("ExportFile", "",
            Ssis.PathJoin("@[$Project::ExportFolder]",
                Ssis.Cat(Ssis.Str("TerritorySales_"), ym, Ssis.Str(".csv"))));
        p2.ExprVar("SourceQuery",
            "SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE 1 = 0",
            Ssis.Cat(
                Ssis.Str("SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE OrderDate >= '"),
                ym,
                Ssis.Str("01' AND OrderDate < DATEADD(month, 1, '"),
                ym,
                Ssis.Str("01')")));

        var mk = p2.CreateFolder("FST Make export folder", "User::Folder");

        var f2 = p2.DataFlow("DFT Export Territory Sales");
        var s2 = f2.SourceFromVariable("SRC Orders in month", src, "User::SourceQuery");
        var lk = f2.Lookup("LKP Customer", s2.Out(), wh,
            "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",
            new[] { "CustomerID=CustomerID" }, new[] { "TerritoryID", "CustomerType" }, noMatch: "redirect");
        var rcUnmatched = f2.RowCount("CNT Unmatched", lk.NoMatch, "User::RowsRejected");

        var agg = f2.Aggregate("AGG Territory Type", lk.Match,
            Agg.GroupBy("TerritoryID"),
            Agg.GroupBy("CustomerType"),
            Agg.Count("SalesOrderID", "OrderCount"),
            Agg.Sum("TotalDue"));

        var der2 = f2.Derived("DER Band and average", agg.Out(),
            new Col("AvgOrderValue", "numeric(18,2)",
                "(DT_NUMERIC,18,2)ROUND((DT_R8)TotalDue / (DT_R8)OrderCount, 2)"),
            new Col("SalesBand", "wstr(10)",
                "TotalDue >= 50000 ? " + Ssis.Str("High") + " : " + Ssis.Str("Normal")));

        var srt = f2.Sort("SRT Territory Type", der2.Out(), new[] { "TerritoryID", "CustomerType" });
        var rcLoaded2 = f2.RowCount("CNT Loaded", srt.Out(), "User::RowsLoaded");
        f2.FlatFileDest("FF Export CSV", rcLoaded2.Out(), "Export CSV",
            Path.Combine(root, "out", "TerritorySales_placeholder.csv"),
            new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" });
        p2.Connections["Export CSV"].Expr("ConnectionString", "@[User::ExportFile]");

        var log2 = p2.SqlTask("SQL Log run", wh, "SELECT 1");
        log2.Expr("SqlStatementSource", Ssis.Cat(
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

        string ispac = Path.Combine(root, "CustomerSales.ispac");
        int rc = proj.Save(ispac);
        Console.WriteLine("Save returned " + rc);
        return rc == 0 ? 0 : 2;
    }
}
