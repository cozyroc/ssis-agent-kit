using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.SqlServer.Dts.Runtime;
using Microsoft.SqlServer.Dts.Pipeline.Wrapper;
using RW = Microsoft.SqlServer.Dts.Runtime.Wrapper;

// Builds the two raw .dtsx files with the SSIS managed object model (package-scoped connections + package
// parameters as stand-ins; Finish.ps1 rewrites them to project connection managers / project parameters).
class Comp { public IDTSComponentMetaData100 Md; public CManagedComponentWrapper Inst; }

static class B
{
    public static Application App = new Application();
    public const string ConnS = "Data Source=localhost;Initial Catalog=SsisCmp_Source;Provider=MSOLEDBSQL;Integrated Security=SSPI;Application Name=SSIS-CustomerSales;";
    public const string ConnW = "Data Source=localhost;Initial Catalog=SsisCmp_R2_SonnetPlain;Provider=MSOLEDBSQL;Integrated Security=SSPI;Application Name=SSIS-CustomerSales;";
    public static string OutFolder;

    public static ConnectionManager OleDb(Package p, string name, string cs)
    {
        var cm = p.Connections.Add("OLEDB"); cm.Name = name; cm.ConnectionString = cs; return cm;
    }
    public static Package NewPackage(string name)
    {
        var p = new Package();
        p.Name = name;
        p.ProtectionLevel = DTSProtectionLevel.DontSaveSensitive;
        p.LocaleID = 1033;
        var a = p.Parameters.Add("LoadDate", TypeCode.DateTime); a.Value = new DateTime(2026, 11, 1);
        var b = p.Parameters.Add("ExportFolder", TypeCode.String); b.Value = OutFolder;
        return p;
    }
    public static Comp Add(MainPipe pipe, string info, string name)
    {
        var md = pipe.ComponentMetaDataCollection.New();
        string cls = App.PipelineComponentInfos.Cast<PipelineComponentInfo>().First(i => i.Name == info).CreationName;
        md.ComponentClassID = cls; md.Name = name;
        var inst = md.Instantiate(); inst.ProvideComponentProperties(); md.Name = name;
        return new Comp { Md = md, Inst = inst };
    }
    public static void Conn(Comp c, ConnectionManager cm, int idx = 0)
    {
        var rc = c.Md.RuntimeConnectionCollection[idx];
        rc.ConnectionManagerID = cm.ID;
        rc.ConnectionManager = DtsConvert.GetExtendedInterface(cm);
    }
    public static void Reinit(Comp c) { c.Inst.AcquireConnections(null); c.Inst.ReinitializeMetaData(); c.Inst.ReleaseConnections(); }
    public static void Link(MainPipe pipe, IDTSOutput100 from, Comp to)
    {
        var p = pipe.PathCollection.New();
        p.AttachPathAndPropagateNotifications(from, to.Md.InputCollection[0]);
    }
    public static void Link(MainPipe pipe, Comp from, Comp to) { Link(pipe, from.Md.OutputCollection[0], to); }
    public static void UseCols(Comp c, params string[] names)
    {
        var inp = c.Md.InputCollection[0]; var vin = inp.GetVirtualInput();
        foreach (IDTSVirtualInputColumn100 vc in vin.VirtualInputColumnCollection)
            if (names.Length == 0 || names.Contains(vc.Name)) c.Inst.SetUsageType(inp.ID, vin, vc.LineageID, DTSUsageType.UT_READONLY);
    }
    public static IDTSInputColumn100 UseCol(Comp c, string name)
    {
        var inp = c.Md.InputCollection[0]; var vin = inp.GetVirtualInput();
        foreach (IDTSVirtualInputColumn100 vc in vin.VirtualInputColumnCollection)
            if (vc.Name == name) return c.Inst.SetUsageType(inp.ID, vin, vc.LineageID, DTSUsageType.UT_READONLY);
        throw new Exception("no column " + name);
    }
    public static int Lineage(Comp c, string name)
    {
        var vin = c.Md.InputCollection[0].GetVirtualInput();
        foreach (IDTSVirtualInputColumn100 vc in vin.VirtualInputColumnCollection) if (vc.Name == name) return vc.LineageID;
        throw new Exception("no column " + name);
    }
    public static string LineageRef(MainPipe pipe, Comp c, string name)
    {
        int id = Lineage(c, name);
        var o = pipe.GetObjectByID(id);
        return Prefix + ((IDTSOutputColumn100)o).IdentificationString;
    }
    public static MainPipe CurPipe; public static string Prefix;
    public static void Derived(Comp c, string name, string expr, RW.DataType dt, int len, int prec, int scale, int cp)
    {
        var o = c.Md.OutputCollection[0];
        var col = c.Inst.InsertOutputColumnAt(o.ID, o.OutputColumnCollection.Count, name, "");
        col.SetDataTypeProperties(dt, len, prec, scale, cp);
        foreach (Match mm in Regex.Matches(expr, @"\{([^}]+)\}")) UseCol(c, mm.Groups[1].Value);
        string lin = Regex.Replace(expr, @"\{([^}]+)\}", m => "#{" + LineageRef(CurPipe, c, m.Groups[1].Value) + "}");
        string fri = Regex.Replace(expr, @"\{([^}]+)\}", m => m.Groups[1].Value);
        col.CustomPropertyCollection["Expression"].Value = lin;
        col.CustomPropertyCollection["FriendlyExpression"].Value = fri;
    }
    public static void MapDest(Comp c, params string[] names)
    {
        var inp = c.Md.InputCollection[0]; var vin = inp.GetVirtualInput();
        foreach (IDTSVirtualInputColumn100 vc in vin.VirtualInputColumnCollection)
        {
            if (!names.Contains(vc.Name)) continue;
            var ic = c.Inst.SetUsageType(inp.ID, vin, vc.LineageID, DTSUsageType.UT_READONLY);
            IDTSExternalMetadataColumn100 ext = null;
            foreach (IDTSExternalMetadataColumn100 e in inp.ExternalMetadataColumnCollection) if (e.Name == vc.Name) ext = e;
            if (ext == null) throw new Exception("no ext col " + vc.Name);
            ic.ExternalMetadataColumnID = ext.ID;
        }
    }
    public static TaskHost SqlTask(Package p, string name, ConnectionManager cm, string sql)
    {
        var t = (TaskHost)p.Executables.Add("STOCK:SQLTask");
        t.Name = name;
        t.Properties["Connection"].SetValue(t, cm.ID);
        t.Properties["SqlStatementSource"].SetValue(t, sql);
        return t;
    }
    public static string LogExpr(string pkgName)
    {
        return "\"INSERT etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\" + @[System::PackageName] + \"', '\" + SUBSTRING((DT_WSTR, 30)(DT_DBDATE)@[$Package::LoadDate], 1, 10) + \"', \" + (DT_WSTR, 12)@[User::RowsLoaded] + \", \" + (DT_WSTR, 12)@[User::RowsRejected] + \")\"";
    }
}

