using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using Microsoft.SqlServer.Dts.Runtime;
using Microsoft.SqlServer.Dts.Pipeline.Wrapper;
using RW = Microsoft.SqlServer.Dts.Runtime.Wrapper;

class Comp
{
    public IDTSComponentMetaData100 M;
    public CManagedComponentWrapper I;
}

static class B
{
    static string Root;
    const string WH = "SsisCmp_R6_Sonnet";
    static Project proj;

    static Comp NewComp(MainPipe dfp, string cls, string name)
    {
        var m = dfp.ComponentMetaDataCollection.New();
        m.ComponentClassID = cls;
        var c = new Comp { M = m, I = m.Instantiate() };
        c.I.ProvideComponentProperties();
        try { m.Name = name; } catch (Exception ex) { Console.WriteLine("name fail: " + name + " cur=" + m.Name); throw; }
        return c;
    }
    static void SetConn(Comp c, ConnectionManager cm)
    {
        c.M.RuntimeConnectionCollection[0].ConnectionManagerID = cm.ID;
        c.M.RuntimeConnectionCollection[0].ConnectionManager = DtsConvert.GetExtendedInterface(cm);
    }
    static void Reinit(Comp c) { c.I.AcquireConnections(null); c.I.ReinitializeMetaData(); c.I.ReleaseConnections(); }
    static void Prop(Comp c, string n, object v) { c.M.CustomPropertyCollection[n].Value = v; }
    static IDTSPath100 Link(MainPipe dfp, Comp from, int outIdx, Comp to)
    {
        var p = dfp.PathCollection.New();
        p.AttachPathAndPropagateNotifications(from.M.OutputCollection[outIdx], to.M.InputCollection[0]);
        return p;
    }
    static IDTSPath100 Link(MainPipe dfp, Comp from, string outName, Comp to)
    {
        var p = dfp.PathCollection.New();
        p.AttachPathAndPropagateNotifications(from.M.OutputCollection[outName], to.M.InputCollection[0]);
        return p;
    }
    static int UseCol(Comp c, string name, DTSUsageType u = DTSUsageType.UT_READONLY)
    {
        var inp = c.M.InputCollection[0];
        var vi = inp.GetVirtualInput();
        foreach (IDTSVirtualInputColumn100 vc in vi.VirtualInputColumnCollection)
            if (vc.Name == name) { c.I.SetUsageType(inp.ID, vi, vc.LineageID, u); return vc.LineageID; }
        throw new Exception("virtual column not found: " + name);
    }
    static IDTSCustomProperty100 NewProp(IDTSCustomPropertyCollection100 coll, string name, object val, bool containsId = false, bool notify = false)
    {
        var p = coll.New();
        p.Name = name; p.Value = val;
        if (containsId) p.ContainsID = true;
        if (notify) p.ExpressionType = DTSCustomPropertyExpressionType.CPET_NOTIFY;
        return p;
    }
    // {{Col}} markers -> #lineage in Expression, plain name in FriendlyExpression
    static IDTSOutputColumn100 AddDerived(Comp c, string name, string tpl, RW.DataType dt, int len, int prec, int scale)
    {
        string actual = tpl, friendly = tpl;
        foreach (Match m in Regex.Matches(tpl, @"\{\{(\w+)\}\}").Cast<Match>().GroupBy(x => x.Value).Select(g => g.First()))
        {
            string n = m.Groups[1].Value;
            int lid = UseCol(c, n);
            actual = actual.Replace("{{" + n + "}}", "#" + lid);
            friendly = friendly.Replace("{{" + n + "}}", n);
        }
        var oc = c.M.OutputCollection[0].OutputColumnCollection.New();
        oc.Name = name;
        oc.SetDataTypeProperties(dt, len, prec, scale, 0);
        oc.ErrorRowDisposition = DTSRowDisposition.RD_FailComponent;
        oc.TruncationRowDisposition = DTSRowDisposition.RD_FailComponent;
        NewProp(oc.CustomPropertyCollection, "Expression", actual, true, true);
        NewProp(oc.CustomPropertyCollection, "FriendlyExpression", friendly, false, true);
        return oc;
    }
    static void MapDest(Comp c, string[] cols)
    {
        var inp = c.M.InputCollection[0];
        var ext = inp.ExternalMetadataColumnCollection;
        foreach (var n in cols)
        {
            int lid = UseCol(c, n);
            IDTSInputColumn100 ic = null;
            foreach (IDTSInputColumn100 x in inp.InputColumnCollection) if (x.LineageID == lid) ic = x;
            IDTSExternalMetadataColumn100 ec = null;
            foreach (IDTSExternalMetadataColumn100 x in ext) if (x.Name == n) ec = x;
            if (ec == null) throw new Exception("external column not found: " + n);
            c.I.MapInputColumn(inp.ID, ic.ID, ec.ID);
        }
    }
    static TaskHost SqlTask(Package pkg, string name, ConnectionManager cm, string sql)
    {
        var th = (TaskHost)pkg.Executables.Add("STOCK:SQLTask");
        th.Name = name;
        th.Properties["Connection"].SetValue(th, cm.ID);
        th.Properties["SqlStatementSource"].SetValue(th, sql);
        return th;
    }
    static string LogExpr(string pkgNameExpr)
    {
        return "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\" + " + pkgNameExpr +
            " + \"', '\" + (DT_WSTR, 10)(DT_DBDATE)@[$Project::LoadDate] + \"', \" + (DT_WSTR, 12)@[User::RowsLoaded] + \", \" + (DT_WSTR, 12)@[User::RowsRejected] + \")\"";
    }

