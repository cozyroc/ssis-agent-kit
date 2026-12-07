// Reference solution for benchmarks/task-change (not shown to agents). Opens the existing project (task-change/start) with
// SsisProject.Open, changes the packages in place (package IDs and names stay) and saves a new .ispac.
// Args: <start folder> <output folder> <warehouse database>
using System;
using System.IO;
using System.Linq;
using Microsoft.SqlServer.Dts.Runtime;
using Microsoft.SqlServer.Dts.Pipeline.Wrapper;

static class Build
{
    static int Main(string[] args)
    {
        string start = Path.GetFullPath(args[0]), outDir = Path.GetFullPath(args[1]), wh = args[2];
        var proj = SsisProject.Open(start);
        var dw = proj.Connection("Warehouse");
        dw.ConnectionString = dw.ConnectionString.Replace("SsisCmp_WH_Change", wh);
        proj.Param("MinAmount", TypeCode.Int32, 0);

        // LoadFactSales: Channel, MinAmount filter, RowsSkipped in the log
        var p = proj.Package("LoadFactSales");
        p.Var("RowsSkipped", 0);
        var f = p.OpenFlow("DFT Load sales");
        var src = f.Get("SRC Orders"); var der = f.Get("DER Types"); var cnt = f.Get("CNT Loaded"); var dst = f.Get("DST FactSales");
        src.W.SetComponentProperty("SqlCommand", "SELECT OrderID, CustomerID, OrderDate AS OrderDateTime, Amount AS AmountMoney, ChannelCode FROM src.Orders");
        Flow.Reinit(src);
        f.Unlink(der, cnt);
        var ch = f.Derived("DER Channel", der.Out(), new Col("Channel", "str(10)",
            "(DT_STR,10,1252)(ISNULL(ChannelCode) ? \"Unknown\" : ChannelCode == \"W\" ? \"Web\" : ChannelCode == \"S\" ? \"Store\" : ChannelCode == \"P\" ? \"Phone\" : \"Unknown\")"));
        var sp = f.Split("SPL Min amount", ch.Out(), "Skipped", "Keep", "AmountMoney >= (DT_CY)@[$Project::MinAmount]");
        f.RowCount("CNT Skipped", sp.Out("Skipped"), "User::RowsSkipped");
        f.Connect(sp.Out("Keep"), cnt);
        f.MapColumn(dst, "Channel");
        ((TaskHost)p.Find("SQL Log run")).Expr("SqlStatementSource", Ssis.Cat(
            Ssis.Str("INSERT etl.RunLog (PackageName, RowsLoaded, RowsSkipped) VALUES (N'"), "@[System::PackageName]", Ssis.Str("', "),
            "(DT_WSTR,12)@[User::RowsLoaded]", Ssis.Str(", "), "(DT_WSTR,12)@[User::RowsSkipped]", Ssis.Str(")")));

        // ExportDaily: Day as yyyy-MM-dd
        var e = proj.Package("ExportDaily");
        var day = e.OpenFlow("DFT Export daily").Get("DER Day text").Meta.OutputCollection[0].OutputColumnCollection
                   .Cast<IDTSOutputColumn100>().First(x => x.Name == "Day");
        string expr = "(DT_STR,10,1252)((DT_WSTR,4)YEAR(OrderDate) + \"-\" + RIGHT(\"0\" + (DT_WSTR,2)MONTH(OrderDate), 2) + \"-\" + RIGHT(\"0\" + (DT_WSTR,2)DAY(OrderDate), 2))";
        day.CustomPropertyCollection["Expression"].Value = expr;
        day.CustomPropertyCollection["FriendlyExpression"].Value = expr;

        return proj.Save(Path.Combine(outDir, "OrderMart.ispac")) == 0 ? 0 : 2;
    }
}
