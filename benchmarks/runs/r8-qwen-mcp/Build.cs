using System;
using System.IO;

class Build
{
    // SQL for the etl.PackageRun audit row, built as a property expression.
    static string LogExpr()
    {
        return Ssis.Cat(
            Ssis.Str("INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'"),
            "@[System::PackageName]",
            Ssis.Str("', '"),
            Ssis.IsoDate("@[$Project::LoadDate]"),
            Ssis.Str("', "),
            "(DT_WSTR,12)@[User::RowsLoaded]",
            Ssis.Str(", "),
            "(DT_WSTR,12)@[User::RowsRejected]",
            Ssis.Str(");"));
    }

    static int Main(string[] args)
    {
        string work = @"<bench>\r8-qwen-mcp";
        string outFolder = Path.Combine(work, "out");

        var proj = new SsisProject("CustomerSales");
        proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026, 11, 1));
        proj.Param("ExportFolder", TypeCode.String, outFolder);
        var src = proj.OleDb("Source", "localhost", "SsisCmp_Source");
        var dw = proj.OleDb("Warehouse", "localhost", "SsisCmp_R8_QwenMcp");

        // ---------------- Package 1: Stg_Customer ----------------
        var p1 = proj.Package("Stg_Customer");
        p1.Var("RowsLoaded", 0);
        p1.Var("RowsRejected", 0);

        var trunc = p1.SqlTask("SQL Empty staging", dw,
            "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");

        var f1 = p1.DataFlow("DFT Load customers");
        var s1 = f1.Source("SRC Customers", src,
            "SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID, " +
            "p.FirstName, p.LastName, e.EmailAddress " +
            "FROM Sales.Customer c " +
            "JOIN Person.Person p ON p.BusinessEntityID = c.PersonID " +
            "LEFT JOIN Person.EmailAddress e ON e.BusinessEntityID = p.BusinessEntityID");
        var d1 = f1.Derived("DER Transform", s1.Out(),
            new Col("FullName", "wstr(110)",
                "UPPER(TRIM(LastName)) + " + Ssis.Str(", ") + " + TRIM(FirstName)"),
            new Col("CustomerType", "wstr(10)",
                "ISNULL(StoreID) ? " + Ssis.Str("Individual") + " : " + Ssis.Str("Store")),
            new Col("EmailDomain", "wstr(50)",
                "ISNULL(EmailAddress) ? " + Ssis.Str("(none)") +
                " : LOWER(SUBSTRING(EmailAddress, FINDSTRING(EmailAddress, " + Ssis.Str("@") + ", 1) + 1, 50))"),
            new Col("LoadDate", "dbdate", "(DT_DBDATE)@[$Project::LoadDate]"),
            new Col("RejectReason", "wstr(50)", Ssis.Str("Missing TerritoryID")));
        var sp = f1.Split("SPL Territory check", d1.Out(), "Loaded", "Rejects", "ISNULL(TerritoryID)");
        var rcLoad = f1.RowCount("CNT Loaded", sp.Out("Loaded"), "User::RowsLoaded");
        var rcRej = f1.RowCount("CNT Rejected", sp.Out("Rejects"), "User::RowsRejected");
        f1.OleDbDest("DST stg Customer", rcLoad.Out(), dw, "[stg].[Customer]");
        f1.OleDbDest("DST stg CustomerReject", rcRej.Out(), dw, "[stg].[CustomerReject]");

        var log1 = p1.SqlTask("SQL Log run", dw, "SELECT 1").Expr("SqlStatementSource", LogExpr());
        p1.Chain(trunc, f1.Task, log1);

        // ---------------- Package 2: Export_TerritorySales ----------------
        var p2 = proj.Package("Export_TerritorySales");
        p2.Var("RowsLoaded", 0);
        p2.Var("RowsRejected", 0);
        string ym = Ssis.YyyyMm("@[$Project::LoadDate]");
        p2.ExprVar("Folder", "", "@[$Project::ExportFolder]");
        p2.ExprVar("ExportFile", "",
            Ssis.PathJoin("@[$Project::ExportFolder]",
                Ssis.Cat(Ssis.Str("TerritorySales_"), ym, Ssis.Str(".csv"))));
        p2.ExprVar("SourceQuery",
            "SELECT CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE 1 = 0",
            Ssis.Cat(
                Ssis.Str("SELECT CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE OrderDate >= '"),
                ym,
                Ssis.Str("01' AND OrderDate < DATEADD(month, 1, '"),
                ym,
                Ssis.Str("01')")));

        var mk = p2.CreateFolder("FST Make export folder", "User::Folder");

        var f2 = p2.DataFlow("DFT Export territory sales");
        var s2 = f2.SourceFromVariable("SRC Orders in month", src, "User::SourceQuery");
        var lk = f2.Lookup("LKP Customer", s2.Out(), dw,
            "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",
            new[] { "CustomerID" }, new[] { "TerritoryID", "CustomerType" }, noMatch: "redirect");
        f2.RowCount("CNT Unmatched", lk.NoMatch, "User::RowsRejected"); // dropped
        var ag = f2.Aggregate("AGG By territory", lk.Match,
            Agg.GroupBy("TerritoryID"), Agg.GroupBy("CustomerType"),
            Agg.CountAll("OrderCount"), Agg.Sum("TotalDue"));
        var d2 = f2.Derived("DER Avg and band", ag.Out(),
            new Col("AvgOrderValue", "numeric(18,2)",
                "(DT_NUMERIC,18,2)ROUND((DT_R8)TotalDue / (DT_R8)OrderCount, 2)"),
            new Col("SalesBand", "wstr(6)",
                "TotalDue >= 50000 ? " + Ssis.Str("High") + " : " + Ssis.Str("Normal")));
        var so = f2.Sort("SRT Territory type", d2.Out(), new[] { "TerritoryID", "CustomerType" });
        var rc2 = f2.RowCount("CNT File rows", so.Out(), "User::RowsLoaded");
        f2.FlatFileDest("FF TerritorySales CSV", rc2.Out(), "Export CSV",
            Path.Combine(outFolder, "TerritorySales_202611.csv"),
            new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" });
        p2.Connections["Export CSV"].Expr("ConnectionString", "@[User::ExportFile]");

        var log2 = p2.SqlTask("SQL Log run", dw, "SELECT 1").Expr("SqlStatementSource", LogExpr());
        p2.Chain(mk, f2.Task, log2);

        return proj.Save(Path.Combine(work, "CustomerSales.ispac")) == 0 ? 0 : 2;
    }
}