static class Program
{
    static int Main(string[] args)
    {
        B.OutFolder = args[1];
        string dir = args[0];
        Directory.CreateDirectory(dir);
        Package p1 = P1();
        B.App.SaveToXml(Path.Combine(dir, "Stg_Customer.raw.dtsx"), p1, null);
        Package p2 = P2();
        B.App.SaveToXml(Path.Combine(dir, "Export_TerritorySales.raw.dtsx"), p2, null);
        Console.WriteLine("built");
        return 0;
    }

    static Package P1()
    {
        var pkg = B.NewPackage("Stg_Customer");
        var cmS = B.OleDb(pkg, "Source", B.ConnS);
        var cmW = B.OleDb(pkg, "Warehouse", B.ConnW);
        pkg.Variables.Add("RowsLoaded", false, "User", 0);
        pkg.Variables.Add("RowsRejected", false, "User", 0);

        var t1 = B.SqlTask(pkg, "Truncate staging tables", cmW, "TRUNCATE TABLE stg.Customer;\r\nTRUNCATE TABLE stg.CustomerReject;");
        var dft = (TaskHost)pkg.Executables.Add("STOCK:PipelineTask");
        dft.Name = "Load Customer";
        var pipe = (MainPipe)dft.InnerObject; B.CurPipe = pipe; B.Prefix = "Package\\" + dft.Name + "\\";

        var src = B.Add(pipe, "OLE DB Source", "Customer Source");
        B.Conn(src, cmS);
        src.Inst.SetComponentProperty("AccessMode", 2);
        src.Inst.SetComponentProperty("SqlCommand",
            "SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID, p.FirstName, p.LastName, e.EmailAddress\r\n" +
            "FROM Sales.Customer AS c\r\nJOIN Person.Person AS p ON c.PersonID = p.BusinessEntityID\r\n" +
            "LEFT JOIN Person.EmailAddress AS e ON e.BusinessEntityID = p.BusinessEntityID");
        B.Reinit(src);

        var der = B.Add(pipe, "Derived Column", "Derive Customer Columns");
        B.Link(pipe, src, der);
        B.Derived(der, "FullName", "UPPER(TRIM({LastName})) + \", \" + TRIM({FirstName})", RW.DataType.DT_WSTR, 110, 0, 0, 0);
        B.Derived(der, "CustomerType", "ISNULL({StoreID}) ? \"Individual\" : \"Store\"", RW.DataType.DT_WSTR, 10, 0, 0, 0);
        B.Derived(der, "EmailDomain", "ISNULL({EmailAddress}) ? \"(none)\" : LOWER(SUBSTRING({EmailAddress}, FINDSTRING({EmailAddress}, \"@\", 1) + 1, 50))", RW.DataType.DT_WSTR, 50, 0, 0, 0);
        B.Derived(der, "LoadDate", "(DT_DBDATE)@[$Package::LoadDate]", RW.DataType.DT_DBDATE, 0, 0, 0, 0);

        var spl = B.Add(pipe, "Conditional Split", "Split Missing Territory");
        B.Link(pipe, der, spl);
        B.UseCol(spl, "TerritoryID");
        var defOut = spl.Md.OutputCollection[0];
        var rejOut = spl.Inst.InsertOutput(DTSInsertPlacement.IP_BEFORE, defOut.ID);
        rejOut.Name = "Missing TerritoryID";
        rejOut.CustomPropertyCollection["Expression"].Value = "ISNULL(#{" + B.LineageRef(pipe, spl, "TerritoryID") + "})";
        rejOut.CustomPropertyCollection["FriendlyExpression"].Value = "ISNULL(TerritoryID)";
        rejOut.CustomPropertyCollection["EvaluationOrder"].Value = 0;
        defOut.Name = "Loaded";

        var rd = B.Add(pipe, "Derived Column", "Add Reject Reason");
        B.Link(pipe, rejOut, rd);
        B.Derived(rd, "RejectReason", "\"Missing TerritoryID\"", RW.DataType.DT_WSTR, 50, 0, 0, 0);
        var rc1 = B.Add(pipe, "Row Count", "Count Rejected");
        B.Link(pipe, rd, rc1);
        rc1.Inst.SetComponentProperty("VariableName", "User::RowsRejected");
        var dr = B.Add(pipe, "OLE DB Destination", "Insert CustomerReject");
        B.Link(pipe, rc1, dr);
        B.Conn(dr, cmW);
        dr.Inst.SetComponentProperty("AccessMode", 3);
        dr.Inst.SetComponentProperty("OpenRowset", "[stg].[CustomerReject]");
        B.Reinit(dr);
        B.MapDest(dr, "CustomerID", "RejectReason", "LoadDate");

        var rc2 = B.Add(pipe, "Row Count", "Count Loaded");
        B.Link(pipe, defOut, rc2);
        rc2.Inst.SetComponentProperty("VariableName", "User::RowsLoaded");
        var dl = B.Add(pipe, "OLE DB Destination", "Insert Customer");
        B.Link(pipe, rc2, dl);
        B.Conn(dl, cmW);
        dl.Inst.SetComponentProperty("AccessMode", 3);
        dl.Inst.SetComponentProperty("OpenRowset", "[stg].[Customer]");
        B.Reinit(dl);
        B.MapDest(dl, "CustomerID", "AccountNumber", "FullName", "CustomerType", "TerritoryID", "EmailDomain", "LoadDate");

        var t3 = B.SqlTask(pkg, "Log package run", cmW, "SELECT 1");
        t3.SetExpression("SqlStatementSource", B.LogExpr("Stg_Customer"));

        pkg.PrecedenceConstraints.Add(t1, dft);
        pkg.PrecedenceConstraints.Add(dft, t3);
        return pkg;
    }