    static void Dump(Comp c)
    {
        Console.WriteLine("== " + c.M.Name);
        foreach (IDTSCustomProperty100 p in c.M.CustomPropertyCollection) Console.WriteLine("  prop " + p.Name + " = " + p.Value);
        foreach (IDTSOutput100 o in c.M.OutputCollection)
        {
            Console.WriteLine("  out " + o.Name + " cols=" + o.OutputColumnCollection.Count);
            foreach (IDTSOutputColumn100 oc in o.OutputColumnCollection)
            {
                Console.WriteLine("     " + oc.Name + " " + oc.DataType + " " + oc.Length);
                foreach (IDTSCustomProperty100 p in oc.CustomPropertyCollection) Console.WriteLine("        p " + p.Name + " = " + p.Value);
            }
        }
    }

    static ConnectionManager ProjCm(string name, string db)
    {
        var item = proj.ConnectionManagerItems.Add("OLEDB", name + ".conmgr");
        var cm = item.ConnectionManager;
        cm.Name = name;
        cm.ConnectionString = "Data Source=localhost;Initial Catalog=" + db + ";Provider=MSOLEDBSQL.1;Integrated Security=SSPI;Auto Translate=False;";
        return cm;
    }

    static void Pkg1()
    {
        var pkg = new Package();
        pkg.Name = "Stg_Customer";
        pkg.ProtectionLevel = DTSProtectionLevel.DontSaveSensitive;
        proj.PackageItems.Add(pkg, "Stg_Customer.dtsx");
        var cS = pkg.Connections["Source"]; var cW = pkg.Connections["Warehouse"];
        pkg.Variables.Add("RowsLoaded", false, "User", 0);
        pkg.Variables.Add("RowsRejected", false, "User", 0);

        var t1 = SqlTask(pkg, "Empty staging tables", cW, "TRUNCATE TABLE stg.Customer;\r\nTRUNCATE TABLE stg.CustomerReject;");
        var dth = (TaskHost)pkg.Executables.Add("STOCK:PipelineTask");
        dth.Name = "Load Customer";
        var dfp = (MainPipe)dth.InnerObject;

        var src = NewComp(dfp, "DTSAdapter.OLEDBSource.9", "Customer Source");
        SetConn(src, cS);
        Prop(src, "AccessMode", 2);
        Prop(src, "SqlCommand", "SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID, p.FirstName, p.LastName, e.EmailAddress\r\nFROM Sales.Customer AS c\r\nINNER JOIN Person.Person AS p ON c.PersonID = p.BusinessEntityID\r\nLEFT JOIN Person.EmailAddress AS e ON e.BusinessEntityID = p.BusinessEntityID");
        Reinit(src);
        src.I.ReleaseConnections();

        var drv = NewComp(dfp, "DTSTransform.DerivedColumn.9", "Derive Columns");
        Link(dfp, src, 0, drv);
        AddDerived(drv, "FullName", "(DT_WSTR,110)(UPPER(TRIM({{LastName}})) + \", \" + TRIM({{FirstName}}))", RW.DataType.DT_WSTR, 110, 0, 0);
        AddDerived(drv, "CustomerType", "ISNULL({{StoreID}}) ? (DT_WSTR,10)\"Individual\" : (DT_WSTR,10)\"Store\"", RW.DataType.DT_WSTR, 10, 0, 0);
        AddDerived(drv, "EmailDomain", "ISNULL({{EmailAddress}}) ? (DT_WSTR,50)\"(none)\" : (DT_WSTR,50)LOWER(SUBSTRING({{EmailAddress}}, FINDSTRING({{EmailAddress}}, \"@\", 1) + 1, 50))", RW.DataType.DT_WSTR, 50, 0, 0);
        AddDerived(drv, "LoadDate", "(DT_DBDATE)@[$Project::LoadDate]", RW.DataType.DT_DBDATE, 0, 0, 0);

        var spl = NewComp(dfp, "DTSTransform.ConditionalSplit.9", "Split Missing TerritoryID");
        Link(dfp, drv, 0, spl);
        int tid = UseCol(spl, "TerritoryID");
        var sin = spl.M.InputCollection[0];
        var so = spl.M.OutputCollection.New();
        so.Name = "Missing TerritoryID"; so.Description = "Missing TerritoryID";
        so.ErrorRowDisposition = DTSRowDisposition.RD_FailComponent; so.TruncationRowDisposition = DTSRowDisposition.RD_FailComponent;
        so.ExclusionGroup = 1; so.SynchronousInputID = sin.ID;
        NewProp(so.CustomPropertyCollection, "EvaluationOrder", 0);
        NewProp(so.CustomPropertyCollection, "Expression", "ISNULL(#" + tid + ")", true, true);
        NewProp(so.CustomPropertyCollection, "FriendlyExpression", "ISNULL(TerritoryID)", false, true);
        spl.M.OutputCollection[0].Name = "Loaded";   // default output
        // output [1] is the error output; the new one is last
        var def = spl.M.OutputCollection.Cast<IDTSOutput100>().First(o => !o.IsErrorOut && o != so);
        def.Name = "Loaded";

        // reject path
        var rsn = NewComp(dfp, "DTSTransform.DerivedColumn.9", "Add RejectReason");
        Link(dfp, spl, "Missing TerritoryID", rsn);
        AddDerived(rsn, "RejectReason", "(DT_WSTR,50)\"Missing TerritoryID\"", RW.DataType.DT_WSTR, 50, 0, 0);
        var rcR = NewComp(dfp, "DTSTransform.RowCount.9", "Count Rejected");
        Link(dfp, rsn, 0, rcR);
        Prop(rcR, "VariableName", "User::RowsRejected");
        var dR = NewComp(dfp, "DTSAdapter.OLEDBDestination.9", "Load CustomerReject");
        Link(dfp, rcR, 0, dR);
        SetConn(dR, cW);
        Prop(dR, "OpenRowset", "[stg].[CustomerReject]");
        Reinit(dR);
        Prop(dR, "AccessMode", 3);
        MapDest(dR, new[] { "CustomerID", "RejectReason", "LoadDate" });
        dR.I.ReleaseConnections();

        // loaded path
        var rcL = NewComp(dfp, "DTSTransform.RowCount.9", "Count Loaded");
        Link(dfp, spl, "Loaded", rcL);
        Prop(rcL, "VariableName", "User::RowsLoaded");
        var dL = NewComp(dfp, "DTSAdapter.OLEDBDestination.9", "Load Customer Stg");
        Link(dfp, rcL, 0, dL);
        SetConn(dL, cW);
        Prop(dL, "AccessMode", 3);
        Prop(dL, "OpenRowset", "[stg].[Customer]");
        Reinit(dL);
        MapDest(dL, new[] { "CustomerID", "AccountNumber", "FullName", "CustomerType", "TerritoryID", "EmailDomain", "LoadDate" });
        dL.I.ReleaseConnections();

        var t3 = SqlTask(pkg, "Log package run", cW, "SELECT 1");
        t3.SetExpression("SqlStatementSource", LogExpr("@[System::PackageName]"));
        pkg.PrecedenceConstraints.Add(t1, dth);
        pkg.PrecedenceConstraints.Add(dth, t3);
    }

