// Incremental example + regression test, over the demo data (examples\setup.sql): load only what is new since the last run.
// Watermark read into a variable (Execute SQL single-row result), ? parameters bound to variables, staging + MERGE,
// advancing the watermark, and conditional / failure precedence constraints that log the outcome. Creates its own tables.
// Run: build.ps1 -Source Build.cs [outDir] [warehouseDb] -Run * -Param "UpTo=2025-03-31"   (then again with a later UpTo)
using System;
using System.IO;

static class Build
{
    static int Main(string[] args)
    {
        string outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "out");
        string wh = args.Length > 1 ? args[1] : "SsisKitDemo_DW";

        // tables must exist while the generator runs (it reads their metadata)
        const string ddl =
            "IF SCHEMA_ID('ex') IS NULL EXEC('CREATE SCHEMA ex'); IF SCHEMA_ID('etl') IS NULL EXEC('CREATE SCHEMA etl');" +
            "IF OBJECT_ID('etl.LoadState') IS NULL CREATE TABLE etl.LoadState (Feed nvarchar(30) NOT NULL PRIMARY KEY, LoadedUpTo datetime NOT NULL);" +
            "IF OBJECT_ID('etl.LoadRun') IS NULL CREATE TABLE etl.LoadRun (LoadRunID int IDENTITY PRIMARY KEY, Feed nvarchar(30) NOT NULL," +
            " Outcome varchar(10) NOT NULL, LoadedAfter datetime NOT NULL, RowsIn int NULL, LoggedAt datetime2 NOT NULL DEFAULT SYSDATETIME());" +
            "IF OBJECT_ID('ex.FactSale') IS NULL CREATE TABLE ex.FactSale (SaleID int NOT NULL PRIMARY KEY, StoreID int NOT NULL, SoldAt datetime2(0) NOT NULL," +
            " SoldOn date NOT NULL, Amount decimal(12,2) NOT NULL);" +
            "IF OBJECT_ID('ex.StoreDayStage') IS NULL CREATE TABLE ex.StoreDayStage (StoreID int NOT NULL, SoldOn date NOT NULL, Sales int NOT NULL, Amount decimal(14,2) NOT NULL);" +
            "IF OBJECT_ID('ex.StoreDay') IS NULL CREATE TABLE ex.StoreDay (StoreID int NOT NULL, SoldOn date NOT NULL, Sales int NOT NULL, Amount decimal(14,2) NOT NULL," +
            " PRIMARY KEY (StoreID, SoldOn));" +
            "IF NOT EXISTS (SELECT 1 FROM etl.LoadState WHERE Feed = N'sales') INSERT etl.LoadState VALUES (N'sales', '2024-12-31');";
        using (var cn = new System.Data.SqlClient.SqlConnection("Data Source=localhost;Initial Catalog=" + wh + ";Integrated Security=SSPI"))
        { cn.Open(); new System.Data.SqlClient.SqlCommand(ddl, cn).ExecuteNonQuery(); }

        var proj = new SsisProject("ShopIncremental");
        proj.Param("UpTo", TypeCode.DateTime, new DateTime(2025, 6, 30, 23, 59, 59));   // load sales up to and including this moment
        var src = proj.OleDb("Source", "localhost", "SsisKitDemo_Src");
        var dw = proj.OleDb("Warehouse", "localhost", wh);

        var p = proj.Package("Load_NewSales");
        p.Var("Feed", "sales");
        p.Var("LoadedAfter", new DateTime(2000, 1, 1));   // the watermark read at the start
        p.ExprVar("UpTo", new DateTime(2000, 1, 1), "@[$Project::UpTo]");
        p.Var("RowsIn", 0);

        // 1. watermark -> User::LoadedAfter: a ? parameter in, a single-row result out
        var get = p.SqlTask("SQL Read watermark", dw, "SELECT LoadedUpTo FROM etl.LoadState WHERE Feed = ?")
                   .SqlParams("User::Feed").ResultTo("User::LoadedAfter");
        var clear = p.SqlTask("SQL Clear stage", dw, "TRUNCATE TABLE ex.StoreDayStage;");

