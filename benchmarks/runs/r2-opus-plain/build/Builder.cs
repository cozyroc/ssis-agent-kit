// Builds the CustomerSales SSIS project (.ispac + extracted .dtsx/.conmgr/.params) with the SSIS managed object model.
using System;
using System.IO;
using Microsoft.SqlServer.Dts.Runtime;
using Microsoft.SqlServer.Dts.Pipeline.Wrapper;
using RW = Microsoft.SqlServer.Dts.Runtime.Wrapper;

class Builder
{
    static string Root, WhDb, OutDir;
    static Application App = new Application();

    static int Main(string[] args)
    {
        Root = Path.GetFullPath(args[0]); WhDb = args[1]; OutDir = Path.Combine(Root, "out");
        string ispac = Path.Combine(Root, "bin", "CustomerSales.ispac");
        Directory.CreateDirectory(Path.GetDirectoryName(ispac));
        Directory.CreateDirectory(OutDir);
        if (File.Exists(ispac)) File.Delete(ispac);

        Project proj = Project.CreateProject(ispac);
        proj.Name = "CustomerSales";
        proj.ProtectionLevel = DTSProtectionLevel.DontSaveSensitive;

        Parameter pLd = proj.Parameters.Add("LoadDate", TypeCode.DateTime);
        pLd.Value = new DateTime(2026, 11, 1); pLd.Required = false;
        Parameter pEf = proj.Parameters.Add("ExportFolder", TypeCode.String);
        pEf.Value = OutDir; pEf.Required = false;

        AddConMgr(proj, "Source", "SsisCmp_Source");
        AddConMgr(proj, "Warehouse", WhDb);

        Package p1 = new Package(); p1.Name = "Stg_Customer"; p1.LocaleID = 1033;
        proj.PackageItems.Add(p1, "Stg_Customer.dtsx");
        p1 = proj.PackageItems["Stg_Customer.dtsx"].Package;
        BuildP1(p1);

        Package p2 = new Package(); p2.Name = "Export_TerritorySales"; p2.LocaleID = 1033;
        proj.PackageItems.Add(p2, "Export_TerritorySales.dtsx");
        p2 = proj.PackageItems["Export_TerritorySales.dtsx"].Package;
        BuildP2(p2);

        foreach (Package p in new[] { p1, p2 })
        {
            p.ProtectionLevel = DTSProtectionLevel.DontSaveSensitive;
            DTSExecResult r = p.Validate(null, null, new Events(), null);
            Console.WriteLine(p.Name + " validate: " + r);
        }
        proj.Save();
        proj.Dispose();
        Console.WriteLine("Saved " + ispac);
        return 0;
    }

    static void AddConMgr(Project proj, string name, string db)
    {
        ConnectionManagerItem item = proj.ConnectionManagerItems.Add("OLEDB", name + ".conmgr");
        item.ConnectionManager.Name = name;
        item.ConnectionManager.ConnectionString =
            "Data Source=localhost;Initial Catalog=" + db + ";Provider=MSOLEDBSQL;Integrated Security=SSPI;Auto Translate=False;";
    }

    // ---------------- helpers ----------------
    static TaskHost AddSqlTask(Package p, string name, ConnectionManager cm, string sql)
    {
        TaskHost th = (TaskHost)p.Executables.Add("STOCK:SQLTask");
        th.Name = name;
        th.Properties["Connection"].SetValue(th, cm.ID);
        th.Properties["SqlStatementSource"].SetValue(th, sql);
        return th;
    }

    static ConnectionManager Cm(Package p, string name)
    {
        foreach (ConnectionManager c in p.Connections) if (c.Name == name) return c;
        throw new Exception("No connection manager " + name + " in " + p.Name);
    }

    static IDTSComponentMetaData100 AddComp(MainPipe mp, string creationName, string name)
    {
        IDTSComponentMetaData100 m = mp.ComponentMetaDataCollection.New();
        m.ComponentClassID = creationName;
        CManagedComponentWrapper w = m.Instantiate();
        w.ProvideComponentProperties();
        m.Name = name;
        return m;
    }

    static void SetConn(IDTSComponentMetaData100 m, ConnectionManager cm)
    {
        m.RuntimeConnectionCollection[0].ConnectionManagerID = cm.ID;
        m.RuntimeConnectionCollection[0].ConnectionManager = DtsConvert.GetExtendedInterface(cm);
    }

