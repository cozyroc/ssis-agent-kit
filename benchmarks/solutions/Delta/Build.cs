// Reference solution for benchmarks/task-delta (not shown to agents).
using System;
using System.IO;
using Microsoft.SqlServer.Dts.Runtime;

static class Build
{
    static int Main(string[] args)
    {
        string outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "out");
        string wh = args.Length > 1 ? args[1] : "SsisCmp_WH_DeltaRef";
        var proj = new SsisProject("OrderDelta");
        var src = proj.OleDb("Source", "localhost", "SsisCmp_Source");
        var dw = proj.OleDb("Warehouse", "localhost", wh);
        var p = proj.Package("LoadOrders");
        p.Var("LastID", 0);
        p.Var("RowsRead", 0);
        p.ExprVar("SourceQuery", "SELECT SalesOrderID, CustomerID, OrderDate AS OrderDateTime, TotalDue AS TotalDueMoney FROM Sales.SalesOrderHeader WHERE 1 = 0",
            "\"SELECT SalesOrderID, CustomerID, OrderDate AS OrderDateTime, TotalDue AS TotalDueMoney FROM Sales.SalesOrderHeader WHERE SalesOrderID > \" + (DT_WSTR,12)@[User::LastID]");

        // 1. watermark -> User::LastID (single-row result set): no kit helper, set on the Execute SQL Task itself
        var get = p.SqlTask("SQL Get watermark", dw, "SELECT LastID FROM etl.Watermark WHERE Name = 'SalesOrder'");
        object est = get.InnerObject;   // ExecuteSQLTask: its assembly is not referenced, and the binding collection is an interface
        var rst = est.GetType().GetProperty("ResultSetType");
        rst.SetValue(est, Enum.Parse(rst.PropertyType, "ResultSetType_SingleRow"), null);   // None = 1, SingleRow = 2
        object bindings = est.GetType().GetProperty("ResultSetBindings").GetValue(est, null);
        var ibs = Array.Find(bindings.GetType().GetInterfaces(), i => i.Name == "IDTSResultBindings");
        object bind = ibs.GetMethod("Add").Invoke(bindings, null);
        var ib = Array.Find(bind.GetType().GetInterfaces(), i => i.Name == "IDTSResultBinding");
        ib.GetProperty("ResultName").SetValue(bind, "0", null);
        ib.GetProperty("DtsVariableName").SetValue(bind, "User::LastID", null);

        var clear = p.SqlTask("SQL Clear delta", dw, "TRUNCATE TABLE stg.CustomerMonthDelta;");

        var f = p.DataFlow("DFT Load orders");
        var s = f.SourceFromVariable("SRC New orders", src, "User::SourceQuery");
        var d = f.Derived("DER Columns", s.Out(),
            new Col("OrderDate", "dbdate", "(DT_DBDATE)OrderDateTime"),
            new Col("OrderMonth", "str(7)", "(DT_STR,7,1252)((DT_WSTR,4)YEAR(OrderDateTime) + \"-\" + RIGHT(\"0\" + (DT_WSTR,2)MONTH(OrderDateTime), 2))"),
            new Col("SizeClass", "str(6)", "(DT_STR,6,1252)(TotalDueMoney >= 900 ? \"Large\" : TotalDueMoney >= 300 ? \"Medium\" : \"Small\")"),
            new Col("TotalDue", "numeric(19,4)", "(DT_NUMERIC,19,4)TotalDueMoney"));
        var rc = f.RowCount("CNT Rows read", d.Out(), "User::RowsRead");
        var mc = f.Multicast("MC", rc.Out());
        f.OleDbDest("DST FactOrder", f.NewOutput(mc), dw, "[dw].[FactOrder]");
        var ag = f.Aggregate("AGG Customer month", f.NewOutput(mc), Agg.GroupBy("CustomerID"), Agg.GroupBy("OrderMonth"),
            Agg.CountAll("OrderCount"), Agg.Sum("TotalDue", "TotalSum"));
        var d2 = f.Derived("DER Types", ag.Out(), new Col("Orders", "i4", "(DT_I4)OrderCount"), new Col("Total", "numeric(19,4)", "(DT_NUMERIC,19,4)TotalSum"));
        f.OleDbDest("DST Delta", d2.Out(), dw, "[stg].[CustomerMonthDelta]");

        var merge = p.SqlTask("SQL Merge", dw,
            "MERGE dw.CustomerMonth AS t USING stg.CustomerMonthDelta AS s ON t.CustomerID = s.CustomerID AND t.OrderMonth = s.OrderMonth " +
            "WHEN MATCHED THEN UPDATE SET Orders = t.Orders + s.Orders, Total = t.Total + s.Total " +
            "WHEN NOT MATCHED THEN INSERT (CustomerID, OrderMonth, Orders, Total) VALUES (s.CustomerID, s.OrderMonth, s.Orders, s.Total);");
        var wm = p.SqlTask("SQL Advance watermark", dw,
            "UPDATE etl.Watermark SET LastID = (SELECT MAX(SalesOrderID) FROM dw.FactOrder) WHERE Name = 'SalesOrder';");
        var loaded = p.SqlTask("SQL Log loaded", dw, "SELECT 1").Expr("SqlStatementSource",
            "\"INSERT etl.RunLog (Status, FromID, RowsRead) VALUES ('Loaded', \" + (DT_WSTR,12)@[User::LastID] + \", \" + (DT_WSTR,12)@[User::RowsRead] + \")\"");
        var nodata = p.SqlTask("SQL Log no data", dw, "SELECT 1").Expr("SqlStatementSource",
            "\"INSERT etl.RunLog (Status, FromID, RowsRead) VALUES ('NoData', \" + (DT_WSTR,12)@[User::LastID] + \", 0)\"");
        var failed = p.SqlTask("SQL Log failed", dw, "SELECT 1").Expr("SqlStatementSource",
            "\"INSERT etl.RunLog (Status, FromID, RowsRead) VALUES ('Failed', \" + (DT_WSTR,12)@[User::LastID] + \", NULL)\"");

        p.Chain(get, clear, f.Task, merge, wm);
        var c1 = p.PrecedenceConstraints.Add(wm, loaded);
        c1.EvalOp = DTSPrecedenceEvalOp.ExpressionAndConstraint; c1.Value = DTSExecResult.Success; c1.Expression = "@[User::RowsRead] > 0";
        var c2 = p.PrecedenceConstraints.Add(wm, nodata);
        c2.EvalOp = DTSPrecedenceEvalOp.ExpressionAndConstraint; c2.Value = DTSExecResult.Success; c2.Expression = "@[User::RowsRead] == 0";
        var c3 = p.PrecedenceConstraints.Add(f.Task, failed);
        c3.Value = DTSExecResult.Failure;

        return proj.Save(Path.Combine(outDir, "OrderDelta.ispac")) == 0 ? 0 : 2;
    }
}
