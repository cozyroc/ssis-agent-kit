using System;
using System.IO;
using System.Xml;
using Microsoft.SqlServer.Dts.Runtime;
using Microsoft.SqlServer.Dts.Pipeline.Wrapper;

// Builds Stg_Customer.dtsx and Export_TerritorySales.dtsx with the SSIS managed object model.
// Connection managers are created at package level here and converted to project references afterwards.
static class Build
{
    const string BaseDir = @"<bench>\r6-haiku-plain";
    const string RawDir = BaseDir + @"\build\raw";
    const string SrcCS = "Data Source=localhost;Initial Catalog=SsisCmp_Source;Provider=MSOLEDBSQL;Integrated Security=SSPI;";
    const string WhCS = "Data Source=localhost;Initial Catalog=SsisCmp_R6_Haiku;Provider=MSOLEDBSQL;Integrated Security=SSPI;";
    const string ExportDefault = BaseDir + @"\out\TerritorySales_202610.csv";

    static void Main(string[] args)
    {
        Directory.CreateDirectory(RawDir);
        var app = new Application();
        app.SaveToXml(RawDir + @"\Stg_Customer.dtsx", BuildStg(), null);
        app.SaveToXml(RawDir + @"\Export_TerritorySales.dtsx", BuildExport(), null);
        Console.WriteLine("raw packages saved");
    }

    // ---------- helpers ----------
    static void SetTask(TaskHost th, string name, object value)
    {
        th.Properties[name].SetValue(th, value);
    }

    // SSIS DTS data type codes: DT_I4=3 DT_I8=20 DT_R8=5 DT_CY=6 DT_NUMERIC=14 DT_STR=129 DT_WSTR=130 DT_DBDATE=133
    static readonly System.Reflection.MethodInfo SetDTMethod = typeof(IDTSOutputColumn100).GetMethod("SetDataTypeProperties");
    static void SetDT(IDTSOutputColumn100 c, int code, int len, int prec, int scale)
    {
        Type pt = SetDTMethod.GetParameters()[0].ParameterType;
        int cp = (code == 129) ? 1252 : 0;
        SetDTMethod.Invoke(c, new object[] { Enum.ToObject(pt, code), len, prec, scale, cp });
    }

    static void SetCP(IDTSCustomPropertyCollection100 coll, string name, object value)
    {
        IDTSCustomProperty100 found = null;
        foreach (IDTSCustomProperty100 p in coll) { if (p.Name == name) found = p; }
        if (found == null) { found = coll.New(); found.Name = name; }
        found.Value = value;
    }

    static IDTSOutput100 OutputNamed(IDTSComponentMetaData100 m, string name)
    {
        foreach (IDTSOutput100 o in m.OutputCollection) { if (o.Name == name) return o; }
        throw new Exception("output " + name + " not found on " + m.Name);
    }

    static IDTSOutputColumn100 OutCol(IDTSOutput100 o, string name)
    {
        foreach (IDTSOutputColumn100 c in o.OutputColumnCollection) { if (c.Name == name) return c; }
        throw new Exception("output column " + name + " not found");
    }

    static IDTSInputColumn100 InCol(IDTSInput100 i, string name)
    {
        foreach (IDTSInputColumn100 c in i.InputColumnCollection) { if (c.Name == name) return c; }
        throw new Exception("input column " + name + " not found");
    }

    static Comp Add(MainPipe df, string classId, string name)
    {
        var m = df.ComponentMetaDataCollection.New();
        m.ComponentClassID = classId;
        m.Name = name;
        var w = m.Instantiate();
        w.ProvideComponentProperties();
        return new Comp { Meta = m, W = w };
    }

    class Comp
    {
        public IDTSComponentMetaData100 Meta;
        public CManagedComponentWrapper W;
    }

    static void SetP(Comp c, string name, object value)
    {
        try { c.W.SetComponentProperty(name, value); }
        catch (Exception ex) { throw new Exception("SetComponentProperty '" + name + "' on '" + c.Meta.Name + "' failed: " + ex.Message, ex); }
    }

    static void Connect(MainPipe df, IDTSOutput100 from, IDTSInput100 to)
    {
        IDTSPath100 p = df.PathCollection.New();
        p.AttachPathAndPropagateNotifications(from, to);
    }

    static void SetConn(Comp c, ConnectionManager cm)
    {
        var rc = c.Meta.RuntimeConnectionCollection[0];
        rc.ConnectionManagerID = cm.ID;
        rc.ConnectionManager = DtsConvert.GetExtendedInterface(cm);
    }