    static void Refresh(IDTSComponentMetaData100 m)
    {
        CManagedComponentWrapper w = m.Instantiate();
        w.AcquireConnections(null);
        w.ReinitializeMetaData();
        w.ReleaseConnections();
    }

    static IDTSPath100 Connect(MainPipe mp, IDTSOutput100 o, IDTSComponentMetaData100 to)
    {
        IDTSPath100 path = mp.PathCollection.New();
        path.AttachPathAndPropagateNotifications(o, to.InputCollection[0]);
        return path;
    }

    static void UseAll(IDTSComponentMetaData100 m)
    {
        CManagedComponentWrapper w = m.Instantiate();
        IDTSInput100 inp = m.InputCollection[0];
        IDTSVirtualInput100 vi = inp.GetVirtualInput();
        foreach (IDTSVirtualInputColumn100 vc in vi.VirtualInputColumnCollection)
            w.SetUsageType(inp.ID, vi, vc.LineageID, DTSUsageType.UT_READONLY);
    }

    static IDTSInputColumn100 Use(IDTSComponentMetaData100 m, string col)
    {
        CManagedComponentWrapper w = m.Instantiate();
        IDTSInput100 inp = m.InputCollection[0];
        IDTSVirtualInput100 vi = inp.GetVirtualInput();
        foreach (IDTSVirtualInputColumn100 vc in vi.VirtualInputColumnCollection)
            if (vc.Name == col) return w.SetUsageType(inp.ID, vi, vc.LineageID, DTSUsageType.UT_READONLY);
        throw new Exception("No upstream column " + col + " for " + m.Name);
    }

    static void AddDerived(IDTSComponentMetaData100 m, string name, string expr, RW.DataType dt, int len, int prec, int scale, int cp)
    {
        IDTSOutput100 o = m.OutputCollection[0];
        IDTSOutputColumn100 c = o.OutputColumnCollection.New();
        c.Name = name;
        c.SetDataTypeProperties(dt, len, prec, scale, cp);
        c.ExternalMetadataColumnID = 0;
        c.ErrorRowDisposition = DTSRowDisposition.RD_FailComponent;
        c.TruncationRowDisposition = DTSRowDisposition.RD_FailComponent;
        IDTSCustomProperty100 e = c.CustomPropertyCollection.New();
        e.Name = "Expression"; e.Value = expr;
        IDTSCustomProperty100 f = c.CustomPropertyCollection.New();
        f.Name = "FriendlyExpression"; f.Value = expr;
    }

    static IDTSComponentMetaData100 OleDest(MainPipe mp, string name, ConnectionManager cm, string table, IDTSOutput100 from)
    {
        IDTSComponentMetaData100 d = AddComp(mp, "Microsoft.OLEDBDestination", name);
        SetConn(d, cm);
        CManagedComponentWrapper w = d.Instantiate();
        w.SetComponentProperty("AccessMode", 3);
        w.SetComponentProperty("OpenRowset", table);
        w.SetComponentProperty("FastLoadOptions", "TABLOCK,CHECK_CONSTRAINTS");
        Refresh(d);
        Connect(mp, from, d);
        IDTSInput100 inp = d.InputCollection[0];
        IDTSVirtualInput100 vi = inp.GetVirtualInput();
        foreach (IDTSExternalMetadataColumn100 ext in inp.ExternalMetadataColumnCollection)
        {
            IDTSVirtualInputColumn100 match = null;
            foreach (IDTSVirtualInputColumn100 vc in vi.VirtualInputColumnCollection) if (vc.Name == ext.Name) match = vc;
            if (match == null) throw new Exception(name + ": no upstream column for " + ext.Name);
            IDTSInputColumn100 ic = w.SetUsageType(inp.ID, vi, match.LineageID, DTSUsageType.UT_READONLY);
            w.MapInputColumn(inp.ID, ic.ID, ext.ID);
        }
        return d;
    }

    static IDTSComponentMetaData100 RowCount(MainPipe mp, string name, string variable, IDTSOutput100 from)
    {
        IDTSComponentMetaData100 rc = AddComp(mp, "Microsoft.RowCount", name);
        rc.Instantiate().SetComponentProperty("VariableName", variable);
        Connect(mp, from, rc);
        return rc;
    }

