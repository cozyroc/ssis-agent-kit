// Reference solution for benchmarks/task-change (not shown to agents). Loads the existing project files (task-change/start),
// changes the packages in place (so package IDs and names stay) and saves a new .ispac.
// Args: <start folder> <output folder> <warehouse database>
using System;
using System.IO;
using System.Linq;
using Microsoft.SqlServer.Dts.Runtime;
using Microsoft.SqlServer.Dts.Pipeline.Wrapper;

static class Build
{
    static Comp Get(MainPipe pipe, string name)
    {
        var m = pipe.ComponentMetaDataCollection.Cast<IDTSComponentMetaData100>().First(x => x.Name == name);
        return new Comp { Meta = m, W = m.Instantiate() };
    }

    static void Unlink(MainPipe pipe, Comp from, Comp to)
    {
        var path = pipe.PathCollection.Cast<IDTSPath100>().First(x => x.StartPoint.Component.ID == from.Meta.ID && x.EndPoint.Component.ID == to.Meta.ID);
        pipe.PathCollection.RemoveObjectByID(path.ID);
    }

    static int Main(string[] args)
    {
        string start = Path.GetFullPath(args[0]), outDir = Path.GetFullPath(args[1]), wh = args[2];
        var proj = new SsisProject("OrderMart");
        // the existing connection manager, loaded so it keeps its ID (the packages refer to it by ID)
        var cmi = proj.P.ConnectionManagerItems.Add("OLEDB", "Warehouse.conmgr");
        using (var fs = File.OpenRead(Path.Combine(start, "Warehouse.conmgr"))) cmi.Load(null, fs);
        cmi.ConnectionManager.ConnectionString = cmi.ConnectionManager.ConnectionString.Replace("SsisCmp_WH_Change", wh);
        var dw = cmi.ConnectionManager;
        proj.Param("RunDate", TypeCode.DateTime, new DateTime(2026, 11, 30));
        proj.Param("ExportFolder", TypeCode.String, @"C:\OrderMart\export");
        proj.Param("MinAmount", TypeCode.Int32, 0);
        foreach (var name in new[] { "LoadFactSales.dtsx", "ExportDaily.dtsx" })
        {
            var pk = new Package();
            pk.LoadFromXML(File.ReadAllText(Path.Combine(start, name)), null);
            proj.P.PackageItems.Add(pk, name);
        }

        // LoadFactSales: Channel, MinAmount filter, RowsSkipped in the log
        var p = proj.P.PackageItems["LoadFactSales.dtsx"].Package;
        p.Variables.Add("RowsSkipped", false, "User", 0);
        var th = (TaskHost)p.Executables["DFT Load sales"];
        var pipe = (MainPipe)th.InnerObject;
        var f = new Flow { Pipe = pipe, Task = th, Package = p };
        var src = Get(pipe, "SRC Orders"); var der = Get(pipe, "DER Types"); var cnt = Get(pipe, "CNT Loaded"); var dst = Get(pipe, "DST FactSales");
        src.W.SetComponentProperty("SqlCommand", "SELECT OrderID, CustomerID, OrderDate AS OrderDateTime, Amount AS AmountMoney, ChannelCode FROM src.Orders");
        // a loaded package does not bind its runtime connections: point the source at the project connection again
        src.Meta.RuntimeConnectionCollection[0].ConnectionManager = DtsConvert.GetExtendedInterface(p.Connections["Warehouse"]);
        src.Meta.RuntimeConnectionCollection[0].ConnectionManagerID = p.Connections["Warehouse"].ID;
        Flow.Reinit(src);
        Unlink(pipe, der, cnt);
        var ch = f.Derived("DER Channel", der.Out(), new Col("Channel", "str(10)",
            "(DT_STR,10,1252)(ISNULL(ChannelCode) ? \"Unknown\" : ChannelCode == \"W\" ? \"Web\" : ChannelCode == \"S\" ? \"Store\" : ChannelCode == \"P\" ? \"Phone\" : \"Unknown\")"));
        var sp = f.Split("SPL Min amount", ch.Out(), "Skipped", "Keep", "AmountMoney >= (DT_CY)@[$Project::MinAmount]");
        f.RowCount("CNT Skipped", sp.Out("Skipped"), "User::RowsSkipped");
        f.Connect(sp.Out("Keep"), cnt);
        // map the new Channel column on the existing destination
        var ic = f.Use(dst, "Channel");
        var ext = dst.In.ExternalMetadataColumnCollection.Cast<IDTSExternalMetadataColumn100>().First(x => x.Name == "Channel");
        dst.W.MapInputColumn(dst.In.ID, ic.ID, ext.ID);
        ((TaskHost)p.Executables["SQL Log run"]).SetExpression("SqlStatementSource", Ssis.Cat(
            Ssis.Str("INSERT etl.RunLog (PackageName, RowsLoaded, RowsSkipped) VALUES (N'"), "@[System::PackageName]", Ssis.Str("', "),
            "(DT_WSTR,12)@[User::RowsLoaded]", Ssis.Str(", "), "(DT_WSTR,12)@[User::RowsSkipped]", Ssis.Str(")")));

        // ExportDaily: Day as yyyy-MM-dd
        var e = proj.P.PackageItems["ExportDaily.dtsx"].Package;
        var ep = (MainPipe)((TaskHost)e.Executables["DFT Export daily"]).InnerObject;
        var day = Get(ep, "DER Day text").Meta.OutputCollection[0].OutputColumnCollection.Cast<IDTSOutputColumn100>().First(x => x.Name == "Day");
        string expr = "(DT_STR,10,1252)((DT_WSTR,4)YEAR(OrderDate) + \"-\" + RIGHT(\"0\" + (DT_WSTR,2)MONTH(OrderDate), 2) + \"-\" + RIGHT(\"0\" + (DT_WSTR,2)DAY(OrderDate), 2))";
        day.CustomPropertyCollection["Expression"].Value = expr;
        day.CustomPropertyCollection["FriendlyExpression"].Value = expr;

        return proj.Save(Path.Combine(outDir, "OrderMart.ispac")) == 0 ? 0 : 2;
    }
}
