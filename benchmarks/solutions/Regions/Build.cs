// Reference solution for benchmarks/task-regions (not shown to agents). Build with -Target 2019.
using System;
using System.IO;
using Microsoft.SqlServer.Dts.Runtime;
using Microsoft.SqlServer.Dts.Pipeline.Wrapper;
using W = Microsoft.SqlServer.Dts.Runtime.Wrapper;

static class Build
{
    // a file cache connection manager with ProductKey (DT_I4) and ProductCode (DT_STR 10, the index column)
    static ConnectionManager CacheConn(Package p, string name)
    {
        var cm = p.Connections.Add("CACHE");
        cm.Name = name;
        cm.Properties["UseFile"].SetValue(cm, true);
        cm.ConnectionString = "products.caw";
        cm.SetExpression("ConnectionString", Ssis.PathJoin("@[$Project::CacheFolder]", Ssis.Str("products.caw")));
        var cache = (W.IDTSConnectionManagerCache100)cm.InnerObject;
        var key = cache.Columns.Add(); ((W.IDTSName100)key).Name = "ProductKey"; key.DataType = W.DataType.DT_I4; key.IndexPosition = 0;
        var code = cache.Columns.Add(); ((W.IDTSName100)code).Name = "ProductCode"; code.DataType = W.DataType.DT_STR; code.Length = 10; code.CodePage = 1252; code.IndexPosition = 1;
        return cm;
    }

    static void SetConn(Comp c, ConnectionManager cm)
    {
        c.Meta.RuntimeConnectionCollection[0].ConnectionManager = DtsConvert.GetExtendedInterface(cm);
        c.Meta.RuntimeConnectionCollection[0].ConnectionManagerID = cm.ID;
    }

    static int Main(string[] args)
    {
        string outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "out");
        string wh = args.Length > 1 ? args[1] : "SsisCmp_WH_RegRef";
        Directory.CreateDirectory(outDir);
        var proj = new SsisProject("RegionLoad");
        proj.Param("CacheFolder", TypeCode.String, outDir);
        var dw = proj.OleDb("Warehouse", "localhost", wh);

        // ---- child: one region
        var c = proj.Package("LoadRegion");
        c.PackageParam("RegionCode", TypeCode.String, "A1");
        c.Var("Loaded", 0); c.Var("Rejected", 0);
        var ch = CacheConn(c, "ProductsCache");
        var clear = c.SqlTask("SQL Clear region", dw, "DELETE dw.FactSale WHERE RegionCode = ?; DELETE dw.SaleReject WHERE RegionCode = ?;")
            .SqlParams("$Package::RegionCode", "$Package::RegionCode");
        var f = c.DataFlow("DFT Load region");
        var src = f.SourceWithParams("SRC Sale", dw, "SELECT SaleID, RegionCode, ProductCode, Qty, UnitPrice, SaleDate FROM src.Sale WHERE RegionCode = ?",
            "$Package::RegionCode");
        var lk = f.Add("Microsoft.Lookup", "LKP Product cache");
        f.Connect(src.Out(), lk);
        lk.W.SetComponentProperty("ConnectionType", 1);   // cache connection manager
        lk.W.SetComponentProperty("CacheType", 0);
        lk.W.SetComponentProperty("NoMatchBehavior", 1);
        SetConn(lk, ch);
        // the cache file does not exist yet: read the columns from the connection manager in memory mode, then switch to the file
        ch.Properties["UseFile"].SetValue(ch, false);
        Flow.Reinit(lk);
        ch.Properties["UseFile"].SetValue(ch, true);
        ch.DelayValidation = true; f.Task.DelayValidation = true;   // Main writes the file before this runs
        var ic = f.Use(lk, "ProductCode");
        lk.W.SetInputColumnProperty(lk.In.ID, ic.ID, "JoinToReferenceColumn", "ProductCode");
        var m = lk.Match;
        var oc = lk.W.InsertOutputColumnAt(m.ID, m.OutputColumnCollection.Count, "ProductKey", "");
        oc.SetDataTypeProperties(W.DataType.DT_I4, 0, 0, 0, 0);
        lk.W.SetOutputColumnProperty(m.ID, oc.ID, "CopyFromReferenceColumn", "ProductKey");
        var amt = f.Derived("DER Amount", lk.Match, new Col("Amount", "numeric(12,2)", "(DT_NUMERIC,12,2)(Qty * UnitPrice)"));
        var rcl = f.RowCount("CNT Loaded", amt.Out(), "User::Loaded");
        f.OleDbDest("DST FactSale", rcl.Out(), dw, "[dw].[FactSale]");
        var rcr = f.RowCount("CNT Rejected", lk.NoMatch, "User::Rejected");
        f.OleDbDest("DST SaleReject", rcr.Out(), dw, "[dw].[SaleReject]");
        var log = c.SqlTask("SQL Log run", dw,
            "INSERT etl.RegionRun (RegionCode, RowsLoaded, RowsRejected) VALUES (?, ?, ?); UPDATE etl.Region SET LastLoadedRows = ? WHERE RegionCode = ?;")
            .SqlParams("$Package::RegionCode", "User::Loaded", "User::Rejected", "User::Loaded", "$Package::RegionCode");
        c.Chain(clear, f.Task, log);

        // ---- parent: build the cache, loop over the active regions
        var p = proj.Package("Main");
        p.Var("Regions", new object()); p.Var("RegionCode", "");
        var cw = CacheConn(p, "ProductsCacheWrite");
        var g = p.DataFlow("DFT Build product cache");
        var ps = g.Source("SRC Product", dw, "SELECT ProductKey, ProductCode FROM dim.Product");
        var ct = g.Add("Microsoft.Cache", "CCH Products");
        SetConn(ct, cw);
        g.Connect(ps.Out(), ct);
        foreach (var col in new[] { "ProductKey", "ProductCode" })
        {
            var i = g.Use(ct, col);
            ct.W.SetInputColumnProperty(ct.In.ID, i.ID, "CacheColumnName", col);
        }
        var list = p.SqlTask("SQL Active regions", dw, "SELECT RegionCode FROM etl.Region WHERE Active = 1 ORDER BY RegionCode").ResultSetTo("User::Regions");
        var loop = (ForEachLoop)p.Executables.Add("STOCK:FOREACHLOOP");
        loop.Name = "FEL Regions";
        var eh = new Application().ForEachEnumeratorInfos["Foreach ADO Enumerator"].CreateNew();
        eh.Properties["DataObjectVariable"].SetValue(eh, "User::Regions");
        eh.Properties["Type"].SetValue(eh, 1);   // 1 = rows in the first table (0 enumerates the tables)
        loop.ForEachEnumerator = eh;
        var vm = loop.VariableMappings.Add(); vm.VariableName = "User::RegionCode"; vm.ValueIndex = 0;
        loop.ExecutePackage("EPT LoadRegion", "LoadRegion", "RegionCode=User::RegionCode");
        p.Chain(g.Task, list, loop);

        int errors = proj.Save(Path.Combine(outDir, "RegionLoad.ispac"));
        return errors == 0 ? 0 : 1;
    }
}