    static IDTSOutput100 OutputByName(IDTSComponentMetaData100 m, string name)
    {
        foreach (IDTSOutput100 o in m.OutputCollection) if (o.Name == name) return o;
        throw new Exception(m.Name + ": no output " + name);
    }

    static IDTSOutput100 FirstNonErrorOutput(IDTSComponentMetaData100 m)
    {
        foreach (IDTSOutput100 o in m.OutputCollection) if (!o.IsErrorOut) return o;
        throw new Exception("no output");
    }

    static void Chain(Package p, Executable a, Executable b)
    {
        p.PrecedenceConstraints.Add(a, b).Value = DTSExecResult.Success;
    }

    const string LogSqlExpr =
        "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\" + @[System::PackageName] + \"', '\" + " +
        "(DT_WSTR, 10)(DT_DBDATE)@[$Project::LoadDate] + \"', \" + (DT_WSTR, 12)@[User::RowsLoaded] + \", \" + (DT_WSTR, 12)@[User::RowsRejected] + \")\"";

    // ---------------- Package 1 ----------------
    static void BuildP1(Package p)
    {
        p.Variables.Add("RowsLoaded", false, "User", 0);
        p.Variables.Add("RowsRejected", false, "User", 0);
        ConnectionManager src = Cm(p, "Source"), wh = Cm(p, "Warehouse");

        TaskHost trunc = AddSqlTask(p, "SQL Truncate staging", wh, "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");

        TaskHost dft = (TaskHost)p.Executables.Add("STOCK:PipelineTask");
        dft.Name = "DFT Load Customer";
        dft.Properties["LocaleID"].SetValue(dft, 1033);
        MainPipe mp = (MainPipe)dft.InnerObject;

        IDTSComponentMetaData100 s = AddComp(mp, "Microsoft.OLEDBSource", "OLE_SRC Customer");
        SetConn(s, src);
        CManagedComponentWrapper sw = s.Instantiate();
        sw.SetComponentProperty("AccessMode", 2);
        sw.SetComponentProperty("SqlCommand",
            "SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID, p.FirstName, p.LastName, e.EmailAddress\r\n" +
            "FROM Sales.Customer AS c\r\nJOIN Person.Person AS p ON p.BusinessEntityID = c.PersonID\r\n" +
            "LEFT JOIN Person.EmailAddress AS e ON e.BusinessEntityID = p.BusinessEntityID");
        Refresh(s);

        IDTSComponentMetaData100 dc = AddComp(mp, "Microsoft.DerivedColumn", "DER Customer attributes");
        Connect(mp, s.OutputCollection[0], dc);
        foreach (string c in new[] { "StoreID", "FirstName", "LastName", "EmailAddress" }) Use(dc, c);
        AddDerived(dc, "FullName", "(DT_WSTR, 110)(UPPER(TRIM(LastName)) + \", \" + TRIM(FirstName))", RW.DataType.DT_WSTR, 110, 0, 0, 0);
        AddDerived(dc, "CustomerType", "(DT_WSTR, 10)(ISNULL(StoreID) ? \"Individual\" : \"Store\")", RW.DataType.DT_WSTR, 10, 0, 0, 0);
        AddDerived(dc, "EmailDomain",
            "(DT_WSTR, 50)(ISNULL(EmailAddress) ? \"(none)\" : LOWER(SUBSTRING(EmailAddress, FINDSTRING(EmailAddress, \"@\", 1) + 1, 50)))",
            RW.DataType.DT_WSTR, 50, 0, 0, 0);
        AddDerived(dc, "LoadDate", "(DT_DBDATE)@[$Project::LoadDate]", RW.DataType.DT_DBDATE, 0, 0, 0, 0);

        IDTSComponentMetaData100 cs = AddComp(mp, "Microsoft.ConditionalSplit", "CSPL TerritoryID check");
        Connect(mp, dc.OutputCollection[0], cs);
        Use(cs, "TerritoryID");
        CManagedComponentWrapper cw = cs.Instantiate();
        IDTSOutput100 def = cs.OutputCollection[0];
        def.Name = "HasTerritory";
        IDTSOutput100 rej = cw.InsertOutput(DTSInsertPlacement.IP_BEFORE, def.ID);
        rej.Name = "MissingTerritory";
        rej.Description = "Rows with a NULL TerritoryID";
        cw.SetOutputProperty(rej.ID, "Expression", "ISNULL(TerritoryID)");
        cw.SetOutputProperty(rej.ID, "FriendlyExpression", "ISNULL(TerritoryID)");
        cw.SetOutputProperty(rej.ID, "EvaluationOrder", 0);

        IDTSComponentMetaData100 rcOk = RowCount(mp, "CNT RowsLoaded", "User::RowsLoaded", OutputByName(cs, "HasTerritory"));
        OleDest(mp, "OLE_DST stg Customer", wh, "[stg].[Customer]", rcOk.OutputCollection[0]);

        IDTSComponentMetaData100 rcRej = RowCount(mp, "CNT RowsRejected", "User::RowsRejected", OutputByName(cs, "MissingTerritory"));
        IDTSComponentMetaData100 dr = AddComp(mp, "Microsoft.DerivedColumn", "DER RejectReason");
        Connect(mp, rcRej.OutputCollection[0], dr);
        AddDerived(dr, "RejectReason", "(DT_WSTR, 50)\"Missing TerritoryID\"", RW.DataType.DT_WSTR, 50, 0, 0, 0);
        OleDest(mp, "OLE_DST stg CustomerReject", wh, "[stg].[CustomerReject]", dr.OutputCollection[0]);

        TaskHost log = AddSqlTask(p, "SQL Log PackageRun", wh, "SELECT 1");
        log.SetExpression("SqlStatementSource", LogSqlExpr);

        Chain(p, trunc, dft); Chain(p, dft, log);
    }

