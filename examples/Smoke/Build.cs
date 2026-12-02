// Smoke test for the SsisKit helpers not covered by the CustomerSales example.
// Needs SsisCmp_Source and a warehouse with stg.Customer loaded; creates dbo.SmokeAgg / dbo.SmokeOrders itself.
// Run: build.ps1 -Source Build.cs <outDir> <warehouseDb>
using System;
using System.IO;

static class Build
{
    static int Main(string[] args)
    {
        string outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "out");
        string wh = args.Length > 1 ? args[1] : "SsisCmp_WH_Kit";
        var proj = new SsisProject("KitSmoke");
        proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026, 11, 1));
        proj.Param("ExportFolder", TypeCode.String, Path.Combine(outDir, "made", "by", "task"));
        var src = proj.OleDb("Source", "localhost", "SsisCmp_Source");
        var dw = proj.OleDb("Warehouse", "localhost", wh);

        var p = proj.Package("Smoke");
        p.ExprVar("Folder", "", "@[$Project::ExportFolder]");
        var seq = p.Sequence("SEQ Prepare");
        var mk = seq.CreateFolder("FST Create export folder", "User::Folder");
        var ddl = seq.SqlTask("SQL Create tables", dw,
            "IF OBJECT_ID('dbo.SmokeAgg') IS NULL CREATE TABLE dbo.SmokeAgg (MinTotal money, MaxTotal money, N bigint, NDistinct bigint, AvgTotal money);" +
            "IF OBJECT_ID('dbo.SmokeOrders') IS NULL CREATE TABLE dbo.SmokeOrders (SalesOrderID int, TotalDueStr varchar(30), Band nvarchar(10), TerritoryID int NULL);");
        var trunc = seq.SqlTask("SQL Truncate", dw, "TRUNCATE TABLE dbo.SmokeAgg; TRUNCATE TABLE dbo.SmokeOrders;");
        seq.Chain(mk, ddl, trunc);

        var f = p.DataFlow("DFT Smoke");
        var s = f.SourceWithParams("SRC Orders", src,
            "SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE OrderDate >= ? AND OrderDate < DATEADD(month, 1, ?)",
            "$Project::LoadDate", "$Project::LoadDate");
        var lk = f.Lookup("LKP Territory", s.Out(), dw, "SELECT CustomerID, TerritoryID FROM stg.Customer",
            new[] { "CustomerID" }, new[] { "TerritoryID" }, noMatch: "ignore");
        var d = f.Derived("DER Round and band", lk.Match,
            new Col("TotalDue", "replace", "ROUND(TotalDue, 0)"),
            new Col("Band", "wstr(10)", "TotalDue >= 900 ? \"high\" : \"other\""));
        var mc = f.Multicast("MC", d.Out());

        var ag = f.Aggregate("AGG Stats", f.NewOutput(mc),
            Agg.Min("TotalDue", "MinTotal"), Agg.Max("TotalDue", "MaxTotal"), Agg.CountAll("N_u"),
            Agg.CountDistinct("CustomerID", "ND_u"), Agg.Avg("TotalDue", "AvgTotal"));
        var cv = f.Convert("CNV Counts", ag.Out(), new Col("N", "i8", "N_u"), new Col("NDistinct", "i8", "ND_u"));
        f.OleDbDest("DST SmokeAgg", cv.Out(), dw, "[dbo].[SmokeAgg]");

        var sp = f.Split("SPL Bands", f.NewOutput(mc), "Low", "High", "TotalDue >= 900", "Mid", "TotalDue >= 500");
        var cv2 = f.Convert("CNV Str", sp.Out("High"), new Col("TotalDueStr", "str(30)", "TotalDue"));
        f.OleDbDest("DST SmokeOrders", cv2.Out(), dw, "[dbo].[SmokeOrders]");

        p.Chain(seq, f.Task);
        return proj.Save(Path.Combine(outDir, "KitSmoke.ispac")) == 0 ? 0 : 2;
    }
}