    static void Refresh(Comp c)
    {
        try
        {
            c.W.AcquireConnections(null);
            c.W.ReinitializeMetaData();
            c.W.ReleaseConnections();
        }
        catch (Exception ex)
        {
            throw new Exception("Refresh failed on '" + c.Meta.Name + "': " + ex.Message, ex);
        }
    }

    static void MapByName(Comp c)
    {
        IDTSInput100 inp = c.Meta.InputCollection[0];
        foreach (IDTSInputColumn100 ic in inp.InputColumnCollection)
        {
            foreach (IDTSExternalMetadataColumn100 e in inp.ExternalMetadataColumnCollection)
            {
                if (e.Name == ic.Name) { ic.ExternalMetadataColumnID = e.ID; break; }
            }
        }
    }

    static Executable AddSql(Package pkg, string name, ConnectionManager cm, string sql)
    {
        Executable exe = pkg.Executables.Add("Microsoft.ExecuteSQLTask");
        TaskHost th = (TaskHost)exe;
        th.Name = name;
        SetTask(th, "Connection", cm.ID);
        SetTask(th, "SqlStatementSource", sql);
        return exe;
    }

    // ---------- Package 1 ----------
    static Package BuildStg()
    {
        var pkg = new Package();
        pkg.Name = "Stg_Customer";
        pkg.ProtectionLevel = DTSProtectionLevel.DontSaveSensitive;

        ConnectionManager cmSrc = pkg.Connections.Add("OLEDB");
        cmSrc.Name = "Source"; cmSrc.ConnectionString = SrcCS;
        ConnectionManager cmWh = pkg.Connections.Add("OLEDB");
        cmWh.Name = "Warehouse"; cmWh.ConnectionString = WhCS;

        pkg.Variables.Add("RowsLoaded", false, "User", 0);
        pkg.Variables.Add("RowsRejected", false, "User", 0);

        Executable t1 = AddSql(pkg, "Truncate staging", cmWh,
            "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");

        Executable dft = pkg.Executables.Add("STOCK:PipelineTask");
        TaskHost th = (TaskHost)dft;
        th.Name = "Load customers";
        MainPipe df = (MainPipe)th.InnerObject;

        var src = Add(df, "Microsoft.OLEDBSource", "Customer source");
        SetConn(src, cmSrc);
        SetP(src, "AccessMode", 2);
        SetP(src, "SqlCommand",
            "SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID, p.FirstName, p.LastName, e.EmailAddress " +
            "FROM Sales.Customer AS c INNER JOIN Person.Person AS p ON p.BusinessEntityID = c.PersonID " +
            "LEFT JOIN Person.EmailAddress AS e ON e.BusinessEntityID = p.BusinessEntityID");
        Refresh(src);

        var dc = Add(df, "Microsoft.DerivedColumn", "Derive columns");
        Connect(df, src.Meta.OutputCollection[0], dc.Meta.InputCollection[0]);
        IDTSOutput100 dcOut = dc.Meta.OutputCollection[0];
        AddDerived(dcOut, "FullName", 130, 110,
            "UPPER(TRIM([LastName])) + \", \" + TRIM([FirstName])");
        AddDerived(dcOut, "CustomerType", 130, 10,
            "ISNULL([StoreID]) ? \"Individual\" : \"Store\"");
        AddDerived(dcOut, "EmailDomain", 130, 50,
            "ISNULL([EmailAddress]) ? \"(none)\" : LOWER(SUBSTRING([EmailAddress], FINDSTRING([EmailAddress], \"@\", 1) + 1, LEN([EmailAddress]) - FINDSTRING([EmailAddress], \"@\", 1)))");
        AddDerived(dcOut, "LoadDate", 133, 0,
            "(DT_DBDATE)$Project::LoadDate");
        AddDerived(dcOut, "RejectReason", 130, 50,
            "\"Missing TerritoryID\"");

        var cs = Add(df, "Microsoft.ConditionalSplit", "Split missing territory");
        Connect(df, dcOut, cs.Meta.InputCollection[0]);
        IDTSOutput100 rejOut = cs.Meta.OutputCollection.New();
        rejOut.Name = "Missing TerritoryID";
        SetCP(rejOut.CustomPropertyCollection, "Expression", "ISNULL([TerritoryID])");
        IDTSOutput100 defOut = null;
        foreach (IDTSOutput100 o in cs.Meta.OutputCollection) { if (o.Name != "Missing TerritoryID" && !o.IsErrorOut) defOut = o; }

        var rc1 = Add(df, "Microsoft.RowCount", "Count loaded");
        SetP(rc1, "VariableName", "User::RowsLoaded");
        Connect(df, defOut, rc1.Meta.InputCollection[0]);

        var rc2 = Add(df, "Microsoft.RowCount", "Count rejected");
        SetP(rc2, "VariableName", "User::RowsRejected");
        Connect(df, OutputNamed(cs.Meta, "Missing TerritoryID"), rc2.Meta.InputCollection[0]);

        var dstCust = Add(df, "Microsoft.OLEDBDestination", "Customer destination");
        SetConn(dstCust, cmWh);
        SetP(dstCust, "AccessMode", 0);
        SetP(dstCust, "OpenRowset", "[stg].[Customer]");
        Connect(df, rc1.Meta.OutputCollection[0], dstCust.Meta.InputCollection[0]);
        Refresh(dstCust);
        MapByName(dstCust);

        var dstRej = Add(df, "Microsoft.OLEDBDestination", "Reject destination");
        SetConn(dstRej, cmWh);
        SetP(dstRej, "AccessMode", 0);
        SetP(dstRej, "OpenRowset", "[stg].[CustomerReject]");
        Connect(df, rc2.Meta.OutputCollection[0], dstRej.Meta.InputCollection[0]);
        Refresh(dstRej);
        MapByName(dstRej);

        Executable t2 = AddSql(pkg, "Log package run", cmWh, "SELECT 1");
        ((TaskHost)t2).SetExpression("SqlStatementSource",
            "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES ('\" + @[System::PackageName] + \"', '\" + (DT_WSTR, 10)(DT_DBDATE)$Project::LoadDate + \"', \" + (DT_WSTR, 12)@[User::RowsLoaded] + \", \" + (DT_WSTR, 12)@[User::RowsRejected] + \")\"");

        pkg.PrecedenceConstraints.Add(t1, dft);
        pkg.PrecedenceConstraints.Add(dft, t2);
        return pkg;
    }