    static Package P2()
    {
        var pkg = B.NewPackage("Export_TerritorySales");
        var cmS = B.OleDb(pkg, "Source", B.ConnS);
        var cmW = B.OleDb(pkg, "Warehouse", B.ConnW);
        pkg.Variables.Add("RowsLoaded", false, "User", 0);
        pkg.Variables.Add("RowsRejected", false, "User", 0);
        var vYm = pkg.Variables.Add("YearMonth", false, "User", "");
        vYm.EvaluateAsExpression = true;
        vYm.Expression = "(DT_WSTR, 4)YEAR(@[$Package::LoadDate]) + RIGHT(\"0\" + (DT_WSTR, 2)MONTH(@[$Package::LoadDate]), 2)";
        var vEf = pkg.Variables.Add("ExportFile", false, "User", "");
        vEf.EvaluateAsExpression = true;
        vEf.Expression = "@[$Package::ExportFolder] + \"\\\\TerritorySales_\" + @[User::YearMonth] + \".csv\"";
        var vQ = pkg.Variables.Add("SourceQuery", false, "User", "");
        vQ.EvaluateAsExpression = true;
        vQ.Expression = "\"SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE OrderDate >= '\" + @[User::YearMonth] + \"01' AND OrderDate < DATEADD(month, 1, '\" + @[User::YearMonth] + \"01')\"";

        // flat file connection manager
        var cmF = pkg.Connections.Add("FLATFILE");
        cmF.Name = "TerritorySales File";
        cmF.Properties["LocaleID"].SetValue(cmF, 1033);
        cmF.Properties["Format"].SetValue(cmF, "Delimited");
        cmF.Properties["ColumnNamesInFirstDataRow"].SetValue(cmF, true);
        cmF.Properties["RowDelimiter"].SetValue(cmF, "\r\n");
        cmF.Properties["TextQualifier"].SetValue(cmF, "");
        cmF.Properties["CodePage"].SetValue(cmF, 1252);
        cmF.Properties["Unicode"].SetValue(cmF, false);
        cmF.ConnectionString = Path.Combine(B.OutFolder, "TerritorySales_design.csv");
        var ff = (RW.IDTSConnectionManagerFlatFile100)cmF.InnerObject;
        string[] fnames = { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" };
        RW.DataType[] ftypes = { RW.DataType.DT_I4, RW.DataType.DT_WSTR, RW.DataType.DT_UI4, RW.DataType.DT_CY, RW.DataType.DT_NUMERIC, RW.DataType.DT_WSTR };
        for (int i = 0; i < fnames.Length; i++)
        {
            var fc = ff.Columns.Add();
            fc.ColumnType = "Delimited";
            fc.ColumnDelimiter = i == fnames.Length - 1 ? "\r\n" : ",";
            fc.DataType = ftypes[i];
            fc.ColumnWidth = 0;
            fc.MaximumWidth = ftypes[i] == RW.DataType.DT_WSTR ? 50 : 0;
            fc.DataPrecision = ftypes[i] == RW.DataType.DT_NUMERIC ? 18 : 0;
            fc.DataScale = ftypes[i] == RW.DataType.DT_NUMERIC ? 2 : 0;
            ((RW.IDTSName100)fc).Name = fnames[i];
        }
        cmF.SetExpression("ConnectionString", "@[User::ExportFile]");

        var dft = (TaskHost)pkg.Executables.Add("STOCK:PipelineTask");
        dft.Name = "Export Territory Sales";
        var pipe = (MainPipe)dft.InnerObject; B.CurPipe = pipe; B.Prefix = "Package\\" + dft.Name + "\\";

        var src = B.Add(pipe, "OLE DB Source", "Orders Source");
        B.Conn(src, cmS);
        src.Inst.SetComponentProperty("AccessMode", 3);
        src.Inst.SetComponentProperty("SqlCommandVariable", "User::SourceQuery");
        B.Reinit(src);

        var lk = B.Add(pipe, "Lookup", "Lookup Customer");
        B.Link(pipe, src, lk);
        B.Conn(lk, cmW);
        lk.Inst.SetComponentProperty("SqlCommand", "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer");
        lk.Inst.SetComponentProperty("ConnectionType", 0);
        lk.Inst.SetComponentProperty("CacheType", 0);
        lk.Inst.SetComponentProperty("NoMatchBehavior", 1);
        B.Reinit(lk);
        var lin = lk.Md.InputCollection[0];
        var icCust = B.UseCol(lk, "CustomerID");
        icCust.CustomPropertyCollection["JoinToReferenceColumn"].Value = "CustomerID";
        B.UseCol(lk, "SalesOrderID"); B.UseCol(lk, "TotalDue");
        IDTSOutput100 match = null, nomatch = null;
        foreach (IDTSOutput100 o in lk.Md.OutputCollection)
        {
            Console.WriteLine("lookup output: " + o.Name + " err=" + o.IsErrorOut);
            if (o.Name == "Lookup Match Output") match = o;
            if (o.Name == "Lookup No Match Output") nomatch = o;
        }
        foreach (var cn in new[] { "TerritoryID", "CustomerType" })
        {
            var oc = lk.Inst.InsertOutputColumnAt(match.ID, match.OutputColumnCollection.Count, cn, "");
            oc.CustomPropertyCollection["CopyFromReferenceColumn"].Value = cn;
            if (cn == "TerritoryID") oc.SetDataTypeProperties(RW.DataType.DT_I4, 0, 0, 0, 0); else oc.SetDataTypeProperties(RW.DataType.DT_WSTR, 10, 0, 0, 0);
        }
        B.Reinit(lk);   // refresh types

        var rcNo = B.Add(pipe, "Row Count", "Count Unmatched");
        B.Link(pipe, nomatch, rcNo);
        rcNo.Inst.SetComponentProperty("VariableName", "User::RowsRejected");

        var agg = B.Add(pipe, "Aggregate", "Aggregate By Territory");
        B.Link(pipe, match, agg);
        var ain = agg.Md.InputCollection[0]; var aout = agg.Md.OutputCollection[0];
        var inTerr = B.UseCol(agg, "TerritoryID"); var inType = B.UseCol(agg, "CustomerType"); var inDue = B.UseCol(agg, "TotalDue"); var inOrd = B.UseCol(agg, "SalesOrderID");
        Action<string, string, IDTSInputColumn100, int, RW.DataType, int> addAgg = (nm, _, ic, aggType, dt, len) =>
        {
            var oc = agg.Inst.InsertOutputColumnAt(aout.ID, aout.OutputColumnCollection.Count, nm, "");
            oc.CustomPropertyCollection["AggregationType"].Value = aggType;
            oc.CustomPropertyCollection["AggregationColumnId"].Value = ic == null ? 0 : ic.LineageID;
            oc.CustomPropertyCollection["IsBig"].Value = 0;
            if (ic != null && aggType != 1 && aggType != 2) oc.SetDataTypeProperties(ic.DataType, ic.Length, ic.Precision, ic.Scale, ic.CodePage);
            else oc.SetDataTypeProperties(dt, len, 0, 0, 0);
        };
        addAgg("TerritoryID", "", inTerr, 0, RW.DataType.DT_I4, 0);
        addAgg("CustomerType", "", inType, 0, RW.DataType.DT_WSTR, 10);
        addAgg("OrderCount", "", inOrd, 1, RW.DataType.DT_UI4, 0);
        addAgg("TotalDue", "", inDue, 4, RW.DataType.DT_CY, 0);

        foreach (IDTSOutputColumn100 oc in aout.OutputColumnCollection) Console.WriteLine("agg out " + oc.Name + " " + oc.DataType + " len=" + oc.Length);
        var dc = B.Add(pipe, "Derived Column", "Derive Average And Band");
        B.Link(pipe, agg, dc);
        B.Derived(dc, "AvgOrderValue", "(DT_NUMERIC, 18, 2)ROUND((DT_R8){TotalDue} / (DT_R8){OrderCount}, 2)", RW.DataType.DT_NUMERIC, 0, 18, 2, 0);
        B.Derived(dc, "SalesBand", "{TotalDue} >= 50000 ? \"High\" : \"Normal\"", RW.DataType.DT_WSTR, 10, 0, 0, 0);

        var sort = B.Add(pipe, "Sort", "Sort By Territory And Type");
        B.Link(pipe, dc, sort);
        var sIn = sort.Md.InputCollection[0];
        int pos = 1;
        foreach (var nm in new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" })
        {
            var ic = B.UseCol(sort, nm);
            if (nm == "TerritoryID") ic.CustomPropertyCollection["NewSortKeyPosition"].Value = 1;
            else if (nm == "CustomerType") ic.CustomPropertyCollection["NewSortKeyPosition"].Value = 2;
            pos++;
        }

        {
            var so = sort.Md.OutputCollection[0];
            so.IsSorted = true;
            foreach (IDTSOutputColumn100 oc in so.OutputColumnCollection)
            {
                if (oc.Name == "TerritoryID") oc.SortKeyPosition = 1;
                else if (oc.Name == "CustomerType") oc.SortKeyPosition = 2;
            }
        }
        var rcL = B.Add(pipe, "Row Count", "Count Exported");
        B.Link(pipe, sort, rcL);
        rcL.Inst.SetComponentProperty("VariableName", "User::RowsLoaded");

        var fd = B.Add(pipe, "Flat File Destination", "TerritorySales CSV");
        B.Link(pipe, rcL, fd);
        B.Conn(fd, cmF);
        fd.Inst.SetComponentProperty("Overwrite", true);
        fd.Inst.SetComponentProperty("Header", "");
        B.Reinit(fd);
        B.MapDest(fd, "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand");

        var tl = B.SqlTask(pkg, "Log package run", cmW, "SELECT 1");
        tl.SetExpression("SqlStatementSource", B.LogExpr("Export_TerritorySales"));
        pkg.PrecedenceConstraints.Add(dft, tl);
        return pkg;
    }
}























