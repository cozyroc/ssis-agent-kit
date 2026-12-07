// Reference solution for benchmarks/task-widereport (not shown to agents). Build with the default target (2025).
using System;
using System.IO;
using System.Linq;
using Microsoft.SqlServer.Dts.Runtime;
using Microsoft.SqlServer.Dts.Pipeline.Wrapper;

static class Build
{
    static readonly int[] Years = { 2022, 2023, 2024, 2025, 2026 };

    // numeric -> text: SSIS drops the leading zero of values between -1 and 1 (".50", "-.50"), so put it back
    static string Text(string v)
    {
        string s = "(DT_WSTR,24)" + v;
        return "(LEFT(" + s + ", 1) == \".\" ? \"0\" + " + s + " : LEFT(" + s + ", 2) == \"-.\" ? \"-0\" + SUBSTRING(" + s + ", 2, 24) : " + s + ")";
    }
    static string Pad(string expr, int width) => "RIGHT(REPLICATE(\" \", " + width + ") + " + Text(expr) + ", " + width + ")";

    static int Main(string[] args)
    {
        string outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "out");
        string wh = args.Length > 1 ? args[1] : "SsisCmp_WH_WideRef";
        Directory.CreateDirectory(outDir);
        var proj = new SsisProject("WideReport");
        proj.Param("OutputFolder", TypeCode.String, outDir);
        proj.Param("RunDate", TypeCode.DateTime, new DateTime(2026, 12, 1));
        var dw = proj.OleDb("Warehouse", "localhost", wh);
        var p = proj.Package("YearReport");

        var clear = p.SqlTask("SQL Clear report", dw, "TRUNCATE TABLE rpt.ProductYear;");
        var f = p.DataFlow("DFT Year report");
        var src = f.Source("SRC Sale lines", dw, "SELECT ProductCode, SaleYear, Amount FROM src.SaleLine WHERE SaleYear BETWEEN 2022 AND 2026");
        var agg = f.Aggregate("AGG Product year", src.Out(), Agg.GroupBy("ProductCode"), Agg.GroupBy("SaleYear"), Agg.Sum("Amount"));
        var srt = f.Sort("SRT Product", agg.Out(), new[] { "ProductCode" });   // Pivot needs its input sorted by the set key

        // Pivot (no kit helper): ProductCode = set key (1), SaleYear = pivot key (2), Amount = pivot value (3)
        var pv = f.Add("Microsoft.Pivot", "PVT Years");
        f.Connect(srt.Out(), pv);
        var usage = new[] { ("ProductCode", 1), ("SaleYear", 2), ("Amount", 3) };
        var lineage = usage.ToDictionary(u => u.Item1, u =>
        {
            var ic = f.Use(pv, u.Item1);
            pv.W.SetInputColumnProperty(pv.In.ID, ic.ID, "PivotUsage", u.Item2);
            return ic;
        });
        var o = pv.Out();
        var key = pv.W.InsertOutputColumnAt(o.ID, 0, "ProductCode", "");
        var kin = lineage["ProductCode"];
        key.SetDataTypeProperties(kin.DataType, kin.Length, kin.Precision, kin.Scale, kin.CodePage);
        pv.W.SetOutputColumnProperty(o.ID, key.ID, "SourceColumn", kin.LineageID);
        var vin = lineage["Amount"];
        foreach (var y in Years)
        {
            var oc = pv.W.InsertOutputColumnAt(o.ID, o.OutputColumnCollection.Count, "Y" + y, "");
            oc.SetDataTypeProperties(vin.DataType, vin.Length, vin.Precision, vin.Scale, vin.CodePage);
            pv.W.SetOutputColumnProperty(o.ID, oc.ID, "SourceColumn", vin.LineageID);
            pv.W.SetOutputColumnProperty(o.ID, oc.ID, "PivotKeyValue", y.ToString());
        }

        var cols = Years.Select(y => new Col("V" + y, "numeric(14,2)", "(DT_NUMERIC,14,2)Y" + y)).ToList();
        cols.Add(new Col("Total", "numeric(14,2)", "(DT_NUMERIC,14,2)(" + string.Join(" + ", Years.Select(y => "(ISNULL(Y" + y + ") ? 0 : Y" + y + ")")) + ")"));
        var d1 = f.Derived("DER Amounts", pv.Out(), cols.ToArray());
        string line = "(DT_STR,84,1252)(LEFT((DT_WSTR,10)ProductCode + REPLICATE(\" \", 10), 10) + " +
            string.Join(" + ", Years.Select(y => "(ISNULL(V" + y + ") ? REPLICATE(\" \", 12) : " + Pad("V" + y, 12) + ")")) + " + " + Pad("Total", 14) + ")";
        var d2 = f.Derived("DER Line", d1.Out(), new Col("Line", "str(84)", line));
        var mc = f.Multicast("MC Report", d2.Out());
        f.OleDbDest("DST ProductYear", f.NewOutput(mc), dw, "[rpt].[ProductYear]");
        f.FlatFileDest("FFD Report", f.NewOutput(mc), "ReportFile", Path.Combine(outDir, "ProductYear_20261201.txt"), new[] { "Line" }, header: false);
        p.Connections["ReportFile"].SetExpression("ConnectionString", Ssis.PathJoin("@[$Project::OutputFolder]",
            Ssis.Cat(Ssis.Str("ProductYear_"), "(DT_WSTR,4)YEAR(@[$Project::RunDate])", "RIGHT(\"0\" + (DT_WSTR,2)MONTH(@[$Project::RunDate]), 2)",
                     "RIGHT(\"0\" + (DT_WSTR,2)DAY(@[$Project::RunDate]), 2)", Ssis.Str(".txt"))));
        p.Chain(clear, f.Task);

        int errors = proj.Save(Path.Combine(outDir, "WideReport.ispac"));
        return errors == 0 ? 0 : 1;
    }
}