    // ---------------- Package 2 ----------------
    static void BuildP2(Package p)
    {
        p.Variables.Add("RowsLoaded", false, "User", 0);
        p.Variables.Add("RowsRejected", false, "User", 0);
        const string yyyymm = "(DT_WSTR, 4)YEAR(@[$Project::LoadDate]) + RIGHT(\"0\" + (DT_WSTR, 2)MONTH(@[$Project::LoadDate]), 2)";
        Variable ef = p.Variables.Add("ExportFile", false, "User", "");
        ef.Expression = "@[$Project::ExportFolder] + \"\\\\TerritorySales_\" + " + yyyymm + " + \".csv\"";
        ef.EvaluateAsExpression = true;
        Variable q = p.Variables.Add("SourceQuery", false, "User", "");
        q.Expression = "\"SELECT SalesOrderID, CustomerID, OrderDate, TotalDue FROM Sales.SalesOrderHeader WHERE OrderDate >= '\" + " + yyyymm +
            " + \"01' AND OrderDate < DATEADD(month, 1, '\" + " + yyyymm + " + \"01')\"";
        q.EvaluateAsExpression = true;

        ConnectionManager src = Cm(p, "Source"), wh = Cm(p, "Warehouse");

        // Flat file connection manager
        ConnectionManager ff = p.Connections.Add("FLATFILE");
        ff.Name = "TerritorySalesFile";
        ff.Properties["LocaleID"].SetValue(ff, 1033);
        ff.ConnectionString = Path.Combine(OutDir, "TerritorySales.csv");
        ff.Properties["Format"].SetValue(ff, "Delimited");
        ff.Properties["ColumnNamesInFirstDataRow"].SetValue(ff, true);
        ff.Properties["HeaderRowDelimiter"].SetValue(ff, "\r\n");
        ff.Properties["CodePage"].SetValue(ff, 1252);
        ff.Properties["Unicode"].SetValue(ff, false);
        ff.Properties["TextQualifier"].SetValue(ff, "<none>");
        ff.SetExpression("ConnectionString", "@[User::ExportFile]");
        RW.IDTSConnectionManagerFlatFile100 ffi = (RW.IDTSConnectionManagerFlatFile100)ff.InnerObject;
        string[] names = { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" };
        RW.DataType[] types = { RW.DataType.DT_I4, RW.DataType.DT_STR, RW.DataType.DT_UI8, RW.DataType.DT_CY, RW.DataType.DT_NUMERIC, RW.DataType.DT_STR };
        int[] lens = { 0, 10, 0, 0, 0, 6 };
        for (int i = 0; i < names.Length; i++)
        {
            RW.IDTSConnectionManagerFlatFileColumn100 col = ffi.Columns.Add();
            col.ColumnType = "Delimited";
            col.ColumnDelimiter = i == names.Length - 1 ? "\r\n" : ",";
            col.DataType = types[i];
            col.MaximumWidth = lens[i];
            col.ColumnWidth = 0;
            if (types[i] == RW.DataType.DT_NUMERIC) { col.DataPrecision = 18; col.DataScale = 2; }
            col.TextQualified = false;
            ((RW.IDTSName100)col).Name = names[i];
        }

        TaskHost dft = (TaskHost)p.Executables.Add("STOCK:PipelineTask");
        dft.Name = "DFT Export TerritorySales";
        dft.Properties["LocaleID"].SetValue(dft, 1033);
        MainPipe mp = (MainPipe)dft.InnerObject;

        IDTSComponentMetaData100 s = AddComp(mp, "Microsoft.OLEDBSource", "OLE_SRC SalesOrderHeader");
        SetConn(s, src);
        CManagedComponentWrapper sw = s.Instantiate();
        sw.SetComponentProperty("AccessMode", 3);
        sw.SetComponentProperty("SqlCommandVariable", "User::SourceQuery");
        Refresh(s);

        // Lookup
        IDTSComponentMetaData100 lk = AddComp(mp, "Microsoft.Lookup", "LKP stg Customer");
        SetConn(lk, wh);
        CManagedComponentWrapper lw = lk.Instantiate();
        lw.SetComponentProperty("SqlCommand", "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer");
        lw.SetComponentProperty("CacheType", 0);
        lw.SetComponentProperty("NoMatchBehavior", 1);
        Connect(mp, s.OutputCollection[0], lk);
        IDTSInputColumn100 key = Use(lk, "CustomerID");
        lw.SetInputColumnProperty(lk.InputCollection[0].ID, key.ID, "JoinToReferenceColumn", "CustomerID");
        IDTSOutput100 match = OutputByName(lk, "Lookup Match Output");
        AddLookupOut(lw, lk, match, "TerritoryID", RW.DataType.DT_I4, 0);
        AddLookupOut(lw, lk, match, "CustomerType", RW.DataType.DT_WSTR, 10);
        RowCount(mp, "CNT RowsRejected (no match)", "User::RowsRejected", OutputByName(lk, "Lookup No Match Output"));

        // Aggregate
        IDTSComponentMetaData100 ag = AddComp(mp, "Microsoft.Aggregate", "AGG Territory CustomerType");
        Connect(mp, match, ag);
        CManagedComponentWrapper aw = ag.Instantiate();
        IDTSOutput100 ao = ag.OutputCollection[0];
        AggCol(aw, ag, ao, "TerritoryID", "TerritoryID", 0);
        AggCol(aw, ag, ao, "CustomerType", "CustomerType", 0);
        AggCol(aw, ag, ao, "SalesOrderID", "OrderCount", 1);
        AggCol(aw, ag, ao, "TotalDue", "TotalDue", 4);

        // Derived Column
        IDTSComponentMetaData100 dc = AddComp(mp, "Microsoft.DerivedColumn", "DER AvgOrderValue SalesBand");
        Connect(mp, ao, dc);
        foreach (string c in new[] { "CustomerType", "OrderCount", "TotalDue" }) Use(dc, c);
        AddDerived(dc, "AvgOrderValue", "(DT_NUMERIC, 18, 2)ROUND((DT_NUMERIC, 18, 6)TotalDue / (DT_NUMERIC, 18, 0)OrderCount, 2)",
            RW.DataType.DT_NUMERIC, 0, 18, 2, 0);
        AddDerived(dc, "SalesBand", "(DT_STR, 6, 1252)(TotalDue >= 50000 ? \"High\" : \"Normal\")", RW.DataType.DT_STR, 6, 0, 0, 1252);
        AddDerived(dc, "CustomerTypeText", "(DT_STR, 10, 1252)CustomerType", RW.DataType.DT_STR, 10, 0, 0, 1252);

        // Sort
        IDTSComponentMetaData100 so = AddComp(mp, "Microsoft.Sort", "SRT Territory CustomerType");
        Connect(mp, dc.OutputCollection[0], so);
        CManagedComponentWrapper sow = so.Instantiate();
        IDTSInput100 sin = so.InputCollection[0];
        IDTSVirtualInput100 svi = sin.GetVirtualInput();
        foreach (IDTSVirtualInputColumn100 vc in svi.VirtualInputColumnCollection)
        {
            IDTSInputColumn100 ic = sow.SetUsageType(sin.ID, svi, vc.LineageID, DTSUsageType.UT_READONLY);
            int pos = vc.Name == "TerritoryID" ? 1 : vc.Name == "CustomerType" ? 2 : 0;
            sow.SetInputColumnProperty(sin.ID, ic.ID, "NewSortKeyPosition", pos);
        }

        IDTSComponentMetaData100 rc = RowCount(mp, "CNT RowsLoaded", "User::RowsLoaded", so.OutputCollection[0]);

        // Flat File Destination
        IDTSComponentMetaData100 fd = AddComp(mp, "Microsoft.FlatFileDestination", "FF_DST TerritorySales");
        SetConn(fd, ff);
        fd.Instantiate().SetComponentProperty("Overwrite", true);
        Refresh(fd);
        Connect(mp, rc.OutputCollection[0], fd);
        CManagedComponentWrapper fw = fd.Instantiate();
        IDTSInput100 fin = fd.InputCollection[0];
        IDTSVirtualInput100 fvi = fin.GetVirtualInput();
        foreach (IDTSExternalMetadataColumn100 ext in fin.ExternalMetadataColumnCollection)
        {
            string up = ext.Name == "CustomerType" ? "CustomerTypeText" : ext.Name;
            IDTSVirtualInputColumn100 m = null;
            foreach (IDTSVirtualInputColumn100 vc in fvi.VirtualInputColumnCollection) if (vc.Name == up) m = vc;
            if (m == null) throw new Exception("flat file: no upstream " + up);
            IDTSInputColumn100 ic = fw.SetUsageType(fin.ID, fvi, m.LineageID, DTSUsageType.UT_READONLY);
            fw.MapInputColumn(fin.ID, ic.ID, ext.ID);
        }

        TaskHost log = AddSqlTask(p, "SQL Log PackageRun", wh, "SELECT 1");
        log.SetExpression("SqlStatementSource", LogSqlExpr);
        Chain(p, dft, log);
    }

    static void AddLookupOut(CManagedComponentWrapper w, IDTSComponentMetaData100 lk, IDTSOutput100 o, string name, RW.DataType dt, int len)
    {
        IDTSOutputColumn100 c = w.InsertOutputColumnAt(o.ID, o.OutputColumnCollection.Count, name, "");
        c.SetDataTypeProperties(dt, len, 0, 0, 0);
        c.CustomPropertyCollection["CopyFromReferenceColumn"].Value = name;
    }

    static void AggCol(CManagedComponentWrapper w, IDTSComponentMetaData100 ag, IDTSOutput100 o, string inCol, string outName, int aggType)
    {
        IDTSInput100 inp = ag.InputCollection[0];
        IDTSVirtualInput100 vi = inp.GetVirtualInput();
        IDTSVirtualInputColumn100 vc = null;
        foreach (IDTSVirtualInputColumn100 v in vi.VirtualInputColumnCollection) if (v.Name == inCol) vc = v;
        IDTSInputColumn100 ic = null;
        foreach (IDTSInputColumn100 x in inp.InputColumnCollection) if (x.LineageID == vc.LineageID) ic = x;
        if (ic == null) ic = w.SetUsageType(inp.ID, vi, vc.LineageID, DTSUsageType.UT_READONLY);
        IDTSOutputColumn100 oc = w.InsertOutputColumnAt(o.ID, o.OutputColumnCollection.Count, outName, "");
        oc.CustomPropertyCollection["AggregationColumnId"].Value = ic.LineageID;
        oc.CustomPropertyCollection["AggregationType"].Value = aggType;
        if (aggType == 1) oc.SetDataTypeProperties(RW.DataType.DT_UI8, 0, 0, 0, 0);
        else oc.SetDataTypeProperties(ic.DataType, ic.Length, ic.Precision, ic.Scale, ic.CodePage);
    }
}

class Events : DefaultEvents
{
    public override bool OnError(DtsObject source, int errorCode, string subComponent, string description, string helpFile, int helpContext, string idofInterfaceWithError)
    {
        Console.WriteLine("  ERROR [" + subComponent + "] " + description);
        return false;
    }
    public override void OnWarning(DtsObject source, int warningCode, string subComponent, string description, string helpFile, int helpContext, string idofInterfaceWithError)
    {
        Console.WriteLine("  WARN [" + subComponent + "] " + description);
    }
}