    static void AddDerived(IDTSOutput100 o, string name, int t, int len, string expr)
    {
        IDTSOutputColumn100 oc = o.OutputColumnCollection.New();
        oc.Name = name;
        SetDT(oc, t, len, 0, 0);
        SetCP(oc.CustomPropertyCollection, "Expression", expr);
        SetCP(oc.CustomPropertyCollection, "FriendlyExpression", expr);
    }

    // ---------- Package 2 ----------
    static Package BuildExport()
    {
        var pkg = new Package();
        pkg.Name = "Export_TerritorySales";
        pkg.ProtectionLevel = DTSProtectionLevel.DontSaveSensitive;

        ConnectionManager cmSrc = pkg.Connections.Add("OLEDB");
        cmSrc.Name = "Source"; cmSrc.ConnectionString = SrcCS;
        ConnectionManager cmWh = pkg.Connections.Add("OLEDB");
        cmWh.Name = "Warehouse"; cmWh.ConnectionString = WhCS;
        ConnectionManager cmFile = pkg.Connections.Add("FLATFILE");
        cmFile.Name = "ExportFile"; cmFile.ConnectionString = ExportDefault;
        cmFile.SetExpression("ConnectionString", "@[User::ExportFile]");
        ConfigureCsv((Microsoft.SqlServer.Dts.Runtime.Wrapper.IDTSConnectionManagerFlatFile100)cmFile.InnerObject);

        pkg.Variables.Add("RowsLoaded", false, "User", 0);
        pkg.Variables.Add("RowsRejected", false, "User", 0);
        Variable vq = pkg.Variables.Add("SalesQuery", false, "User",
            "SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE YEAR(OrderDate) = 2026 AND MONTH(OrderDate) = 10");
        vq.EvaluateAsExpression = true;
        vq.Expression = "\"SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE YEAR(OrderDate) = \" + (DT_WSTR,4)YEAR($Project::LoadDate) + \" AND MONTH(OrderDate) = \" + (DT_WSTR,2)MONTH($Project::LoadDate)";
        Variable ve = pkg.Variables.Add("ExportFile", false, "User", ExportDefault);
        ve.EvaluateAsExpression = true;
        ve.Expression = "$Project::ExportFolder + \"\\\\TerritorySales_\" + (DT_WSTR,4)YEAR($Project::LoadDate) + RIGHT(\"0\" + (DT_WSTR,2)MONTH($Project::LoadDate), 2) + \".csv\"";

        Executable dft = pkg.Executables.Add("STOCK:PipelineTask");
        TaskHost th = (TaskHost)dft;
        th.Name = "Export territory sales";
        MainPipe df = (MainPipe)th.InnerObject;

        var src = Add(df, "Microsoft.OLEDBSource", "Sales order source");
        SetConn(src, cmSrc);
        SetP(src, "AccessMode", 3);
        SetP(src, "SqlCommandVariable", "User::SalesQuery");
        Refresh(src);

        var lkp = Add(df, "Microsoft.Lookup", "Customer lookup");
        SetConn(lkp, cmWh);
        SetP(lkp, "SqlCommand", "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer");
        foreach (IDTSCustomProperty100 cpx in lkp.Meta.CustomPropertyCollection) { Console.WriteLine("LKP PROP " + cpx.Name + " = " + cpx.Value); }
        foreach (IDTSOutput100 oo in lkp.Meta.OutputCollection) { Console.WriteLine("LKP OUT " + oo.Name); foreach (IDTSCustomProperty100 cpo in oo.CustomPropertyCollection) { Console.WriteLine("   OPROP " + cpo.Name + " = " + cpo.Value); } }
        SetCP(lkp.Meta.CustomPropertyCollection, "NoMatchBehavior", 2);
        Connect(df, src.Meta.OutputCollection[0], lkp.Meta.InputCollection[0]);
        Refresh(lkp);
        foreach (IDTSOutputColumn100 sc in src.Meta.OutputCollection[0].OutputColumnCollection) Console.WriteLine("SRC COL " + sc.Name);
        foreach (IDTSInputColumn100 lc in lkp.Meta.InputCollection[0].InputColumnCollection) Console.WriteLine("LKP IN " + lc.Name);
        IDTSInputColumn100 joinCol = InCol(lkp.Meta.InputCollection[0], "CustomerID");
        SetCP(joinCol.CustomPropertyCollection, "JoinToReferenceColumn", "CustomerID");
        IDTSOutput100 lkpMatch = OutputNamed(lkp.Meta, "Lookup Match Output");
        AddLookupCol(lkpMatch, "TerritoryID", 3, 0);
        AddLookupCol(lkpMatch, "CustomerType", 130, 10);

        var rcRej = Add(df, "Microsoft.RowCount", "Count rejected");
        SetP(rcRej, "VariableName", "User::RowsRejected");
        Connect(df, OutputNamed(lkp.Meta, "Lookup No Match Output"), rcRej.Meta.InputCollection[0]);

        var agg = Add(df, "Microsoft.Aggregate", "Aggregate by territory and type");
        Connect(df, lkpMatch, agg.Meta.InputCollection[0]);
        IDTSOutput100 aggOut = agg.Meta.OutputCollection[0];
        IDTSInput100 aggIn = agg.Meta.InputCollection[0];
        AddAgg(aggOut, aggIn, "TerritoryID", "TerritoryID", 3, 0, AggGroupBy);
        AddAgg(aggOut, aggIn, "CustomerType", "CustomerType", 130, 10, AggGroupBy);
        AddAgg(aggOut, aggIn, "OrderCount", "SalesOrderID", 3, 0, AggCount);
        AddAgg(aggOut, aggIn, "TotalDue", "TotalDue", 6, 0, AggSum);

        var dc = Add(df, "Microsoft.DerivedColumn", "Derive order value and band");
        Connect(df, aggOut, dc.Meta.InputCollection[0]);
        IDTSOutput100 dcOut = dc.Meta.OutputCollection[0];
        AddDerived(dcOut, "AvgOrderValue", 14, 0,
            "(DT_NUMERIC,18,2)ROUND((DT_R8)[TotalDue] / [OrderCount], 2)");
        AddDerived(dcOut, "SalesBand", 130, 10,
            "[TotalDue] >= 50000 ? \"High\" : \"Normal\"");
        SetDT(OutCol(dcOut, "AvgOrderValue"), 14, 0, 18, 2);

        var srt = Add(df, "Microsoft.Sort", "Sort territory then type");
        Connect(df, dcOut, srt.Meta.InputCollection[0]);
        Refresh(srt);
        foreach (var kv in new[] { new { N = "TerritoryID", P = 1 }, new { N = "CustomerType", P = 2 } })
        {
            IDTSInputColumn100 ic = InCol(srt.Meta.InputCollection[0], kv.N);
            srt.W.SetInputColumnProperty(srt.Meta.InputCollection[0].ID, ic.ID, "SortKeyPosition", kv.P);
        }
        IDTSOutput100 srtOut = srt.Meta.OutputCollection[0];
        srtOut.IsSorted = true;
        OutCol(srtOut, "TerritoryID").SortKeyPosition = 1;
        OutCol(srtOut, "CustomerType").SortKeyPosition = 2;

        var rcLoad = Add(df, "Microsoft.RowCount", "Count loaded");
        SetP(rcLoad, "VariableName", "User::RowsLoaded");
        Connect(df, srtOut, rcLoad.Meta.InputCollection[0]);

        var fd = Add(df, "Microsoft.FlatFileDestination", "Territory sales file");
        fd.Meta.RuntimeConnectionCollection[0].ConnectionManagerID = cmFile.ID;
        fd.Meta.RuntimeConnectionCollection[0].ConnectionManager = DtsConvert.GetExtendedInterface(cmFile);
        Connect(df, rcLoad.Meta.OutputCollection[0], fd.Meta.InputCollection[0]);
        Refresh(fd);
        MapByName(fd);

        Executable t2 = AddSql(pkg, "Log package run", cmWh, "SELECT 1");
        ((TaskHost)t2).SetExpression("SqlStatementSource",
            "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES ('\" + @[System::PackageName] + \"', '\" + (DT_WSTR, 10)(DT_DBDATE)$Project::LoadDate + \"', \" + (DT_WSTR, 12)@[User::RowsLoaded] + \", \" + (DT_WSTR, 12)@[User::RowsRejected] + \")\"");
        pkg.PrecedenceConstraints.Add(dft, t2);
        return pkg;
    }

