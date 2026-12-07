// Reference solution for benchmarks/task-reconcile (not shown to agents).
using System;
using System.IO;
using Microsoft.SqlServer.Dts.Runtime;
using Microsoft.SqlServer.Dts.Pipeline.Wrapper;

static class Build
{
    static readonly string[] Months = { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" };

    static int Main(string[] args)
    {
        string outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "out");
        string wh = args.Length > 1 ? args[1] : "SsisCmp_WH_RecRef";
        string samples = Path.GetFullPath(args.Length > 2 ? args[2] : @"..\..\task-reconcile\samples");   // default: run from solutions\Reconcile
        var proj = new SsisProject("Reconcile");
        proj.Param("BankFile", TypeCode.String, Path.Combine(samples, "statement_2026-11.csv"));
        proj.Param("BudgetFile", TypeCode.String, Path.Combine(samples, "budget_2027.csv"));
        proj.Param("RunDate", TypeCode.DateTime, new DateTime(2026, 11, 30));
        var dw = proj.OleDb("Warehouse", "localhost", wh);
        var p = proj.Package("Reconcile");
        string ym = "YEAR(@[$Project::RunDate])", mm = "MONTH(@[$Project::RunDate])";
        p.ExprVar("LedgerSql", "SELECT PaymentRef, Amount AS LedgerAmount FROM fin.Ledger WHERE 1 = 0", Ssis.Cat(
            Ssis.Str("SELECT PaymentRef, Amount AS LedgerAmount FROM fin.Ledger WHERE YEAR(PostedOn) = "), "(DT_WSTR,4)" + ym,
            Ssis.Str(" AND MONTH(PostedOn) = "), "(DT_WSTR,2)" + mm));

        var clear = p.SqlTask("SQL Clear", dw, "SELECT 1").Expr("SqlStatementSource", Ssis.Cat(
            Ssis.Str("DELETE recon.Result WHERE RunDate = '"), Ssis.IsoDate("@[$Project::RunDate]"), Ssis.Str("'; TRUNCATE TABLE fin.Budget;")));

        // reconcile: statement (sorted in SSIS) full outer join ledger (sorted in SSIS too: SQL collation order is not SSIS order)
        var f = p.DataFlow("DFT Reconcile");
        var bk = f.FlatFileSource("FFS Statement", "Statement", Path.Combine(samples, "statement_2026-11.csv"),
            new[] { "Reference:str(30)", "ValueDate:str(10)", "AmountText:str(20)", "Text:str(200)" }, delimiter: ";",
            pathExpression: "@[$Project::BankFile]");
        var bd = f.Derived("DER Statement", bk.Out(),
            new Col("Ref", "str(20)", "(DT_STR,20,1252)UPPER(TRIM(Reference))"),
            new Col("BankDate", "dbdate", "(DT_DBDATE)(SUBSTRING(ValueDate, 7, 4) + \"-\" + SUBSTRING(ValueDate, 4, 2) + \"-\" + SUBSTRING(ValueDate, 1, 2))"),
            new Col("BankAmount", "numeric(12,2)", "(DT_NUMERIC,12,2)REPLACE(AmountText, \",\", \".\")"));
        var bs = f.Sort("SRT Statement", bd.Out(), new[] { "Ref" });
        var ls = f.SourceFromVariable("SRC Ledger", dw, "User::LedgerSql");
        var lso = f.Sort("SRT Ledger", ls.Out(), new[] { "PaymentRef" });
        var mj = f.MergeJoin("MJ Match", bs.Out(), lso.Out(), "full", 1, new[] { "Ref", "BankDate", "BankAmount" }, new[] { "PaymentRef", "LedgerAmount" });
        var rd = f.Derived("DER Result", mj.Out(),
            new Col("PaymentRef", "replace", "ISNULL(PaymentRef) ? Ref : PaymentRef"),
            new Col("Status", "str(16)", "(DT_STR,16,1252)(ISNULL(PaymentRef) ? \"MissingInLedger\" : ISNULL(Ref) ? \"MissingInBank\" : BankAmount == LedgerAmount ? \"Matched\" : \"AmountMismatch\")"),
            new Col("Difference", "numeric(12,2)", "ISNULL(PaymentRef) || ISNULL(Ref) ? NULL(DT_NUMERIC,12,2) : (DT_NUMERIC,12,2)(BankAmount - LedgerAmount)"),
            new Col("RunDate", "dbdate", "(DT_DBDATE)@[$Project::RunDate]"));
        f.OleDbDest("DST Result", rd.Out(), dw, "[recon].[Result]");

        // budget: 12 month columns -> rows with the Unpivot component (no kit helper)
        var g = p.DataFlow("DFT Budget");
        var cols = new string[13]; cols[0] = "Account:str(10)";
        for (int i = 0; i < 12; i++) cols[i + 1] = Months[i] + ":numeric(12,2)";
        var bf = g.FlatFileSource("FFS Budget", "Budget", Path.Combine(samples, "budget_2027.csv"), cols, pathExpression: "@[$Project::BudgetFile]");
        var up = g.Add("Microsoft.Unpivot", "UNP Months");
        g.Connect(bf.Out(), up);
        var o = up.Out();
        var amt = up.W.InsertOutputColumnAt(o.ID, 0, "Amount", "");
        var key = up.W.InsertOutputColumnAt(o.ID, 1, "MonthText", "");
        up.W.SetOutputColumnProperty(o.ID, key.ID, "PivotKey", true);
        var acc = up.W.InsertOutputColumnAt(o.ID, 2, "Account", "");   // pass-through columns map to their own output column
        var ia = g.Use(up, "Account");
        up.W.SetInputColumnProperty(up.In.ID, ia.ID, "DestinationColumn", acc.LineageID);
        for (int i = 0; i < 12; i++)
        {
            var ic = g.Use(up, Months[i]);
            up.W.SetInputColumnProperty(up.In.ID, ic.ID, "DestinationColumn", amt.LineageID);
            up.W.SetInputColumnProperty(up.In.ID, ic.ID, "PivotKeyValue", (i + 1).ToString());
        }
        // the value column takes its type from the mapped inputs; the pivot key column holds the PivotKeyValue strings
        up.W.SetOutputColumnDataTypeProperties(o.ID, key.ID, Microsoft.SqlServer.Dts.Runtime.Wrapper.DataType.DT_WSTR, 2, 0, 0, 0);
        var nn = g.Split("SPL Has amount", up.Out(), "Empty", "HasAmount", "!ISNULL(Amount)");   // empty cells arrive as NULL
        var md = g.Derived("DER Month", nn.Out("HasAmount"), new Col("MonthNo", "ui1", "(DT_UI1)MonthText"));
        g.OleDbDest("DST Budget", md.Out(), dw, "[fin].[Budget]");

        // OnError handler: one ErrorLog row per error event
        var eh = (DtsEventHandler)p.EventHandlers.Add("OnError");
        eh.SqlTask("SQL Log error", dw, "INSERT etl.ErrorLog (PackageName, SourceName, ErrorCode, Description) VALUES (?, ?, ?, ?)")
          .SqlParams("System::PackageName", "System::SourceName", "System::ErrorCode", "System::ErrorDescription");

        p.Chain(clear, f.Task, g.Task);
        return proj.Save(Path.Combine(outDir, "Reconcile.ispac")) == 0 ? 0 : 2;
    }
}
