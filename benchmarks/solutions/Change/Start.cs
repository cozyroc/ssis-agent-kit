// Builds the starting project of benchmarks/task-change (task-change/start), before the change request. Not shown to agents.
using System;
using System.IO;

static class Build
{
    static int Main(string[] args)
    {
        string outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "out");
        var proj = new SsisProject("OrderMart");
        proj.Param("RunDate", TypeCode.DateTime, new DateTime(2026, 11, 30));
        proj.Param("ExportFolder", TypeCode.String, @"C:\OrderMart\export");
        var dw = proj.OleDb("Warehouse", "localhost", "SsisCmp_WH_Change");

        var p = proj.Package("LoadFactSales");
        p.Var("RowsLoaded", 0);
        var tr = p.SqlTask("SQL Truncate fact", dw, "TRUNCATE TABLE dw.FactSales;");
        var f = p.DataFlow("DFT Load sales");
        var s = f.Source("SRC Orders", dw, "SELECT OrderID, CustomerID, OrderDate AS OrderDateTime, Amount AS AmountMoney FROM src.Orders");
        var d = f.Derived("DER Types", s.Out(),
            new Col("OrderDate", "dbdate", "(DT_DBDATE)OrderDateTime"), new Col("Amount", "numeric(19,4)", "(DT_NUMERIC,19,4)AmountMoney"));
        var c = f.RowCount("CNT Loaded", d.Out(), "User::RowsLoaded");
        f.OleDbDest("DST FactSales", c.Out(), dw, "[dw].[FactSales]");
        var lg = p.SqlTask("SQL Log run", dw, "SELECT 1").Expr("SqlStatementSource", Ssis.Cat(
            Ssis.Str("INSERT etl.RunLog (PackageName, RowsLoaded) VALUES (N'"), "@[System::PackageName]", Ssis.Str("', "),
            "(DT_WSTR,12)@[User::RowsLoaded]", Ssis.Str(")")));
        p.Chain(tr, f.Task, lg);

        var e = proj.Package("ExportDaily");
        e.Var("RowsExported", 0);
        e.ExprVar("ExportFile", @"C:\OrderMart\export\Daily_202611.csv",
            Ssis.PathJoin("@[$Project::ExportFolder]", Ssis.Cat(Ssis.Str("Daily_"), Ssis.YyyyMm("@[$Project::RunDate]"), Ssis.Str(".csv"))));
        e.ExprVar("FolderPath", @"C:\OrderMart\export", "@[$Project::ExportFolder]");
        e.ExprVar("DailySql", "SELECT OrderDate, COUNT(*) AS Orders, SUM(Amount) AS Amount FROM dw.FactSales WHERE 1 = 0 GROUP BY OrderDate",
            Ssis.Cat(Ssis.Str("SELECT OrderDate, COUNT(*) AS Orders, SUM(Amount) AS Amount FROM dw.FactSales WHERE YEAR(OrderDate) = "),
                "(DT_WSTR,4)YEAR(@[$Project::RunDate])", Ssis.Str(" AND MONTH(OrderDate) = "), "(DT_WSTR,2)MONTH(@[$Project::RunDate])",
                Ssis.Str(" GROUP BY OrderDate")));
        var mk = e.CreateFolder("FST Export folder", "User::FolderPath");
        var g = e.DataFlow("DFT Export daily");
        var gs = g.SourceFromVariable("SRC Daily totals", dw, "User::DailySql");
        // the reported bug: day and month are swapped (yyyy-dd-MM)
        var gd = g.Derived("DER Day text", gs.Out(), new Col("Day", "str(10)",
            "(DT_STR,10,1252)((DT_WSTR,4)YEAR(OrderDate) + \"-\" + RIGHT(\"0\" + (DT_WSTR,2)DAY(OrderDate), 2) + \"-\" + RIGHT(\"0\" + (DT_WSTR,2)MONTH(OrderDate), 2))"));
        var gso = g.Sort("SRT Day", gd.Out(), new[] { "OrderDate" });
        var gc = g.RowCount("CNT Exported", gso.Out(), "User::RowsExported");
        g.FlatFileDest("FF Daily", gc.Out(), "Daily CSV", @"C:\OrderMart\export\Daily_202611.csv", new[] { "Day", "Orders", "Amount" });
        e.Connections["Daily CSV"].Expr("ConnectionString", "@[User::ExportFile]");
        var el = e.SqlTask("SQL Log run", dw, "SELECT 1").Expr("SqlStatementSource", Ssis.Cat(
            Ssis.Str("INSERT etl.RunLog (PackageName, RowsLoaded) VALUES (N'"), "@[System::PackageName]", Ssis.Str("', "),
            "(DT_WSTR,12)@[User::RowsExported]", Ssis.Str(")")));
        e.Chain(mk, g.Task, el);
        return proj.Save(Path.Combine(outDir, "OrderMart.ispac")) == 0 ? 0 : 2;
    }
}