    // Aggregate operation codes (AggregationType custom property)
    const int AggGroupBy = 0, AggSum = 7, AggCount = 3;

    static void AddLookupCol(IDTSOutput100 o, string name, int t, int len)
    {
        foreach (IDTSOutputColumn100 c in o.OutputColumnCollection) { if (c.Name == name) return; }
        IDTSOutputColumn100 oc = o.OutputColumnCollection.New();
        oc.Name = name;
        SetDT(oc, t, len, 0, 0);
        SetCP(oc.CustomPropertyCollection, "CopyFromReferenceColumn", name);
    }

    static void AddAgg(IDTSOutput100 o, IDTSInput100 inp, string name, string fromCol, int t, int len, int op)
    {
        IDTSOutputColumn100 oc = o.OutputColumnCollection.New();
        oc.Name = name;
        SetDT(oc, t, len, 0, 0);
        SetCP(oc.CustomPropertyCollection, "AggregationType", op);
        SetCP(oc.CustomPropertyCollection, "InputColumnLineageID", InCol(inp, fromCol).LineageID);
    }

    static void ConfigureCsv(Microsoft.SqlServer.Dts.Runtime.Wrapper.IDTSConnectionManagerFlatFile100 ff)
    {
        ff.ColumnNamesInFirstDataRow = true;
        ff.Format = "Delimited";
        ff.RowDelimiter = "\r\n";
        string[] names = { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" };
        int[] types = { 3, 130, 3, 6, 14, 130 };
        int[] widths = { 0, 10, 0, 0, 0, 10 };
        for (int i = 0; i < names.Length; i++)
        {
            var col = ff.Columns.Add();
            col.ColumnType = "Delimited";
            col.ColumnDelimiter = ",";
            SetColName(col, names[i]);
            SetFlatDT(col, types[i], widths[i]);
        }
    }

    static void SetColName(Microsoft.SqlServer.Dts.Runtime.Wrapper.IDTSConnectionManagerFlatFileColumn100 col, string name)
    {
        ((Microsoft.SqlServer.Dts.Runtime.Wrapper.IDTSName100)col).Name = name;
    }

    static void SetFlatDT(Microsoft.SqlServer.Dts.Runtime.Wrapper.IDTSConnectionManagerFlatFileColumn100 col, int code, int width)
    {
        var t = typeof(Microsoft.SqlServer.Dts.Runtime.Wrapper.IDTSConnectionManagerFlatFileColumn100);
        var dtProp = t.GetProperty("DataType");
        dtProp.SetValue(col, Enum.ToObject(dtProp.PropertyType, code), null);
        if (width > 0) { var w = t.GetProperty("MaximumWidth"); if (w != null) w.SetValue(col, width, null); }
    }
}