    static void Pkg2()
    {
        var pkg = new Package();
        pkg.Name = "Export_TerritorySales";
        pkg.ProtectionLevel = DTSProtectionLevel.DontSaveSensitive;
        proj.PackageItems.Add(pkg, "Export_TerritorySales.dtsx");
        var cS = pkg.Connections["Source"]; var cW = pkg.Connections["Warehouse"];
        pkg.Variables.Add("RowsLoaded", false, "User", 0);
        pkg.Variables.Add("RowsRejected", false, "User", 0);
        string ym = "(DT_WSTR, 4)YEAR(@[$Project::LoadDate]) + RIGHT(\"0\" + (DT_WSTR, 2)MONTH(@[$Project::LoadDate]), 2)";
        var vEF = pkg.Variables.Add("ExportFile", false, "User", "");
        vEF.EvaluateAsExpression = true;
        vEF.Expression = "@[$Project::ExportFolder] + \"\\\\TerritorySales_\" + " + ym + " + \".csv\"";
        var vQ = pkg.Variables.Add("SourceQuery", false, "User", "");
        vQ.EvaluateAsExpression = true;
        vQ.Expression = "\"SELECT CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE OrderDate >= '\" + (DT_WSTR, 4)YEAR(@[$Project::LoadDate]) + \"-\" + RIGHT(\"0\" + (DT_WSTR, 2)MONTH(@[$Project::LoadDate]), 2) + \"-01' AND OrderDate < DATEADD(month, 1, '\" + (DT_WSTR, 4)YEAR(@[$Project::LoadDate]) + \"-\" + RIGHT(\"0\" + (DT_WSTR, 2)MONTH(@[$Project::LoadDate]), 2) + \"-01')\"";

        // flat file connection
        var ffcm = pkg.Connections.Add("FLATFILE");
        ffcm.Name = "TerritorySales CSV";
        ffcm.ConnectionString = Path.Combine(Root, "out", "TerritorySales_design.csv");
        ffcm.Properties["Format"].SetValue(ffcm, "Delimited");
        ffcm.Properties["ColumnNamesInFirstDataRow"].SetValue(ffcm, true);
        ffcm.Properties["TextQualifier"].SetValue(ffcm, "");
        ffcm.Properties["CodePage"].SetValue(ffcm, 1252);
        ffcm.Properties["Unicode"].SetValue(ffcm, false);
        ffcm.Properties["LocaleID"].SetValue(ffcm, 1033);
        ffcm.Properties["RowDelimiter"].SetValue(ffcm, "\r\n");
        var ff = (RW.IDTSConnectionManagerFlatFile100)ffcm.InnerObject;
        Action<string, RW.DataType, int, int, int, bool> addCol = (n, dt, w, pr, sc, last) =>
        {
            var col = ff.Columns.Add();
            col.ColumnType = "Delimited";
            col.ColumnDelimiter = last ? "\r\n" : ",";
            col.DataType = dt;
            if (dt == RW.DataType.DT_WSTR || dt == RW.DataType.DT_STR) col.MaximumWidth = w;
            col.DataPrecision = pr; col.DataScale = sc;
            ((RW.IDTSName100)col).Name = n;
        };
        addCol("TerritoryID", RW.DataType.DT_I4, 0, 0, 0, false);
        addCol("CustomerType", RW.DataType.DT_WSTR, 10, 0, 0, false);
        addCol("OrderCount", RW.DataType.DT_UI8, 0, 0, 0, false);
        addCol("TotalDue", RW.DataType.DT_CY, 0, 0, 0, false);
        addCol("AvgOrderValue", RW.DataType.DT_NUMERIC, 0, 18, 2, false);
        addCol("SalesBand", RW.DataType.DT_WSTR, 6, 0, 0, true);
        ffcm.SetExpression("ConnectionString", "@[User::ExportFile]");

        var dth = (TaskHost)pkg.Executables.Add("STOCK:PipelineTask");
        dth.Name = "Export Territory Sales";
        var dfp = (MainPipe)dth.InnerObject;

        var src = NewComp(dfp, "DTSAdapter.OLEDBSource.9", "Orders Source");
        SetConn(src, cS);
        Prop(src, "AccessMode", 2);
        Prop(src, "SqlCommand", "SELECT CustomerID, TotalDue FROM Sales.SalesOrderHeader");
        Reinit(src);
        Prop(src, "AccessMode", 3);
        Prop(src, "SqlCommandVariable", "User::SourceQuery");
        src.I.ReleaseConnections();

        // lookup
        var lk = NewComp(dfp, "DTSTransform.Lookup.9", "Lookup Customer");
        Link(dfp, src, 0, lk);
        SetConn(lk, cW);
        Prop(lk, "SqlCommand", "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer");
        Prop(lk, "NoMatchBehavior", 1);
        Reinit(lk);
        int cid = UseCol(lk, "CustomerID");
        var lin = lk.M.InputCollection[0];
        var lic = lin.InputColumnCollection.Cast<IDTSInputColumn100>().First(x => x.LineageID == cid);
        lk.I.SetInputColumnProperty(lin.ID, lic.ID, "JoinToReferenceColumn", "CustomerID");
        var lout = lk.M.OutputCollection.Cast<IDTSOutput100>().First(o => !o.IsErrorOut && o.Name != null && o.Name.IndexOf("No Match", StringComparison.OrdinalIgnoreCase) < 0);
        var oc1 = lk.I.InsertOutputColumnAt(lout.ID, 0, "TerritoryID", "");
        lk.I.SetOutputColumnProperty(lout.ID, oc1.ID, "CopyFromReferenceColumn", "TerritoryID");
        var oc2 = lk.I.InsertOutputColumnAt(lout.ID, 1, "CustomerType", "");
        lk.I.SetOutputColumnProperty(lout.ID, oc2.ID, "CopyFromReferenceColumn", "CustomerType");
        lout.ErrorRowDisposition = DTSRowDisposition.RD_NotUsed; lout.TruncationRowDisposition = DTSRowDisposition.RD_NotUsed;
        lk.I.ReleaseConnections();

        // unmatched -> RowsRejected
        var rcR = NewComp(dfp, "DTSTransform.RowCount.9", "Count Unmatched");
        var nm = lk.M.OutputCollection.Cast<IDTSOutput100>().First(o => !o.IsErrorOut && o.Name.IndexOf("No Match", StringComparison.OrdinalIgnoreCase) >= 0);
        var pu = dfp.PathCollection.New();
        pu.AttachPathAndPropagateNotifications(nm, rcR.M.InputCollection[0]);
        Prop(rcR, "VariableName", "User::RowsRejected");

        // aggregate
        var lmatch = lout;
        var agg = NewComp(dfp, "DTSTransform.Aggregate.9", "Aggregate by Territory and Type");
        var pa = dfp.PathCollection.New();
        pa.AttachPathAndPropagateNotifications(lmatch, agg.M.InputCollection[0]);
        int aT = UseCol(agg, "TerritoryID"), aC = UseCol(agg, "CustomerType"), aD = UseCol(agg, "TotalDue");
        var aout = agg.M.OutputCollection[0];
        Func<string, RW.DataType, int, int, int, int, int, int, IDTSOutputColumn100> aggCol = (n, dt, len, prc, sc, colId, type, big) =>
        {
            var c = aout.OutputColumnCollection.New();
            c.Name = n;
            c.SetDataTypeProperties(dt, len, prc, sc, 0);
            NewProp(c.CustomPropertyCollection, "AggregationColumnId", colId, colId != 0);
            NewProp(c.CustomPropertyCollection, "AggregationComparisonFlags", 0);
            NewProp(c.CustomPropertyCollection, "AggregationType", type);
            NewProp(c.CustomPropertyCollection, "IsBig", big);
            return c;
        };
        aggCol("TerritoryID", RW.DataType.DT_I4, 0, 0, 0, aT, 0, 0);
        aggCol("CustomerType", RW.DataType.DT_WSTR, 10, 0, 0, aC, 0, 0);
        aggCol("OrderCount", RW.DataType.DT_UI8, 0, 0, 0, 0, 2, 1);
        aggCol("TotalDue", RW.DataType.DT_CY, 0, 0, 0, aD, 4, 0);

        // derived
        var drv = NewComp(dfp, "DTSTransform.DerivedColumn.9", "Derive Avg and Band");
        Link(dfp, agg, 0, drv);
        AddDerived(drv, "AvgOrderValue", "(DT_NUMERIC,18,2)ROUND((DT_R8){{TotalDue}} / (DT_R8){{OrderCount}}, 2)", RW.DataType.DT_NUMERIC, 0, 18, 2);
        AddDerived(drv, "SalesBand", "{{TotalDue}} >= 50000 ? (DT_WSTR,6)\"High\" : (DT_WSTR,6)\"Normal\"", RW.DataType.DT_WSTR, 6, 0, 0);

        // sort
        var srt = NewComp(dfp, "DTSTransform.Sort.9", "Sort");
        Link(dfp, drv, 0, srt);
        foreach (var n in new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" }) UseCol(srt, n);
        var sinp = srt.M.InputCollection[0];
        foreach (IDTSInputColumn100 ic in sinp.InputColumnCollection)
        {
            int pos = ic.Name == "TerritoryID" ? 1 : ic.Name == "CustomerType" ? 2 : 0;
            srt.I.SetInputColumnProperty(sinp.ID, ic.ID, "NewSortKeyPosition", pos);
        }

        var rcL = NewComp(dfp, "DTSTransform.RowCount.9", "Count Loaded");
        Link(dfp, srt, 0, rcL);
        Prop(rcL, "VariableName", "User::RowsLoaded");

        var fd = NewComp(dfp, "DTSAdapter.FlatFileDestination.9", "TerritorySales CSV");
        Link(dfp, rcL, 0, fd);
        SetConn(fd, ffcm);
        Prop(fd, "Overwrite", true);
        Prop(fd, "Header", "");
        Reinit(fd);
        MapDest(fd, new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" });
        fd.I.ReleaseConnections();

        var t3 = SqlTask(pkg, "Log package run", cW, "SELECT 1");
        t3.SetExpression("SqlStatementSource", LogExpr("@[System::PackageName]"));
        pkg.PrecedenceConstraints.Add(dth, t3);
    }

    static void Main(string[] args)
    {
        Root = args[0];
        proj = Project.CreateProject();
        proj.Name = "CustomerSales";
        proj.ProtectionLevel = DTSProtectionLevel.DontSaveSensitive;
        var pLD = proj.Parameters.Add("LoadDate", TypeCode.DateTime);
        pLD.Value = new DateTime(2026, 11, 1);
        pLD.Required = false;
        var pEF = proj.Parameters.Add("ExportFolder", TypeCode.String);
        pEF.Value = Path.Combine(Root, "out");
        pEF.Required = false;
        ProjCm("Source", "SsisCmp_Source");
        ProjCm("Warehouse", WH);
        Pkg1();
        Pkg2();
        string ispac = Path.Combine(Root, "CustomerSales.ispac");
        if (File.Exists(ispac)) File.Delete(ispac);
        proj.SaveTo(ispac);
        Console.WriteLine("saved " + ispac);
    }
}