        // 2. the new rows: detail into the fact table, a per store and day summary into staging
        var f = p.DataFlow("DFT New sales");
        var s = f.SourceWithParams("SRC Sales since watermark", src,
            "SELECT SaleID, StoreID, SoldAt, CAST(Quantity * UnitPrice * (1 - ISNULL(Discount, 0)) AS decimal(12,2)) AS Amount" +
            " FROM shop.Sale WHERE SoldAt > ? AND SoldAt <= ?", "User::LoadedAfter", "User::UpTo");
        var d = f.Derived("DER Day", s.Out(), new Col("SoldOn", "dbdate", "(DT_DBDATE)SoldAt"));
        var rc = f.RowCount("CNT Rows in", d.Out(), "User::RowsIn");
        var mc = f.Multicast("MC Detail and summary", rc.Out());
        f.OleDbDest("DST FactSale", f.NewOutput(mc), dw, "[ex].[FactSale]");
        var ag = f.Aggregate("AGG Store day", f.NewOutput(mc), Agg.GroupBy("StoreID"), Agg.GroupBy("SoldOn"),
            Agg.CountAll("Sales_u"), Agg.Sum("Amount", "Amount_u"));
        var cv = f.Derived("DER Stage types", ag.Out(),
            new Col("Sales", "i4", "(DT_I4)Sales_u"), new Col("Amount", "numeric(14,2)", "(DT_NUMERIC,14,2)Amount_u"));
        f.OleDbDest("DST StoreDayStage", cv.Out(), dw, "[ex].[StoreDayStage]");

        // 3. fold the stage into the summary (a day can arrive in two loads), then move the watermark
        var merge = p.SqlTask("SQL Merge store days", dw,
            "MERGE ex.StoreDay AS t USING ex.StoreDayStage AS s ON t.StoreID = s.StoreID AND t.SoldOn = s.SoldOn " +
            "WHEN MATCHED THEN UPDATE SET Sales = t.Sales + s.Sales, Amount = t.Amount + s.Amount " +
            "WHEN NOT MATCHED THEN INSERT (StoreID, SoldOn, Sales, Amount) VALUES (s.StoreID, s.SoldOn, s.Sales, s.Amount);");
        var advance = p.SqlTask("SQL Advance watermark", dw, "UPDATE etl.LoadState SET LoadedUpTo = ? WHERE Feed = ?")
                       .SqlParams("User::UpTo", "User::Feed");
        p.Chain(get, clear, f.Task, merge, advance);

        // 4. outcome log: which branch runs depends on a variable (expression + success) or on failure
        const string logSql = "INSERT etl.LoadRun (Feed, Outcome, LoadedAfter, RowsIn) VALUES (?, ?, ?, ?)";
        p.Var("Loaded", "loaded"); p.Var("NoData", "no data"); p.Var("Failed", "failed");
        var logLoaded = p.SqlTask("SQL Log loaded", dw, logSql).SqlParams("User::Feed", "User::Loaded", "User::LoadedAfter", "User::RowsIn");
        var logNone = p.SqlTask("SQL Log no data", dw, logSql).SqlParams("User::Feed", "User::NoData", "User::LoadedAfter", "User::RowsIn");
        var logFailed = p.SqlTask("SQL Log failed", dw, "INSERT etl.LoadRun (Feed, Outcome, LoadedAfter) VALUES (?, ?, ?)")
                         .SqlParams("User::Feed", "User::Failed", "User::LoadedAfter");
        p.When(advance, logLoaded, "@[User::RowsIn] > 0");
        p.When(advance, logNone, "@[User::RowsIn] == 0");
        p.OnFailure(f.Task, logFailed);   // nothing after the data flow runs then: no merge, the watermark stays.
        // The package still ends in failure (the data flow failed) - right for a failed load. To make a handled
        // failure count as success, raise p.MaximumErrorCount.

        return proj.Save(Path.Combine(outDir, "ShopIncremental.ispac")) == 0 ? 0 : 2;
    }
}
