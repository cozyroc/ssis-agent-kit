using System;

static class Program
{
    const string Work = @"<bench>\r5-haiku-mcp";
    const string ExportDefault = Work + @"\out";

    static int Main(string[] args)
    {
        var proj = new SsisProject("CustomerSales");
        proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026, 11, 1));
        proj.Param("ExportFolder", TypeCode.String, ExportDefault);

        var src = proj.OleDb("Source", "localhost", "SsisCmp_Source");
        var dw = proj.OleDb("Warehouse", "localhost", "SsisCmp_R5_Haiku");

        // ---------------- Package 1: Stg_Customer ----------------
        var p1 = proj.Package("Stg_Customer");
        p1.Var("RowsLoaded", 0);
        p1.Var("RowsRejected", 0);

        var clear = p1.SqlTask("SQL Clear staging", dw,
            "DELETE FROM stg.CustomerReject; DELETE FROM stg.Customer;");

        var f1 = p1.DataFlow("DFT Load Customer");
        var s1 = f1.Source("SRC Customer", src,
            "SELECT c.CustomerID, c.PersonID, c.StoreID, c.TerritoryID, c.AccountNumber, " +
            "p.FirstName, p.LastName, e.EmailAddress " +
            "FROM Sales.Customer AS c " +
            "INNER JOIN Person.Person AS p ON p.BusinessEntityID = c.PersonID " +
            "LEFT JOIN Person.EmailAddress AS e ON e.BusinessEntityID = p.BusinessEntityID");

        string emailDomain =
            "ISNULL(EmailAddress) ? " + Ssis.Str("(none)") + " : LOWER(RIGHT(EmailAddress, LEN(EmailAddress) - FINDSTRING(EmailAddress, " + Ssis.Str("@") + ", 1)))";

        var d1 = f1.Derived("DER Customer columns", s1.Out(),
            new Col("FullName", "wstr(110)", "UPPER(TRIM(LastName)) + " + Ssis.Str(", ") + " + TRIM(FirstName)"),
            new Col("CustomerType", "wstr(10)", "ISNULL(StoreID) ? " + Ssis.Str("Individual") + " : " + Ssis.Str("Store")),
            new Col("EmailDomain", "wstr(50)", emailDomain),
            new Col("LoadDate", "dbdate", "(DT_DBDATE)@[$Project::LoadDate]"));

        var sp1 = f1.Split("SPL Territory missing", d1.Out(), "Default", "Rejects", "ISNULL(TerritoryID)");

        var rowsOk = f1.RowCount("CNT Loaded", sp1.Out("Default"), "User::RowsLoaded");
        f1.OleDbDest("DST stg.Customer", rowsOk.Out(), dw, "[stg].[Customer]");

        var rej = f1.Derived("DER Reject reason", sp1.Out("Rejects"),
            new Col("RejectReason", "wstr(50)", Ssis.Str("Missing TerritoryID")));
        var rowsRej = f1.RowCount("CNT Rejected", rej.Out(), "User::RowsRejected");
        f1.OleDbDest("DST stg.CustomerReject", rowsRej.Out(), dw, "[stg].[CustomerReject]");

        var log1 = p1.SqlTask("SQL Log run", dw, "SELECT 1");
        log1.Expr("SqlStatementSource",
            "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\" + @[System::PackageName] + \"', '\" + "
            + Ssis.IsoDate("@[$Project::LoadDate]") + " + \"', \" + (DT_WSTR,12)@[User::RowsLoaded] + \", \" + (DT_WSTR,12)@[User::RowsRejected] + \")\"");

        p1.Chain(clear, f1.Task, log1);

        // ---------------- Package 2: Export_TerritorySales ----------------
        var p2 = proj.Package("Export_TerritorySales");
        p2.Var("RowsLoaded", 0);
        p2.Var("RowsRejected", 0);
        string ym = Ssis.YyyyMm("@[$Project::LoadDate]");
        p2.ExprVar("ExportFile", "", Ssis.PathJoin("@[$Project::ExportFolder]",
            Ssis.Cat(Ssis.Str("TerritorySales_"), ym, Ssis.Str(".csv"))));
        p2.ExprVar("Folder", "", "@[$Project::ExportFolder]");
        p2.ExprVar("SourceQuery", "SELECT CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE 1 = 0",
            "\"SELECT CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE OrderDate >= '\" + " + ym +
            " + \"01' AND OrderDate < DATEADD(month, 1, '\" + " + ym + " + \"01')\"");

        var mk = p2.CreateFolder("FST Make export folder", "User::Folder");

        var f2 = p2.DataFlow("DFT Export TerritorySales");
        var s2 = f2.SourceFromVariable("SRC Orders in month", src, "User::SourceQuery");

        var lk = f2.Lookup("LKP Customer", s2.Out(), dw,
            "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",
            new[] { "CustomerID" }, new[] { "TerritoryID", "CustomerType" });
        f2.RowCount("CNT Unmatched", lk.NoMatch, "User::RowsRejected");

        var agg = f2.Aggregate("AGG Territory and type", lk.Match,
            Agg.GroupBy("TerritoryID"), Agg.GroupBy("CustomerType"),
            Agg.CountAll("OrderCount"), Agg.Sum("TotalDue"));

        var d2 = f2.Derived("DER Band and average", agg.Out(),
            new Col("AvgOrderValue", "numeric(18,2)",
                "(DT_NUMERIC,18,2)ROUND((DT_NUMERIC,18,6)TotalDue / (DT_NUMERIC,18,6)OrderCount, 2)"),
            new Col("SalesBand", "wstr(10)",
                "TotalDue >= (DT_CY)50000 ? " + Ssis.Str("High") + " : " + Ssis.Str("Normal")));

        var srt = f2.Sort("SRT territory type", d2.Out(), new[] { "TerritoryID", "CustomerType" });
        var rowsOut = f2.RowCount("CNT Loaded", srt.Out(), "User::RowsLoaded");

        var exportPath = ExportDefault + @"\TerritorySales_202611.csv";
        f2.FlatFileDest("FF Export CSV", rowsOut.Out(), "Export CSV", exportPath,
            new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" });
        p2.Connections["Export CSV"].Expr("ConnectionString", "@[User::ExportFile]");

        var log2 = p2.SqlTask("SQL Log run", dw, "SELECT 1");
        log2.Expr("SqlStatementSource",
            "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\" + @[System::PackageName] + \"', '\" + "
            + Ssis.IsoDate("@[$Project::LoadDate]") + " + \"', \" + (DT_WSTR,12)@[User::RowsLoaded] + \", \" + (DT_WSTR,12)@[User::RowsRejected] + \")\"");

        p2.Chain(mk, f2.Task, log2);

        return proj.Save(Work + @"\CustomerSales.ispac") == 0 ? 0 : 2;
    }
}
