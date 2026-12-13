// SsisKit.cs - thin, composable helpers over the SSIS 17 managed object model (ManagedDTS v17).
// Not a pattern generator: you still write the package logic, but each component is 1-3 lines.
// Compile together with your Build.cs via scripts/build.ps1.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using Microsoft.SqlServer.Dts.Runtime;
using Microsoft.SqlServer.Dts.Pipeline.Wrapper;
using Wrap = Microsoft.SqlServer.Dts.Runtime.Wrapper;

/// <summary>A data type spec such as "wstr(50)", "str(10)", "str(10,65001)", "i4", "i8", "ui8", "cy",
/// "numeric(18,2)", "dbdate", "dbtimestamp", "dbtimestamp2(7)", "bool", "r8", "guid".</summary>
public struct SsisType
{
    public Wrap.DataType Type; public int Length, Precision, Scale, CodePage;

    static readonly Dictionary<string, Wrap.DataType> Names = new Dictionary<string, Wrap.DataType>(StringComparer.OrdinalIgnoreCase)
    {
        {"wstr", Wrap.DataType.DT_WSTR}, {"str", Wrap.DataType.DT_STR}, {"ntext", Wrap.DataType.DT_NTEXT}, {"text", Wrap.DataType.DT_TEXT},
        {"i1", Wrap.DataType.DT_I1}, {"i2", Wrap.DataType.DT_I2}, {"i4", Wrap.DataType.DT_I4}, {"i8", Wrap.DataType.DT_I8},
        {"ui1", Wrap.DataType.DT_UI1}, {"ui2", Wrap.DataType.DT_UI2}, {"ui4", Wrap.DataType.DT_UI4}, {"ui8", Wrap.DataType.DT_UI8},
        {"r4", Wrap.DataType.DT_R4}, {"r8", Wrap.DataType.DT_R8}, {"cy", Wrap.DataType.DT_CY}, {"bool", Wrap.DataType.DT_BOOL},
        {"numeric", Wrap.DataType.DT_NUMERIC}, {"decimal", Wrap.DataType.DT_DECIMAL}, {"guid", Wrap.DataType.DT_GUID},
        {"date", Wrap.DataType.DT_DATE}, {"dbdate", Wrap.DataType.DT_DBDATE}, {"dbtime", Wrap.DataType.DT_DBTIME},
        {"dbtime2", Wrap.DataType.DT_DBTIME2}, {"dbtimestamp", Wrap.DataType.DT_DBTIMESTAMP},
        {"dbtimestamp2", Wrap.DataType.DT_DBTIMESTAMP2}, {"dbtimestampoffset", Wrap.DataType.DT_DBTIMESTAMPOFFSET},
        {"bytes", Wrap.DataType.DT_BYTES}, {"image", Wrap.DataType.DT_IMAGE},
    };

    public static SsisType Parse(string spec)
    {
        var m = Regex.Match(spec.Trim(), @"^(\w+)\s*(?:\(\s*(\d+)\s*(?:,\s*(\d+)\s*)?\))?$");
        if (!m.Success || !Names.ContainsKey(m.Groups[1].Value))
            throw new ArgumentException("Unknown SSIS type spec '" + spec + "'. Use one of: " + string.Join(" ", Names.Keys) +
                                        ", with a length/precision where needed, e.g. wstr(50), str(10), numeric(18,2), dbtimestamp2(7)" +
                                        (spec == "replace" ? "" : ". To overwrite an existing column in a Derived Column use the type \"replace\"."));
        var t = new SsisType { Type = Names[m.Groups[1].Value] };
        int a = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0, b = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0;
        switch (t.Type)
        {
            case Wrap.DataType.DT_WSTR: case Wrap.DataType.DT_BYTES: t.Length = a; break;
            case Wrap.DataType.DT_STR: t.Length = a; t.CodePage = b == 0 ? 1252 : b; break;
            case Wrap.DataType.DT_TEXT: t.CodePage = a == 0 ? 1252 : a; break;
            case Wrap.DataType.DT_NUMERIC: t.Precision = a == 0 ? 18 : a; t.Scale = b; break;
            case Wrap.DataType.DT_DECIMAL: case Wrap.DataType.DT_DBTIME2: case Wrap.DataType.DT_DBTIMESTAMP2:
            case Wrap.DataType.DT_DBTIMESTAMPOFFSET: t.Scale = a; break;
        }
        return t;
    }
    public override string ToString() { return Type + "(" + Length + "," + Precision + "," + Scale + "," + CodePage + ")"; }
}

/// <summary>One column for Derived Column / Data Conversion: name, type spec, expression or source column.</summary>
public class Col
{
    public string Name, Type, Expr;
    public Col(string name, string type, string expr) { Name = name; Type = type; Expr = expr; }
}

/// <summary>An Aggregate output column. Use the static factories.</summary>
public class Agg
{
    // SSIS AggregationType values (verified): 0 GroupBy, 1 Count, 2 CountAll, 3 CountDistinct, 4 Sum, 5 Avg, 6 Min, 7 Max.
    // Output types SSIS requires: Count/CountAll -> DT_UI8, CountDistinct -> DT_UI4 (the kit sets these).
    public string Input, Output; public int Kind;
    public static Agg GroupBy(string col) { return new Agg { Input = col, Output = col, Kind = 0 }; }
    public static Agg Count(string col, string output) { return new Agg { Input = col, Output = output, Kind = 1 }; }
    public static Agg CountAll(string output) { return new Agg { Input = null, Output = output, Kind = 2 }; }
    public static Agg CountDistinct(string col, string output) { return new Agg { Input = col, Output = output, Kind = 3 }; }
    public static Agg Sum(string col, string output = null) { return new Agg { Input = col, Output = output ?? col, Kind = 4 }; }
    public static Agg Avg(string col, string output = null) { return new Agg { Input = col, Output = output ?? col, Kind = 5 }; }
    public static Agg Min(string col, string output = null) { return new Agg { Input = col, Output = output ?? col, Kind = 6 }; }
    public static Agg Max(string col, string output = null) { return new Agg { Input = col, Output = output ?? col, Kind = 7 }; }
}

/// <summary>File System Task operations (values = SSIS DTSFileSystemOperation).</summary>
public enum FileOp { CopyFile = 0, MoveFile = 1, DeleteFile = 2, RenameFile = 3, CreateFolder = 5, CopyFolder = 6, MoveFolder = 7, DeleteFolder = 8, DeleteFolderContent = 9 }

/// <summary>A data-flow component: metadata + design-time wrapper.</summary>
public class Comp
{
    public IDTSComponentMetaData100 Meta;
    public CManagedComponentWrapper W;
    public IDTSInput100 In { get { return Meta.InputCollection[0]; } }
    public IDTSOutput100 Out() { foreach (IDTSOutput100 o in Meta.OutputCollection) if (!o.IsErrorOut) return o; throw new Exception(Meta.Name + ": no output"); }
    public IDTSOutput100 Out(string name)
    {
        foreach (IDTSOutput100 o in Meta.OutputCollection) if (o.Name == name) return o;
        throw new Exception(Meta.Name + ": no output named '" + name + "'. Outputs: " +
            string.Join(", ", Meta.OutputCollection.Cast<IDTSOutput100>().Select(o => o.Name)));
    }
    public IDTSOutput100 ErrorOut { get { foreach (IDTSOutput100 o in Meta.OutputCollection) if (o.IsErrorOut) return o; throw new Exception(Meta.Name + ": no error output"); } }
    // Lookup outputs
    public IDTSOutput100 Match { get { return Out("Lookup Match Output"); } }
    public IDTSOutput100 NoMatch { get { return Out("Lookup No Match Output"); } }
}

/// <summary>A Data Flow task. All component helpers take the upstream output and connect it.</summary>
public class Flow
{
    public MainPipe Pipe; public TaskHost Task; public Package Package;

    public Comp Add(string classId, string name)
    {
        var m = Pipe.ComponentMetaDataCollection.New();
        m.ComponentClassID = classId;
        var w = m.Instantiate();
        w.ProvideComponentProperties();   // resets Name, so set it afterwards
        m.Name = Ssis.SafeName(name);
        return new Comp { Meta = m, W = w };
    }

    public void Connect(IDTSOutput100 from, Comp to) { Connect(from, to, to.In); }

    /// <summary>An existing component of this data flow, by name (for a flow opened with p.OpenFlow).</summary>
    public Comp Get(string name)
    {
        foreach (IDTSComponentMetaData100 m in Pipe.ComponentMetaDataCollection)
            if (string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)) return new Comp { Meta = m, W = m.Instantiate() };
        throw new Exception(Task.Name + ": no component '" + name + "'. Components: " +
                            string.Join(", ", Pipe.ComponentMetaDataCollection.Cast<IDTSComponentMetaData100>().Select(m => m.Name)));
    }

    /// <summary>Removes the path from `from` to `to`, so you can insert components between them: f.Unlink(a, b);
    /// var x = f.Derived("DER New", a.Out(), ...); f.Connect(x.Out(), b). b keeps its other settings; columns it used from a
    /// must still arrive (with the same names) or it fails validation.</summary>
    public void Unlink(Comp from, Comp to)
    {
        var path = Pipe.PathCollection.Cast<IDTSPath100>().FirstOrDefault(x =>
            OwnerMeta(x.StartPoint.ID)?.ID == from.Meta.ID && OwnerMeta(x.EndPoint.ID)?.ID == to.Meta.ID)
            ?? throw new Exception("no path from " + from.Meta.Name + " to " + to.Meta.Name);
        Pipe.PathCollection.RemoveObjectByID(path.ID);
    }

    /// <summary>Maps an upstream column to a destination column (default: the same name) on an existing destination,
    /// e.g. after adding a column upstream of it. Destinations made with the kit map by name already.</summary>
    public void MapColumn(Comp dest, string column, string destColumn = null)
    {
        var ext = dest.In.ExternalMetadataColumnCollection.Cast<IDTSExternalMetadataColumn100>()
                      .FirstOrDefault(x => string.Equals(x.Name, destColumn ?? column, StringComparison.OrdinalIgnoreCase))
                  ?? throw new Exception(dest.Meta.Name + ": no destination column " + (destColumn ?? column) + ". Columns: " +
                         string.Join(", ", dest.In.ExternalMetadataColumnCollection.Cast<IDTSExternalMetadataColumn100>().Select(x => x.Name)));
        var ic = Use(dest, column);
        dest.W.MapInputColumn(dest.In.ID, ic.ID, ext.ID);
    }

    /// <summary>Unpivot: turns the listed columns of each row into rows. valueColumn gets each listed column's value, keyColumn
    /// (wstr) the column's key value: "Col" (key = the column name) or "Col=Key". All listed columns must have the same type.
    /// Every other upstream column is passed through unchanged. NULL values still produce a row - drop them with f.Split.</summary>
    public Comp Unpivot(string name, IDTSOutput100 from, string valueColumn, string keyColumn, params string[] columns)
    {
        if (columns == null || columns.Length == 0) throw new ArgumentException(name + ": list the columns to unpivot");
        var up = Add("Microsoft.Unpivot", name); Connect(from, up);
        var specs = columns.Select(c => { var p = c.Split('='); return (Col: p[0].Trim(), Key: p.Length > 1 ? p[1].Trim() : p[0].Trim()); }).ToList();
        var virt = up.In.GetVirtualInput().VirtualInputColumnCollection.Cast<IDTSVirtualInputColumn100>()
                     .Select(v => new { v.Name, v.DataType, v.Length, v.Precision, v.Scale }).ToList();   // read before changing usage
        foreach (var sp in specs)
            if (!virt.Any(v => string.Equals(v.Name, sp.Col, StringComparison.OrdinalIgnoreCase)))
                throw new Exception(name + ": no upstream column '" + sp.Col + "'. Upstream: " + string.Join(", ", virt.Select(v => v.Name)));
        var types = virt.Where(v => specs.Any(sp => string.Equals(sp.Col, v.Name, StringComparison.OrdinalIgnoreCase)))
                        .Select(v => v.DataType + "(" + v.Length + "," + v.Precision + "," + v.Scale + ")").Distinct().ToList();
        if (types.Count > 1) throw new Exception(name + ": the unpivoted columns have different types (" + string.Join(", ", types) +
                                                  ") - convert them to one type first (in the source SQL or with f.Derived)");
        var o = up.Out();
        var val = up.W.InsertOutputColumnAt(o.ID, 0, valueColumn, "");   // its type comes from the mapped inputs: do not set it
        var key = up.W.InsertOutputColumnAt(o.ID, 1, keyColumn, "");
        up.W.SetOutputColumnProperty(o.ID, key.ID, "PivotKey", true);
        foreach (var v in virt.Where(v => !specs.Any(sp => string.Equals(sp.Col, v.Name, StringComparison.OrdinalIgnoreCase))))
        {
            var oc = up.W.InsertOutputColumnAt(o.ID, o.OutputColumnCollection.Count, v.Name, "");   // pass-through columns need their own output
            var ic = Use(up, v.Name);
            up.W.SetInputColumnProperty(up.In.ID, ic.ID, "DestinationColumn", oc.LineageID);
        }
        foreach (var sp in specs)
        {
            var ic = Use(up, sp.Col);
            up.W.SetInputColumnProperty(up.In.ID, ic.ID, "DestinationColumn", val.LineageID);
            up.W.SetInputColumnProperty(up.In.ID, ic.ID, "PivotKeyValue", sp.Key);
        }
        up.W.SetOutputColumnDataTypeProperties(o.ID, key.ID, Wrap.DataType.DT_WSTR, Math.Max(1, specs.Max(sp => sp.Key.Length)), 0, 0, 0);
        return up;
    }

    /// <summary>Name of the component that owns an output or input (the COM objects' own Component property can be null).</summary>
    IDTSComponentMetaData100 OwnerMeta(int outputOrInputId)
    {
        foreach (IDTSComponentMetaData100 m in Pipe.ComponentMetaDataCollection)
        {
            foreach (IDTSOutput100 o in m.OutputCollection) if (o.ID == outputOrInputId) return m;
            foreach (IDTSInput100 i in m.InputCollection) if (i.ID == outputOrInputId) return m;
        }
        return null;
    }

    string Owner(int outputOrInputId)
    {
        foreach (IDTSComponentMetaData100 m in Pipe.ComponentMetaDataCollection)
        {
            foreach (IDTSOutput100 o in m.OutputCollection) if (o.ID == outputOrInputId) return m.Name;
            foreach (IDTSInput100 i in m.InputCollection) if (i.ID == outputOrInputId) return m.Name;
        }
        return "?";
    }

    /// <summary>Connects an output to a specific input. One output feeds exactly one input - checked here with a clear message,
    /// because SSIS's own error for it is cryptic.</summary>
    public void Connect(IDTSOutput100 from, Comp to, IDTSInput100 input)
    {
        foreach (IDTSPath100 p in Pipe.PathCollection)
            if (p.StartPoint.ID == from.ID)
            {
                string feeds = Owner(p.EndPoint.ID);
                // the helper already created `to`; remove it so a caught error leaves a valid data flow
                if (to.Meta.InputCollection.Cast<IDTSInput100>().All(i => !i.IsAttached)) Pipe.ComponentMetaDataCollection.RemoveObjectByID(to.Meta.ID);
                throw new InvalidOperationException(Owner(from.ID) + ": output '" + from.Name + "' already feeds '" + feeds +
                    "'. One output can feed only one component: to send the same rows to several places use f.Multicast(...) and f.NewOutput(mc); " +
                    "for Conditional Split / Lookup use their other outputs (sp.Out(\"Name\"), lk.NoMatch).");
            }
        if (input.IsAttached)
            throw new InvalidOperationException(to.Meta.Name + ": input '" + input.Name + "' is already connected. To combine several streams use f.UnionAll(...) or f.MergeJoin(...).");
        Pipe.PathCollection.New().AttachPathAndPropagateNotifications(from, input);
    }

    static void SetConn(Comp c, ConnectionManager cm)
    {
        c.Meta.RuntimeConnectionCollection[0].ConnectionManager = DtsConvert.GetExtendedInterface(cm);
        c.Meta.RuntimeConnectionCollection[0].ConnectionManagerID = cm.ID;
    }

    public static void Reinit(Comp c)
    {
        try { c.W.AcquireConnections(null); c.W.ReinitializeMetaData(); }
        catch (Exception e)
        {
            throw new Exception(c.Meta.Name + ": could not read metadata from the database (" + e.Message + "). The generator reads table and query " +
                "metadata while it builds, so the table/view must already exist and the SQL must be valid against the connection's database. " +
                "Tables the package itself creates must be created before the build (run the DDL once with sqlcmd / sql_query).", e);
        }
        finally { c.W.ReleaseConnections(); }
    }

    /// <summary>Marks an upstream column as an input (read-only) of component c.</summary>
    public IDTSInputColumn100 Use(Comp c, string col, DTSUsageType usage = DTSUsageType.UT_READONLY)
    {
        var vin = c.In.GetVirtualInput();
        foreach (IDTSVirtualInputColumn100 v in vin.VirtualInputColumnCollection)
            if (string.Equals(v.Name, col, StringComparison.OrdinalIgnoreCase))
                return c.W.SetUsageType(c.In.ID, vin, v.LineageID, usage);
        throw new Exception(c.Meta.Name + ": no upstream column '" + col + "'. Upstream: " + Upstream(c));
    }

    static string Upstream(Comp c)
    {
        return string.Join(", ", c.In.GetVirtualInput().VirtualInputColumnCollection.Cast<IDTSVirtualInputColumn100>().Select(v => v.Name));
    }

    /// <summary>Adds every upstream column that the expression mentions by name as a read-only input.</summary>
    void UseReferenced(Comp c, string expr)
    {
        var used = new HashSet<string>(c.In.InputColumnCollection.Cast<IDTSInputColumn100>().Select(i => i.Name), StringComparer.OrdinalIgnoreCase);
        // strip string literals and variable references before scanning for column names
        var scan = Regex.Replace(expr, "\"(?:[^\"\\\\]|\\\\.)*\"", " ");
        scan = Regex.Replace(scan, @"@\[[^\]]*\]", " ");
        // materialise names first: SetUsageType invalidates the virtual-input COM objects
        var names = c.In.GetVirtualInput().VirtualInputColumnCollection.Cast<IDTSVirtualInputColumn100>().Select(v => v.Name).ToList();
        foreach (var n in names)
            if (!used.Contains(n) && Regex.IsMatch(scan, @"(?<![\w\]])\[?" + Regex.Escape(n) + @"\]?(?![\w(])", RegexOptions.IgnoreCase))
            { Use(c, n); used.Add(n); }
    }

    // ------------------------------------------------------------------ sources
    /// <summary>OLE DB Source from a SQL command.</summary>
    public Comp Source(string name, ConnectionManager cm, string sql)
    {
        var s = Add("Microsoft.OLEDBSource", name); SetConn(s, cm);
        s.W.SetComponentProperty("AccessMode", 2); s.W.SetComponentProperty("SqlCommand", sql);
        Reinit(s); return s;
    }
    /// <summary>OLE DB Source whose SQL comes from a String variable (e.g. an expression variable "User::SourceQuery").
    /// The variable's design-time value must be a valid query so the metadata can be read.</summary>
    public Comp SourceFromVariable(string name, ConnectionManager cm, string variable)
    {
        var s = Add("Microsoft.OLEDBSource", name); SetConn(s, cm);
        s.W.SetComponentProperty("AccessMode", 3); s.W.SetComponentProperty("SqlCommandVariable", variable);
        Reinit(s); return s;
    }
    /// <summary>OLE DB Source with a "?" parameterised query; params map in order, e.g. "$Project::RunDate".</summary>
    public Comp SourceWithParams(string name, ConnectionManager cm, string sql, params string[] variables)
    {
        var s = Add("Microsoft.OLEDBSource", name); SetConn(s, cm);
        s.W.SetComponentProperty("AccessMode", 2); s.W.SetComponentProperty("SqlCommand", sql);
        var parts = new List<string>();
        for (int i = 0; i < variables.Length; i++)
        {
            var v = Package.Variables[variables[i]];
            parts.Add("\"Parameter" + i + ":Input\"," + v.ID + ";");   // v.ID already has braces
        }
        s.W.SetComponentProperty("ParameterMapping", string.Join("", parts));
        Reinit(s); return s;
    }

    /// <summary>Class ID of a built-in Microsoft component, looked up in the SSIS version being built (the ADO.NET and ODBC
    /// components' IDs contain that version). Third-party components with similar names are skipped.</summary>
    static readonly Dictionary<string, string> BuiltInIds = new Dictionary<string, string>();
    /// creationNameParts: alternatives, e.g. SSIS 2016 registers the ODBC adapters as AttunitySSISODBCSrc.6 / AttunitySSISODBCDst.6.
    static string BuiltIn(string displayName, params string[] creationNameParts)
    {
        lock (BuiltInIds)
        {
            if (BuiltInIds.TryGetValue(displayName, out var id)) return id;
            foreach (PipelineComponentInfo ci in new Application().PipelineComponentInfos)
                foreach (var part in creationNameParts)
                    if (ci.CreationName.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0 &&
                        (ci.CreationName.StartsWith("Microsoft.") || ci.CreationName.StartsWith("DTSAdapter.") || ci.CreationName.StartsWith("AttunitySSISODBC")))
                        return BuiltInIds[displayName] = ci.CreationName;
            throw new Exception(displayName + " is not installed with this SSIS version (scripts\\doctor.ps1 lists the installed versions)");
        }
    }

    /// <summary>Flat File Source plus its connection manager. columns = the file's columns in order, as "Name:type"
    /// ("CustomerID:i4", "Name:str(50)", "Amount:numeric(18,2)", "OrderDate:dbdate"; see SsisType). Delimited, header row,
    /// fields optionally quoted with textQualifier, LocaleID 1033 (numbers with '.', dates yyyy-MM-dd), empty fields -> NULL.
    /// codePage: 1252 (default), 65001 = UTF-8, 1200 = UTF-16 (only then may columns be wstr). In a non-Unicode file text
    /// columns are str(n); for an nvarchar destination read "NameRaw:str(n)" and derive Name as wstr(n) (names are yours:
    /// the header row is skipped, not matched).
    /// pathExpression (e.g. "@[User::CurrentFile]" inside a Foreach loop) sets the file at run time; then the file need not
    /// exist at build time (validation of the connection and the data flow is delayed). Otherwise initialPath must exist.
    /// rowDelimiter: "\r\n" (Windows, default) or "\n" (Unix files) - a wrong one reads a header-only file and loads zero rows
    /// without an error, so check the row count after a run. The connection manager is p.Connections[connName].
    /// localeId: how numbers and dates in the file are parsed - 1033 (en-US: 1234.5, M/d/yyyy or yyyy-MM-dd); for decimal commas and
    /// dd.MM.yyyy dates use the file's locale, e.g. 1031 (de-DE), 1036 (fr-FR), 1049 (ru-RU).</summary>
    public Comp FlatFileSource(string name, string connName, string initialPath, string[] columns, string delimiter = ",", bool header = true,
                               string textQualifier = "\"", int codePage = 1252, string pathExpression = null, bool emptyAsNull = true,
                               string rowDelimiter = "\r\n", int localeId = 1033)
    {
        if (columns == null || columns.Length == 0) throw new ArgumentException(name + ": list the file's columns as \"Name:type\", e.g. \"CustomerID:i4\", \"Name:str(50)\"");
        if (string.IsNullOrEmpty(rowDelimiter)) throw new ArgumentException(name + ": rowDelimiter must be \"\\r\\n\" or \"\\n\"");
        bool unicode = codePage == 1200;
        var ff = Package.Connections.Add("FLATFILE");
        ff.Name = connName;
        ff.ConnectionString = initialPath;
        ff.Properties["Format"].SetValue(ff, "Delimited");
        ff.Properties["ColumnNamesInFirstDataRow"].SetValue(ff, header);
        ff.Properties["Unicode"].SetValue(ff, unicode);
        if (!unicode) ff.Properties["CodePage"].SetValue(ff, codePage);
        ff.Properties["LocaleID"].SetValue(ff, localeId);
        ff.Properties["HeaderRowDelimiter"].SetValue(ff, rowDelimiter);
        ff.Properties["RowDelimiter"].SetValue(ff, rowDelimiter);
        ff.Properties["TextQualifier"].SetValue(ff, string.IsNullOrEmpty(textQualifier) ? "<none>" : textQualifier);
        var ffi = (Wrap.IDTSConnectionManagerFlatFile100)ff.InnerObject;
        for (int i = 0; i < columns.Length; i++)
        {
            int colon = columns[i].IndexOf(':');
            if (colon < 1) throw new ArgumentException(name + ": column '" + columns[i] + "' must be \"Name:type\", e.g. \"Amount:numeric(18,2)\"");
            string colName = columns[i].Substring(0, colon).Trim();
            var t = SsisType.Parse(columns[i].Substring(colon + 1));
            if (t.Type == Wrap.DataType.DT_WSTR && !unicode)
                throw new ArgumentException(name + ": " + colName + " is wstr but the file is not Unicode (codePage " + codePage + "). Read it under another name, \"" +
                    colName + "Raw:str(" + t.Length + ")\" (file column names are yours; the header row is skipped), then f.Derived(..., new Col(\"" + colName +
                    "\", \"wstr(" + t.Length + ")\", \"(DT_WSTR," + t.Length + ")" + colName + "Raw\")) so the destination maps " + colName + " by name.");
            bool text = t.Type == Wrap.DataType.DT_STR || t.Type == Wrap.DataType.DT_WSTR;
            var c = ffi.Columns.Add();
            c.ColumnType = "Delimited";
            c.ColumnDelimiter = i == columns.Length - 1 ? rowDelimiter : delimiter;
            c.TextQualified = text && !string.IsNullOrEmpty(textQualifier);
            c.DataType = t.Type;
            c.ColumnWidth = 0;
            c.MaximumWidth = text || t.Type == Wrap.DataType.DT_BYTES ? t.Length : 0;
            c.DataPrecision = t.Precision;
            c.DataScale = t.Scale;   // text columns take the connection's code page
            ((Wrap.IDTSName100)c).Name = colName;
        }
        if (pathExpression != null)
        {
            ff.SetExpression("ConnectionString", pathExpression);
            ff.DelayValidation = true; Task.DelayValidation = true;   // the file exists only at run time
        }
        var s = Add("Microsoft.FlatFileSource", name);
        s.Meta.RuntimeConnectionCollection[0].ConnectionManager = DtsConvert.GetExtendedInterface(ff);
        s.Meta.RuntimeConnectionCollection[0].ConnectionManagerID = ff.ID;
        s.W.SetComponentProperty("RetainNulls", emptyAsNull);
        try { s.W.AcquireConnections(null); } catch { }   // metadata comes from the connection's column list, not the file
        try { s.W.ReinitializeMetaData(); } finally { try { s.W.ReleaseConnections(); } catch { } }
        return s;
    }

    /// <summary>ADO.NET Source from a SQL command (connection from proj.AdoNet(...)).</summary>
    public Comp AdoNetSource(string name, ConnectionManager cm, string sql)
    {
        var s = Add(BuiltIn("ADO NET Source", "DataReaderSourceAdapter"), name); SetConn(s, cm);
        s.W.SetComponentProperty("AccessMode", 2); s.W.SetComponentProperty("SqlCommand", sql);
        Reinit(s); return s;
    }

    /// <summary>ODBC Source from a SQL command (connection from proj.Odbc(...)). Batch fetch. By default varchar comes out as
    /// str with code page 1252 (characters outside it change, e.g. Cyrillic in a non-Latin collation), nvarchar as wstr.
    /// unicode: true exposes char columns as wstr, which keeps every character (convert to str for varchar destinations).</summary>
    public Comp OdbcSource(string name, ConnectionManager cm, string sql, bool unicode = false)
    {
        var s = Add(BuiltIn("ODBC Source", "ODBCSource", "ODBCSrc"), name); SetConn(s, cm);
        s.W.SetComponentProperty("AccessMode", 1); s.W.SetComponentProperty("SqlCommand", sql);   // 0 table, 1 SQL command
        s.W.SetComponentProperty("ExposeCharColumnsAsUnicode", unicode);
        Reinit(s); return s;
    }

    // ------------------------------------------------------------------ transforms
    /// <summary>Derived Column. Expressions use column names; referenced columns are wired automatically.
    /// To replace an existing column use type "replace", e.g. new Col("LastName", "replace", "TRIM(LastName)").</summary>
    public Comp Derived(string name, IDTSOutput100 from, params Col[] cols)
    {
        var dc = Add("Microsoft.DerivedColumn", name); Connect(from, dc);
        var o = dc.Out();
        foreach (var c in cols)
        {
            UseReferenced(dc, c.Expr);
            if (c.Type == "replace")
            {
                IDTSInputColumn100 ic = dc.In.InputColumnCollection.Cast<IDTSInputColumn100>().FirstOrDefault(i => string.Equals(i.Name, c.Name, StringComparison.OrdinalIgnoreCase))
                                        ?? Use(dc, c.Name);
                dc.W.SetUsageType(dc.In.ID, dc.In.GetVirtualInput(), ic.LineageID, DTSUsageType.UT_READWRITE);
                ic = dc.In.InputColumnCollection.Cast<IDTSInputColumn100>().First(i => i.LineageID == ic.LineageID);
                ic.CustomPropertyCollection["Expression"].Value = c.Expr;
                ic.CustomPropertyCollection["FriendlyExpression"].Value = c.Expr;
                continue;
            }
            var t = SsisType.Parse(c.Type);
            var col = dc.W.InsertOutputColumnAt(o.ID, o.OutputColumnCollection.Count, c.Name, "");
            col.SetDataTypeProperties(t.Type, t.Length, t.Precision, t.Scale, t.CodePage);
            col.CustomPropertyCollection["Expression"].Value = c.Expr;
            col.CustomPropertyCollection["FriendlyExpression"].Value = c.Expr;
            col.ErrorRowDisposition = DTSRowDisposition.RD_FailComponent;
            col.TruncationRowDisposition = DTSRowDisposition.RD_FailComponent;
        }
        return dc;
    }

    /// <summary>Conditional Split. cases: pairs of (outputName, expression), evaluated in order.
    /// Rows matching none go to the default output named defaultName.</summary>
    public Comp Split(string name, IDTSOutput100 from, string defaultName, params string[] cases)
    {
        if (cases.Length % 2 != 0) throw new ArgumentException("Split cases must be (name, expression) pairs");
        var cs = Add("Microsoft.ConditionalSplit", name); Connect(from, cs);
        var def = cs.Out(); def.Name = defaultName;
        for (int i = 0; i < cases.Length; i += 2)
        {
            UseReferenced(cs, cases[i + 1]);
            var o = cs.W.InsertOutput(DTSInsertPlacement.IP_BEFORE, def.ID);
            o.Name = cases[i]; o.IsErrorOut = false;
            cs.W.SetOutputProperty(o.ID, "Expression", cases[i + 1]);
            cs.W.SetOutputProperty(o.ID, "FriendlyExpression", cases[i + 1]);
            cs.W.SetOutputProperty(o.ID, "EvaluationOrder", i / 2);
        }
        return cs;
    }

    /// <summary>Row Count into an Int32/Int64 variable, e.g. "User::RowsOut".</summary>
    public Comp RowCount(string name, IDTSOutput100 from, string variable)
    {
        var rc = Add("Microsoft.RowCount", name); Connect(from, rc);
        rc.W.SetComponentProperty("VariableName", variable);
        return rc;
    }

    /// <summary>Multicast. Call NewOutput(mc) for each extra branch you need (it starts with one output).</summary>
    public Comp Multicast(string name, IDTSOutput100 from)
    {
        var mc = Add("Microsoft.Multicast", name); Connect(from, mc); return mc;
    }
    /// <summary>Returns an unattached Multicast output, creating one if all are attached.</summary>
    public IDTSOutput100 NewOutput(Comp mc)
    {
        var attached = new HashSet<int>(Pipe.PathCollection.Cast<IDTSPath100>().Select(p => p.StartPoint.ID));
        foreach (IDTSOutput100 o in mc.Meta.OutputCollection) if (!attached.Contains(o.ID)) return o;
        var last = mc.Meta.OutputCollection[mc.Meta.OutputCollection.Count - 1];
        return mc.W.InsertOutput(DTSInsertPlacement.IP_AFTER, last.ID);
    }

    /// <summary>Data Conversion. Each Col: (newName, typeSpec, sourceColumn).</summary>
    public Comp Convert(string name, IDTSOutput100 from, params Col[] cols)
    {
        var cv = Add("Microsoft.DataConvert", name); Connect(from, cv);
        var o = cv.Out();
        foreach (var c in cols)
        {
            var ic = Use(cv, c.Expr);
            var t = SsisType.Parse(c.Type);
            var oc = cv.W.InsertOutputColumnAt(o.ID, o.OutputColumnCollection.Count, c.Name, "");
            oc.SetDataTypeProperties(t.Type, t.Length, t.Precision, t.Scale, t.CodePage);
            oc.CustomPropertyCollection["SourceInputColumnLineageID"].Value = ic.LineageID;
            oc.ErrorRowDisposition = DTSRowDisposition.RD_FailComponent;
            oc.TruncationRowDisposition = DTSRowDisposition.RD_FailComponent;
        }
        return cv;
    }

    /// <summary>Lookup (full cache, OLE DB). joins: "InputCol" or "InputCol=RefCol". returns: "RefCol" or "OutName=RefCol".
    /// noMatch: "fail" (default SSIS behaviour), "redirect" (to NoMatch output) or "ignore" (NULLs).
    /// Output column types are taken from the reference query, so join columns must have identical types
    /// on both sides (CAST in refSql if needed, e.g. nvarchar vs varchar).</summary>
    public Comp Lookup(string name, IDTSOutput100 from, ConnectionManager cm, string refSql, string[] joins, string[] returns, string noMatch = "redirect")
    {
        var lk = Add("Microsoft.Lookup", name); Connect(from, lk); SetConn(lk, cm);
        lk.W.SetComponentProperty("SqlCommand", refSql);
        lk.W.SetComponentProperty("CacheType", 0);
        lk.W.SetComponentProperty("NoMatchBehavior", noMatch == "redirect" ? 1 : 0);
        Reinit(lk);
        var refCols = RefColumns(lk);
        foreach (var j in joins)
        {
            var parts = j.Split('='); string inCol = parts[0].Trim(), refCol = parts.Length > 1 ? parts[1].Trim() : inCol;
            if (!refCols.ContainsKey(refCol)) throw new Exception(name + ": reference query has no column " + refCol + ". Reference columns: " + string.Join(", ", refCols.Keys));
            var ic = Use(lk, inCol);
            if (ic.DataType != refCols[refCol].Type)
                throw new Exception(name + ": join type mismatch " + inCol + " (" + ic.DataType + ") vs " + refCol + " (" + refCols[refCol].Type + "). CAST one side.");
            lk.W.SetInputColumnProperty(lk.In.ID, ic.ID, "JoinToReferenceColumn", refCol);
        }
        var match = lk.Match;
        foreach (var r in returns)
        {
            var parts = r.Split('='); string outName = parts[0].Trim(), refCol = parts.Length > 1 ? parts[1].Trim() : outName;
            if (!refCols.ContainsKey(refCol)) throw new Exception(name + ": reference query has no column " + refCol + ". Reference columns: " + string.Join(", ", refCols.Keys));
            var t = refCols[refCol];
            var oc = lk.W.InsertOutputColumnAt(match.ID, match.OutputColumnCollection.Count, outName, "");
            oc.SetDataTypeProperties(t.Type, t.Length, t.Precision, t.Scale, t.CodePage);
            lk.W.SetOutputColumnProperty(match.ID, oc.ID, "CopyFromReferenceColumn", refCol);
        }
        if (noMatch == "ignore") match.ErrorRowDisposition = DTSRowDisposition.RD_IgnoreFailure;
        return lk;
    }

    static Dictionary<string, SsisType> RefColumns(Comp lk)
    {
        var xml = (string)lk.Meta.CustomPropertyCollection["ReferenceMetadataXml"].Value;
        var d = new Dictionary<string, SsisType>(StringComparer.OrdinalIgnoreCase);
        var doc = new XmlDocument(); doc.LoadXml(xml);
        foreach (XmlElement e in doc.GetElementsByTagName("referenceColumn"))
            d[e.GetAttribute("name")] = new SsisType
            {
                Type = (Wrap.DataType)Enum.Parse(typeof(Wrap.DataType), e.GetAttribute("dataType")),
                Length = int.Parse(e.GetAttribute("length")), Precision = int.Parse(e.GetAttribute("precision")),
                Scale = int.Parse(e.GetAttribute("scale")), CodePage = int.Parse(e.GetAttribute("codePage")),
            };
        return d;
    }

    /// <summary>Aggregate. Only the listed columns flow on (group-by columns plus aggregates).</summary>
    public Comp Aggregate(string name, IDTSOutput100 from, params Agg[] aggs)
    {
        var ag = Add("Microsoft.Aggregate", name); Connect(from, ag);
        var o = ag.Out();
        // ProvideComponentProperties may create no output columns; we add one per Agg.
        foreach (var a in aggs)
        {
            IDTSOutputColumn100 oc;
            if (a.Input != null)
            {
                int before = o.OutputColumnCollection.Count;
                var ic = ag.In.InputColumnCollection.Cast<IDTSInputColumn100>().FirstOrDefault(i => string.Equals(i.Name, a.Input, StringComparison.OrdinalIgnoreCase))
                         ?? Use(ag, a.Input);
                oc = o.OutputColumnCollection.Count > before ? o.OutputColumnCollection[o.OutputColumnCollection.Count - 1]
                                                             : ag.W.InsertOutputColumnAt(o.ID, o.OutputColumnCollection.Count, a.Output, "");
                oc.Name = a.Output;
                ag.W.SetOutputColumnProperty(o.ID, oc.ID, "AggregationType", a.Kind);
                ag.W.SetOutputColumnProperty(o.ID, oc.ID, "AggregationColumnId", ic.LineageID);
            }
            else
            {
                oc = ag.W.InsertOutputColumnAt(o.ID, o.OutputColumnCollection.Count, a.Output, "");
                ag.W.SetOutputColumnProperty(o.ID, oc.ID, "AggregationType", a.Kind);
            }
            // counts are 64-bit unsigned; SSIS rejects other types for count aggregations
            if (a.Kind == 1 || a.Kind == 2) oc.SetDataTypeProperties(Wrap.DataType.DT_UI8, 0, 0, 0, 0);
            if (a.Kind == 3) oc.SetDataTypeProperties(Wrap.DataType.DT_UI4, 0, 0, 0, 0);
            if (a.Kind == 5 && oc.DataType == Wrap.DataType.DT_CY)
                Console.WriteLine("  WARN " + name + ": AVG over DT_CY is imprecise in SSIS (e.g. 548.1923 vs exact 548.2014). Prefer Sum + Count and divide in a Derived Column.");
        }
        return ag;
    }

    /// <summary>Sort. keys in order; prefix with "-" for descending. All columns pass through.</summary>
    public Comp Sort(string name, IDTSOutput100 from, string[] keys, bool removeDuplicates = false)
    {
        var so = Add("Microsoft.Sort", name); Connect(from, so);
        so.W.SetComponentProperty("EliminateDuplicates", removeDuplicates);
        var cols = so.In.GetVirtualInput().VirtualInputColumnCollection.Cast<IDTSVirtualInputColumn100>()
                     .Select(v => new { v.Name, v.LineageID }).ToList();
        foreach (var k in keys)
            if (!cols.Any(v => string.Equals(v.Name, k.TrimStart('-'), StringComparison.OrdinalIgnoreCase)))
                throw new Exception(name + ": no sort key column " + k + ". Upstream: " + Upstream(so));
        foreach (var v in cols)
        {
            var ic = so.W.SetUsageType(so.In.ID, so.In.GetVirtualInput(), v.LineageID, DTSUsageType.UT_READONLY);
            int pos = 0;
            for (int k = 0; k < keys.Length; k++)
                if (string.Equals(keys[k].TrimStart('-'), v.Name, StringComparison.OrdinalIgnoreCase)) pos = keys[k].StartsWith("-") ? -(k + 1) : k + 1;
            so.W.SetInputColumnProperty(so.In.ID, ic.ID, "NewSortKeyPosition", pos);
        }
        return so;
    }

    /// <summary>Union All of two or more outputs. Columns are matched by name; the first input defines the output columns.
    /// Prints a warning for each output column a later input does not provide (those rows get NULL there).</summary>
    public Comp UnionAll(string name, params IDTSOutput100[] inputs)
    {
        if (inputs == null || inputs.Length < 2) throw new ArgumentException(name + ": Union All needs at least two outputs");
        var u = Add("Microsoft.UnionAll", name);
        foreach (var from in inputs)
        {
            // Union All keeps one free input and adds a new one each time that is attached; it maps columns by name itself
            var free = u.Meta.InputCollection.Cast<IDTSInput100>().FirstOrDefault(i => !i.IsAttached) ?? u.Meta.InputCollection.New();
            Connect(from, u, free);
        }
        int outCols = u.Out().OutputColumnCollection.Count;
        foreach (IDTSInput100 i in u.Meta.InputCollection)
            if (i.IsAttached && i.InputColumnCollection.Count < outCols)
            {
                var have = new HashSet<string>(i.InputColumnCollection.Cast<IDTSInputColumn100>().Select(c => c.Name), StringComparer.OrdinalIgnoreCase);
                foreach (IDTSOutputColumn100 oc in u.Out().OutputColumnCollection)
                    if (!have.Contains(oc.Name)) Console.WriteLine("  WARN " + name + ": " + i.Name + " has no column " + oc.Name + " (NULL for its rows; name it the same upstream)");
            }
        return u;
    }

    /// <summary>Declares an output as sorted by these columns (in order; "-" prefix = descending), e.g. a source whose SQL has
    /// ORDER BY. Merge Join needs sorted inputs; the kit's Sort output is already marked.</summary>
    public IDTSOutput100 MarkSorted(IDTSOutput100 output, params string[] keys)
    {
        output.IsSorted = true;
        var cols = output.OutputColumnCollection.Cast<IDTSOutputColumn100>().ToList();
        for (int k = 0; k < keys.Length; k++)
        {
            var c = cols.FirstOrDefault(x => string.Equals(x.Name, keys[k].TrimStart('-'), StringComparison.OrdinalIgnoreCase))
                    ?? throw new Exception(Owner(output.ID) + ": no column " + keys[k] + " to mark as sorted. Columns: " + string.Join(", ", cols.Select(x => x.Name)));
            c.SortKeyPosition = keys[k].StartsWith("-") ? -(k + 1) : k + 1;
        }
        return output;
    }

    /// <summary>Merge Join of two sorted outputs (sort with f.Sort, or ORDER BY in the SQL plus f.MarkSorted). The join keys are
    /// the first `keyCount` sort keys of each side, in order, with identical types. joinType: "inner", "left" or "full".
    /// leftColumns / rightColumns: "Col" or "OutName=Col"; null = every column of that side. Output names must be unique.</summary>
    public Comp MergeJoin(string name, IDTSOutput100 left, IDTSOutput100 right, string joinType, int keyCount,
                          string[] leftColumns = null, string[] rightColumns = null)
    {
        foreach (var side in new[] { left, right })
        {
            int keys = side.OutputColumnCollection.Cast<IDTSOutputColumn100>().Count(c => c.SortKeyPosition != 0);
            if (!side.IsSorted || keys < keyCount)
                throw new Exception(name + ": input from " + Owner(side.ID) + " must be sorted by at least " + keyCount +
                                    " key column(s) - put f.Sort(...) before it, or ORDER BY in the source SQL plus f.MarkSorted(output, keys)");
        }
        // the join keys must have the same types on both sides, and string keys must be in SSIS's order, not SQL Server's
        List<IDTSOutputColumn100> Keys(IDTSOutput100 o) => o.OutputColumnCollection.Cast<IDTSOutputColumn100>()
            .Where(c => c.SortKeyPosition != 0 && Math.Abs(c.SortKeyPosition) <= keyCount).OrderBy(c => Math.Abs(c.SortKeyPosition)).ToList();
        var lk = Keys(left); var rk = Keys(right);
        for (int i = 0; i < keyCount && i < lk.Count && i < rk.Count; i++)
            if (lk[i].DataType != rk[i].DataType)
                throw new Exception(name + ": join key " + (i + 1) + " has different types: " + lk[i].Name + " " + lk[i].DataType + " vs " + rk[i].Name + " " +
                                    rk[i].DataType + ". Convert one side (CAST in the source SQL, or f.Derived/f.Convert before the sort).");
        foreach (var side in new[] { left, right })
        {
            var owner = OwnerMeta(side.ID);
            bool sortedInSsis = owner == null || owner.InputCollection.Count > 0;   // only a source (MarkSorted) is sorted by the database
            var text = Keys(side).Where(c => c.DataType == Wrap.DataType.DT_STR || c.DataType == Wrap.DataType.DT_WSTR).Select(c => c.Name).ToList();
            if (!sortedInSsis && text.Count > 0)
                Console.WriteLine("  WARN " + name + ": " + Owner(side.ID) + " is sorted by the database on text key(s) " + string.Join(", ", text) +
                    ". SQL Server's collation order is not SSIS's (case, accents, '-' and '_' differ), so rows can silently fail to match " +
                    "or the run fails with \"not sorted\". Sort text keys with f.Sort, or ORDER BY <key> COLLATE Latin1_General_BIN2 " +
                    "(and UPPER/TRIM both sides the same way first).");
        }
        var types = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { { "full", 0 }, { "left", 1 }, { "inner", 2 } };
        if (!types.ContainsKey(joinType)) throw new ArgumentException(name + ": joinType must be inner, left or full");
        var mj = Add("Microsoft.MergeJoin", name);
        Connect(left, mj, mj.Meta.InputCollection[0]);
        Connect(right, mj, mj.Meta.InputCollection[1]);
        mj.W.SetComponentProperty("JoinType", types[joinType]);
        mj.W.SetComponentProperty("NumKeyColumns", keyCount);
        for (int k = 0; k < 2; k++)
        {
            var wanted = k == 0 ? leftColumns : rightColumns;
            // read names and lineage IDs first: changing usage invalidates the COM collections (0xC0047041)
            var virt = mj.Meta.InputCollection[k].GetVirtualInput().VirtualInputColumnCollection.Cast<IDTSVirtualInputColumn100>()
                         .Select(v => new { v.Name, v.LineageID }).ToList();
            var specs = wanted ?? virt.Select(v => v.Name).ToArray();
            foreach (var spec in specs)
            {
                var parts = spec.Split('='); string outName = parts[0].Trim(), colName = parts.Length > 1 ? parts[1].Trim() : outName;
                var v = virt.FirstOrDefault(x => string.Equals(x.Name, colName, StringComparison.OrdinalIgnoreCase))
                        ?? throw new Exception(name + ": " + (k == 0 ? "left" : "right") + " input has no column " + colName + ". Columns: " + string.Join(", ", virt.Select(x => x.Name)));
                var inp = mj.Meta.InputCollection[k];
                mj.W.SetUsageType(inp.ID, inp.GetVirtualInput(), v.LineageID, DTSUsageType.UT_READONLY);   // Merge Join may return null here
                int icId = mj.Meta.InputCollection[k].InputColumnCollection.Cast<IDTSInputColumn100>().First(c => c.LineageID == v.LineageID).ID;
                foreach (IDTSOutputColumn100 oc in mj.Out().OutputColumnCollection)
                    if (oc.CustomPropertyCollection["InputColumnID"].Value is int id && id == icId) { oc.Name = outName; break; }
            }
        }
        var dup = mj.Out().OutputColumnCollection.Cast<IDTSOutputColumn100>().GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (dup != null) throw new Exception(name + ": both inputs produce a column named " + dup.Key + " - alias one, e.g. rightColumns: new[]{\"Right" + dup.Key + "=" + dup.Key + "\"}");
        return mj;
    }

    /// <summary>OLE DB Command: runs `sql` once per row with "?" parameters bound in order to `paramColumns`,
    /// e.g. OleDbCommand("Update", upd, dw, "UPDATE dim.X SET Name = ? WHERE Id = ?", "Name", "Id"). Row by row - fine for
    /// small update sets (SCD changes), slow for bulk work.</summary>
    public Comp OleDbCommand(string name, IDTSOutput100 from, ConnectionManager cm, string sql, params string[] paramColumns)
    {
        var c = Add("Microsoft.OLEDBCommand", name); SetConn(c, cm); Connect(from, c);
        c.W.SetComponentProperty("SqlCommand", sql);
        Reinit(c);   // SQL Server describes the parameters as external columns Param_0..n
        var ext = c.In.ExternalMetadataColumnCollection.Cast<IDTSExternalMetadataColumn100>().Select(e => new { e.ID, e.Name, e.DataType }).ToList();
        if (ext.Count != paramColumns.Length)
            throw new Exception(name + ": the SQL has " + ext.Count + " parameter(s) but " + paramColumns.Length + " column(s) were given");
        for (int i = 0; i < paramColumns.Length; i++)
        {
            var ic = Use(c, paramColumns[i]);
            if (ic.DataType != ext[i].DataType)
                Console.WriteLine("  WARN " + name + ": " + paramColumns[i] + " is " + ic.DataType + " but parameter " + (i + 1) + " expects " + ext[i].DataType);
            c.W.MapInputColumn(c.In.ID, ic.ID, ext[i].ID);
        }
        return c;
    }

    /// <summary>Slowly Changing Dimension against an existing dimension table (columns matched by name).
    /// keys = business key(s); changing = Type 1 (overwrite), historical = Type 2 (new version), fixed = must not change.
    /// Outputs: c.Out("New Output"), c.Out("Changing Attribute Updates Output"), c.Out("Historical Attribute Inserts Output"),
    /// c.Out("Unchanged Output"), c.Out("Fixed Attribute Output"). Type 1 recipe: New -> OleDbDest, Changing -> OleDbCommand UPDATE.
    /// For Type 2 also pass currentRowWhere (e.g. "[IsCurrent] = 1") and expire/insert the historical rows yourself.</summary>
    public Comp Scd(string name, IDTSOutput100 from, ConnectionManager cm, string dimTable, string[] keys,
                    string[] changing = null, string[] historical = null, string[] fixedColumns = null, string currentRowWhere = null)
    {
        var s = Add("Microsoft.SCD", name); Connect(from, s); SetConn(s, cm);
        s.W.SetComponentProperty("SqlCommand", "SELECT * FROM " + dimTable);
        if (currentRowWhere != null) s.W.SetComponentProperty("CurrentRowWhere", currentRowWhere);
        s.W.SetComponentProperty("FailOnFixedAttributeChange", false);
        Reinit(s);
        var ext = s.In.ExternalMetadataColumnCollection.Cast<IDTSExternalMetadataColumn100>().Select(e => new { e.ID, e.Name }).ToList();
        var virt = s.In.GetVirtualInput().VirtualInputColumnCollection.Cast<IDTSVirtualInputColumn100>().Select(v => new { v.Name, v.LineageID }).ToList();
        // ColumnType: 1 key, 2 changing (Type 1), 3 historical (Type 2), 4 fixed
        var roles = (keys ?? new string[0]).Select(c => (c, 1)).Concat((changing ?? new string[0]).Select(c => (c, 2)))
                    .Concat((historical ?? new string[0]).Select(c => (c, 3))).Concat((fixedColumns ?? new string[0]).Select(c => (c, 4)));
        foreach (var (col, kind) in roles)
        {
            var v = virt.FirstOrDefault(x => string.Equals(x.Name, col, StringComparison.OrdinalIgnoreCase))
                    ?? throw new Exception(name + ": no upstream column " + col + ". Upstream: " + string.Join(", ", virt.Select(x => x.Name)));
            var e = ext.FirstOrDefault(x => string.Equals(x.Name, col, StringComparison.OrdinalIgnoreCase))
                    ?? throw new Exception(name + ": " + dimTable + " has no column " + col + ". Dimension columns: " + string.Join(", ", ext.Select(x => x.Name)));
            var inp = s.Meta.InputCollection[0];
            s.W.SetUsageType(inp.ID, inp.GetVirtualInput(), v.LineageID, DTSUsageType.UT_READONLY);
            int icId = s.Meta.InputCollection[0].InputColumnCollection.Cast<IDTSInputColumn100>().First(c => c.LineageID == v.LineageID).ID;
            s.W.MapInputColumn(inp.ID, icId, e.ID);
            s.W.SetInputColumnProperty(inp.ID, icId, "ColumnType", kind);
        }
        if (keys == null || keys.Length == 0) throw new ArgumentException(name + ": at least one business key column is required");
        return s;
    }

    // ------------------------------------------------------------------ destinations
    /// <summary>OLE DB Destination (fast load) mapped by column name (case-insensitive).
    /// Prints a warning for every destination column left unmapped.</summary>
    public Comp OleDbDest(string name, IDTSOutput100 from, ConnectionManager cm, string table, string fastLoadOptions = "TABLOCK,CHECK_CONSTRAINTS")
    {
        var d = Add("Microsoft.OLEDBDestination", name); SetConn(d, cm);
        d.W.SetComponentProperty("AccessMode", 3);
        d.W.SetComponentProperty("OpenRowset", table);
        d.W.SetComponentProperty("FastLoadOptions", fastLoadOptions);
        Reinit(d);
        Connect(from, d);
        MapByName(d);
        return d;
    }

    /// <summary>ADO.NET Destination mapped by column name. table as the provider quotes it, e.g. "\"dbo\".\"Sales\"" or "dbo.Sales".
    /// bulk: bulk insert when the provider supports it (SqlClient) - fast, but with RedirectErrors a failing batch redirects
    /// its good rows too; use bulk: false when only the failing rows may go to the error output.</summary>
    public Comp AdoNetDest(string name, IDTSOutput100 from, ConnectionManager cm, string table, int batchSize = 0, bool bulk = true)
    {
        var d = Add(BuiltIn("ADO NET Destination", "ADONETDestination"), name); SetConn(d, cm);
        d.W.SetComponentProperty("TableOrViewName", table);
        d.W.SetComponentProperty("BatchSize", batchSize);
        d.W.SetComponentProperty("UseBulkInsertWhenPossible", bulk);
        Reinit(d);
        Connect(from, d);
        MapByName(d);
        return d;
    }

    /// <summary>ODBC Destination (batch inserts) mapped by column name. table e.g. "dbo.Sales".</summary>
    public Comp OdbcDest(string name, IDTSOutput100 from, ConnectionManager cm, string table, int batchSize = 1000)
    {
        var d = Add(BuiltIn("ODBC Destination", "ODBCDst"), name); SetConn(d, cm);
        d.W.SetComponentProperty("TableName", table);
        d.W.SetComponentProperty("InsertMethod", 1);   // 0 row by row, 1 batch
        d.W.SetComponentProperty("BatchSize", batchSize);
        Reinit(d);
        Connect(from, d);
        MapByName(d);
        return d;
    }

    /// <summary>Sends rows that fail in component c (conversion errors, truncation, constraint violations at a destination)
    /// to its error output instead of failing the data flow, and returns that output - always wire it, e.g. to an error table:
    /// f.OleDbDest("DST Errors", f.RedirectErrors(der), dw, "[dbo].[LoadErrors]"). Its columns: ErrorCode, ErrorColumn, plus the
    /// input columns for transforms and destinations; for a Flat File Source the raw line instead, named rawLineColumn (text, so a
    /// varchar(max) column). Call it right after creating c. Lookup no-matches are separate: use lk.NoMatch.</summary>
    public IDTSOutput100 RedirectErrors(Comp c, string rawLineColumn = "RawRecord")
    {
        var r = DTSRowDisposition.RD_RedirectRow; var unused = DTSRowDisposition.RD_NotUsed;
        foreach (IDTSInput100 i in c.Meta.InputCollection)
        {
            if (i.ErrorRowDisposition != unused) i.ErrorRowDisposition = r;
            if (i.TruncationRowDisposition != unused) i.TruncationRowDisposition = r;
            foreach (IDTSInputColumn100 col in i.InputColumnCollection)
            {
                if (col.ErrorRowDisposition != unused) col.ErrorRowDisposition = r;
                if (col.TruncationRowDisposition != unused) col.TruncationRowDisposition = r;
            }
        }
        foreach (IDTSOutput100 o in c.Meta.OutputCollection)
        {
            if (o.IsErrorOut) continue;
            if (o.ErrorRowDisposition != unused) o.ErrorRowDisposition = r;
            if (o.TruncationRowDisposition != unused) o.TruncationRowDisposition = r;
            foreach (IDTSOutputColumn100 col in o.OutputColumnCollection)
            {
                if (col.ErrorRowDisposition != unused) col.ErrorRowDisposition = r;
                if (col.TruncationRowDisposition != unused) col.TruncationRowDisposition = r;
            }
        }
        var err = c.ErrorOut;
        if (err != null)
            foreach (IDTSOutputColumn100 col in err.OutputColumnCollection)
                if (col.Name.EndsWith(" Error Output Column")) col.Name = rawLineColumn;   // Flat File Source: the line that failed
        return err;
    }

    void MapByName(Comp dest, bool flatFile = false)
    {
        var cols = dest.In.GetVirtualInput().VirtualInputColumnCollection.Cast<IDTSVirtualInputColumn100>()
                       .Select(v => new { v.Name, v.LineageID, v.DataType }).ToList();
        var mapped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in cols)
        {
            var ext = dest.In.ExternalMetadataColumnCollection.Cast<IDTSExternalMetadataColumn100>()
                .FirstOrDefault(e => string.Equals(e.Name, v.Name, StringComparison.OrdinalIgnoreCase));
            if (ext == null) continue;
            var ic = dest.W.SetUsageType(dest.In.ID, dest.In.GetVirtualInput(), v.LineageID, DTSUsageType.UT_READONLY);
            dest.W.MapInputColumn(dest.In.ID, ic.ID, ext.ID);
            mapped.Add(ext.Name);
            if (v.DataType != ext.DataType && !(flatFile && v.DataType == Wrap.DataType.DT_WSTR && ext.DataType == Wrap.DataType.DT_STR))
                Console.WriteLine("  WARN " + dest.Meta.Name + ": " + v.Name + " is " + v.DataType + " but destination expects " + ext.DataType +
                                  " - convert it upstream (Derived Column cast or Data Conversion) or it fails at run time");
        }
        foreach (IDTSExternalMetadataColumn100 e in dest.In.ExternalMetadataColumnCollection)
            if (!mapped.Contains(e.Name)) Console.WriteLine("  WARN " + dest.Meta.Name + ": destination column " + e.Name + " is not mapped");
    }

    /// <summary>Flat File Destination plus its connection manager, with file columns taken from the
    /// upstream columns (all of them, or only `columns` in that order). Comma-delimited, header row,
    /// non-Unicode 1252, LocaleID 1033 (so decimals use '.'), no text qualifier, overwrite.
    /// DT_WSTR columns are written as DT_STR(len,1252) - convert upstream if you need Unicode.</summary>
    public Comp FlatFileDest(string name, IDTSOutput100 from, string connName, string initialPath, string[] columns = null,
                             string delimiter = ",", bool header = true, int localeId = 1033)
    {
        var d = Add("Microsoft.FlatFileDestination", name);
        Connect(from, d);
        var vin = d.In.GetVirtualInput();
        var all = vin.VirtualInputColumnCollection.Cast<IDTSVirtualInputColumn100>().ToList();
        var chosen = columns == null ? all : columns.Select(c => all.FirstOrDefault(v => string.Equals(v.Name, c, StringComparison.OrdinalIgnoreCase))
                                                                ?? throw new Exception(name + ": no upstream column " + c + ". Upstream: " + Upstream(d))).ToList();
        var ff = Package.Connections.Add("FLATFILE");
        ff.Name = connName;
        ff.ConnectionString = initialPath;
        ff.Properties["Format"].SetValue(ff, "Delimited");
        ff.Properties["ColumnNamesInFirstDataRow"].SetValue(ff, header);
        ff.Properties["Unicode"].SetValue(ff, false);
        ff.Properties["CodePage"].SetValue(ff, 1252);
        ff.Properties["LocaleID"].SetValue(ff, localeId);
        ff.Properties["HeaderRowDelimiter"].SetValue(ff, "\r\n");
        ff.Properties["RowDelimiter"].SetValue(ff, "\r\n");
        ff.Properties["TextQualifier"].SetValue(ff, "<none>");
        var ffi = (Wrap.IDTSConnectionManagerFlatFile100)ff.InnerObject;
        for (int i = 0; i < chosen.Count; i++)
        {
            var v = chosen[i];
            var c = ffi.Columns.Add();
            c.ColumnType = "Delimited";
            c.ColumnDelimiter = i == chosen.Count - 1 ? "\r\n" : delimiter;
            c.TextQualified = false;
            var dt = v.DataType == Wrap.DataType.DT_WSTR ? Wrap.DataType.DT_STR : v.DataType;
            c.DataType = dt;
            c.ColumnWidth = 0;
            c.MaximumWidth = (dt == Wrap.DataType.DT_STR) ? v.Length : 0;
            c.DataPrecision = v.Precision;
            c.DataScale = v.Scale;
            ((Wrap.IDTSName100)c).Name = v.Name;
        }
        d.Meta.RuntimeConnectionCollection[0].ConnectionManager = DtsConvert.GetExtendedInterface(ff);
        d.Meta.RuntimeConnectionCollection[0].ConnectionManagerID = ff.ID;
        d.W.SetComponentProperty("Overwrite", true);
        Reinit(d);
        MapByName(d, true);
        return d;
    }
}

/// <summary>Project-level entry point.</summary>
public class SsisProject
{
    public Project P;
    public SsisProject(string name)
    {
        P = Project.CreateProject();
        P.Name = name;
        P.ProtectionLevel = DTSProtectionLevel.DontSaveSensitive;
    }

    /// <summary>An existing project, to change it in place: package IDs (DTSID), task and component names, parameters and
    /// connection managers stay as they are. path: an .ispac, a .dtproj, or the folder holding the .dtproj (or just the
    /// .dtsx / .conmgr / Project.params files). Then proj.Package("Name") returns the existing package, proj.Connection("Name")
    /// a project connection, proj.Param(...) adds a parameter or changes an existing one, p.Find("Task"), p.OpenFlow("DFT").
    /// Save with proj.Save(ispac) as usual.</summary>
    public static SsisProject Open(string path)
    {
        path = Path.GetFullPath(path);
        var sp = new SsisProject();
        if (path.EndsWith(".ispac", StringComparison.OrdinalIgnoreCase)) { sp.P = Project.OpenProject(path); return sp; }
        string dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
        string dtproj = path.EndsWith(".dtproj", StringComparison.OrdinalIgnoreCase) ? path : Directory.GetFiles(dir, "*.dtproj").FirstOrDefault();
        var packages = new List<string>(); var conns = new List<string>();
        var entryPoints = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        string name = dtproj != null ? Path.GetFileNameWithoutExtension(dtproj) : new DirectoryInfo(dir).Name;
        var level = DTSProtectionLevel.DontSaveSensitive;
        if (dtproj != null)
        {
            const string ns = "www.microsoft.com/SqlServer/SSIS";
            var x = new XmlDocument(); x.Load(dtproj);
            var nsm = new XmlNamespaceManager(x.NameTable);
            nsm.AddNamespace("s", ns);
            var project = (XmlElement)x.SelectSingleNode("/Project/DeploymentModelSpecificContent/Manifest/s:Project", nsm)
                ?? throw new InvalidDataException("Missing SSIS project manifest in " + dtproj);
            if (project.HasAttribute("ProtectionLevel", ns)) Enum.TryParse(project.GetAttribute("ProtectionLevel", ns), out level);
            var projectName = project.SelectSingleNode("s:Properties/s:Property[@s:Name='Name']", nsm);
            if (projectName != null && !string.IsNullOrWhiteSpace(projectName.InnerText)) name = projectName.InnerText;
            foreach (XmlElement e in project.SelectNodes("s:Packages/s:Package", nsm))
            {
                string file = e.GetAttribute("Name", ns);
                packages.Add(file);
                if (e.HasAttribute("EntryPoint", ns)) entryPoints[file] = XmlConvert.ToBoolean(e.GetAttribute("EntryPoint", ns).Trim().ToLowerInvariant());
            }
            foreach (XmlElement e in project.SelectNodes("s:ConnectionManagers/s:ConnectionManager", nsm))
                conns.Add(e.GetAttribute("Name", ns));
        }
        else
        {
            packages.AddRange(Directory.GetFiles(dir, "*.dtsx").Select(Path.GetFileName).OrderBy(n => n));
            conns.AddRange(Directory.GetFiles(dir, "*.conmgr").Select(Path.GetFileName).OrderBy(n => n));
        }
        sp.P = Project.CreateProject(); sp.P.Name = name; sp.P.ProtectionLevel = level;
        var pf = Path.Combine(dir, "Project.params");
        if (File.Exists(pf))
        {
            var x = new XmlDocument(); x.Load(pf);
            foreach (XmlElement e in x.GetElementsByTagName("SSIS:Parameter"))
            {
                var props = e.GetElementsByTagName("SSIS:Property").Cast<XmlElement>().ToDictionary(q => q.GetAttribute("SSIS:Name"), q => q.InnerText);
                var type = (TypeCode)int.Parse(props["DataType"]);
                var prm = sp.P.Parameters.Add(e.GetAttribute("SSIS:Name"), type);
                prm.Required = props.TryGetValue("Required", out var r) && r == "1";
                prm.Sensitive = props.TryGetValue("Sensitive", out var se) && se == "1";
                if (props.TryGetValue("Description", out var d)) prm.Description = d;
                if (props.TryGetValue("Value", out var v) && !prm.Sensitive)
                    prm.Value = type == TypeCode.Boolean ? (object)(v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase))
                              : Convert.ChangeType(v, type, System.Globalization.CultureInfo.InvariantCulture);
            }
        }
        foreach (var c in conns)
        {
            var x = new XmlDocument(); x.Load(Path.Combine(dir, c));
            var item = sp.P.ConnectionManagerItems.Add(x.DocumentElement.GetAttribute("DTS:CreationName"), c);
            using (var fs = File.OpenRead(Path.Combine(dir, c))) item.Load(null, fs);   // keeps its ID: packages refer to it by ID
        }
        foreach (var n in packages)
        {
            var pk = new Package();
            pk.LoadFromXML(File.ReadAllText(Path.Combine(dir, n)), null);
            sp.P.PackageItems.Add(pk, n);
            if (entryPoints.TryGetValue(n, out var entryPoint)) sp.P.PackageItems[n].EntryPoint = entryPoint;
        }
        return sp;
    }
    SsisProject() { }

    /// <summary>A project connection manager by name (for example of an opened project).</summary>
    public ConnectionManager Connection(string name)
    {
        foreach (ConnectionManagerItem i in P.ConnectionManagerItems) if (i.ConnectionManager.Name == name) return i.ConnectionManager;
        throw new Exception("no project connection '" + name + "'. Connections: " +
                            string.Join(", ", P.ConnectionManagerItems.Cast<ConnectionManagerItem>().Select(i => i.ConnectionManager.Name)));
    }

    public Parameter Param(string name, TypeCode type, object value, bool required = false)
    {
        if (P.Parameters.Contains(name)) { var e = P.Parameters[name]; e.Value = value; e.Required = required; return e; }   // opened project
        var p = P.Parameters.Add(name, type);
        p.Value = value; p.Required = required; p.Sensitive = false;
        return p;
    }

    /// <summary>Project connection manager (MSOLEDBSQL, Windows auth), saved as name.conmgr.</summary>
    public ConnectionManager OleDb(string name, string server, string database)
    {
        var item = P.ConnectionManagerItems.Add("OLEDB", name + ".conmgr");
        item.ConnectionManager.Name = name;
        item.ConnectionManager.ConnectionString = "Data Source=" + server + ";Initial Catalog=" + database +
            ";Provider=MSOLEDBSQL;Integrated Security=SSPI;Auto Translate=False;";
        return item.ConnectionManager;
    }

    /// <summary>Project ADO.NET connection manager for SQL Server (SqlClient, Windows auth), saved as name.conmgr.
    /// For another ADO.NET provider: P.ConnectionManagerItems.Add("ADO.NET:" + providerTypeName, name + ".conmgr").</summary>
    public ConnectionManager AdoNet(string name, string server, string database)
    {
        var item = P.ConnectionManagerItems.Add("ADO.NET:System.Data.SqlClient.SqlConnection, System.Data, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089", name + ".conmgr");
        item.ConnectionManager.Name = name;
        item.ConnectionManager.ConnectionString = "Data Source=" + server + ";Initial Catalog=" + database + ";Integrated Security=True;";
        return item.ConnectionManager;
    }

    /// <summary>Project ODBC connection manager, saved as name.conmgr. connectionString is a DSN-less ODBC string, e.g.
    /// "Driver={ODBC Driver 18 for SQL Server};Server=localhost;Database=Sales;Trusted_Connection=Yes;TrustServerCertificate=Yes;"
    /// or "DSN=MyDsn;". The driver must be installed in 64-bit (Get-OdbcDriver -Platform 64-bit lists them).</summary>
    public ConnectionManager Odbc(string name, string connectionString)
    {
        var item = P.ConnectionManagerItems.Add("ODBC", name + ".conmgr");
        item.ConnectionManager.Name = name;
        item.ConnectionManager.ConnectionString = connectionString;
        return item.ConnectionManager;
    }

    /// <summary>Project ODBC connection manager for SQL Server (Windows auth), saved as name.conmgr. Uses the newest
    /// "ODBC Driver NN for SQL Server" installed in 64-bit on the build machine (the name is saved in the package, so the
    /// machine that runs it needs the same driver). Always encrypted (Encrypt=Yes); trustServerCertificate: true skips the
    /// certificate check (fine for localhost's self-signed certificate) - pass false for a server with a trusted certificate.
    /// Throws if no such driver is installed, or if server/database contain ; { or } (SSIS's ODBC connection manager
    /// rejects them even escaped in braces - use a DSN for such names).</summary>
    public ConnectionManager Odbc(string name, string server, string database, bool trustServerCertificate = true)
    {
        foreach (var v in new[] { server, database })
            if (string.IsNullOrEmpty(v) || v.IndexOfAny(new[] { ';', '{', '}' }) >= 0)
                throw new ArgumentException("Odbc: server/database \"" + v + "\" is empty or contains ; { or }, which an SSIS ODBC " +
                    "connection string cannot hold. Create a DSN for it and use proj.Odbc(name, \"DSN=...;\").");
        return Odbc(name, "Driver={" + SqlOdbcDriver() + "};Server=" + server + ";Database=" + database +
            ";Trusted_Connection=Yes;Encrypt=Yes;TrustServerCertificate=" + (trustServerCertificate ? "Yes" : "No") + ";");
    }

    static string sqlOdbcDriver;
    static string SqlOdbcDriver()
    {
        if (sqlOdbcDriver != null) return sqlOdbcDriver;
        int best = 0;
        try
        {
            using (var hk = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64))
            using (var k = hk.OpenSubKey(@"SOFTWARE\ODBC\ODBCINST.INI\ODBC Drivers"))
                if (k != null)
                    foreach (var n in k.GetValueNames())
                    {
                        var m = System.Text.RegularExpressions.Regex.Match(n, @"^ODBC Driver (\d+) for SQL Server$");
                        if (m.Success && int.Parse(m.Groups[1].Value) > best) best = int.Parse(m.Groups[1].Value);
                    }
        }
        catch { }
        if (best == 0)
            throw new InvalidOperationException("No 64-bit \"ODBC Driver NN for SQL Server\" is installed (dtexec is 64-bit). " +
                "Install ODBC Driver 18 for SQL Server, or pass a full ODBC connection string: proj.Odbc(name, \"DSN=...;\").");
        return sqlOdbcDriver = "ODBC Driver " + best + " for SQL Server";
    }

    /// <summary>Adds a package (LocaleID 1033). Use the returned instance - it sees project connections and parameters.</summary>
    public Package Package(string name)
    {
        foreach (PackageItem pi in P.PackageItems) if (string.Equals(pi.StreamName, name + ".dtsx", StringComparison.OrdinalIgnoreCase)) return pi.Package;   // an opened project's package
        var p = new Package { Name = name, LocaleID = 1033, ProtectionLevel = DTSProtectionLevel.DontSaveSensitive };
        P.PackageItems.Add(p, name + ".dtsx");
        return P.PackageItems[name + ".dtsx"].Package;
    }

    /// <summary>Validates every package (printing errors/warnings) and saves the .ispac.
    /// Returns the number of validation errors; the .ispac is saved either way so you can inspect it.</summary>
    public int Save(string ispacPath)
    {
        int errors = 0;
        foreach (PackageItem pi in P.PackageItems)
        {
            var ev = new Ssis.Events();
            var r = pi.Package.Validate(null, null, ev, null);
            Console.WriteLine("VALIDATE " + pi.StreamName + ": " + r + (ev.Errors > 0 ? " (" + ev.Errors + " errors)" : ""));
            errors += ev.Errors;
        }
        foreach (var e in Ssis.CheckChildPackages(P)) { Console.WriteLine("  ERROR " + e); errors++; }
        ispacPath = Path.GetFullPath(ispacPath);
        Directory.CreateDirectory(Path.GetDirectoryName(ispacPath));
        // save to a temp file first so a failed save never leaves an empty/partial .ispac behind
        string tmp = ispacPath + ".tmp";
        try
        {
            if (File.Exists(tmp)) File.Delete(tmp);
            P.SaveTo(tmp);
            if (File.Exists(ispacPath)) File.Delete(ispacPath);
            File.Move(tmp, ispacPath);
        }
        catch (Exception ex)
        {
            Console.WriteLine("SAVE FAILED " + ispacPath + ": " + ex.GetBaseException().Message +
                " (is the .ispac open in another process, or the folder read-only?)");
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            return errors + 1;
        }
        Console.WriteLine("SAVED " + ispacPath + (errors > 0 ? "  (with " + errors + " validation errors - fix them first)" : ""));
        return errors;
    }
}

/// <summary>Control-flow helpers. Container = a Package or a Sequence/ForEach/ForLoop container.</summary>
public static class Ssis
{
    /// <summary>SSIS object names may not contain . : / \ etc; replace them with spaces.</summary>
    public static string SafeName(string name) { return Regex.Replace(name, @"[.\\/:\[\]""*?<>|]", " ").Trim(); }

    public static Variable Var(this Package p, string name, object value) { return p.Variables.Add(name, false, "User", value); }

    /// <summary>An existing task or container by name, searched in containers too: p.Find("SQL Log run").
    /// Cast it: (TaskHost) for a task, (Sequence) / (ForEachLoop) / (ForLoop) for containers.</summary>
    public static Executable Find(this IDTSSequence parent, string name)
    {
        var all = new List<string>();
        var hit = FindIn(parent, name, all);
        if (hit == null) throw new Exception("no task or container '" + name + "'. Found: " + string.Join(", ", all));
        return hit;
    }
    static Executable FindIn(IDTSSequence parent, string name, List<string> seen)
    {
        foreach (Executable e in parent.Executables)
        {
            var n = ((DtsContainer)e).Name; seen.Add(n);
            if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return e;
            if (e is IDTSSequence child) { var hit = FindIn(child, name, seen); if (hit != null) return hit; }
        }
        return null;
    }

    /// <summary>An existing Data Flow of a loaded package (SsisProject.Open), ready for the Flow helpers: f.Get("SRC Orders"),
    /// f.Unlink(a, b), f.Derived(...), f.Connect(...), f.MapColumn(dest, "NewCol"). Binds the components' connections again
    /// (a loaded package does not, and Flow.Reinit would fail with 0xC020801B).</summary>
    public static Flow OpenFlow(this Package p, string dataFlowName)
    {
        var th = p.Find(dataFlowName) as TaskHost;
        var pipe = th?.InnerObject as MainPipe ?? throw new Exception(dataFlowName + " is not a Data Flow task");
        foreach (IDTSComponentMetaData100 m in pipe.ComponentMetaDataCollection)
            foreach (IDTSRuntimeConnection100 rc in m.RuntimeConnectionCollection)
            {
                if (string.IsNullOrEmpty(rc.ConnectionManagerID)) continue;
                string id = rc.ConnectionManagerID.Replace(":external", "");
                var cm = p.Connections.Cast<ConnectionManager>().FirstOrDefault(c => c.ID == id || c.Name == id);
                if (cm != null) rc.ConnectionManager = DtsConvert.GetExtendedInterface(cm);
            }
        return new Flow { Pipe = pipe, Task = th, Package = p };
    }

    /// <summary>Event handler of a package, task or container, created on first use: "OnError", "OnWarning", "OnTaskFailed",
    /// "OnPreExecute", "OnPostExecute", "OnInformation", ... Add tasks to it as to a package: p.OnEvent("OnError").SqlTask(...).
    /// In OnError/OnWarning handlers System::ErrorCode, System::ErrorDescription and System::SourceName (the failing task) are set.</summary>
    public static DtsEventHandler OnEvent(this EventsProvider container, string eventName)
    {
        foreach (DtsEventHandler h in container.EventHandlers)
            if (string.Equals(h.Name, eventName, StringComparison.OrdinalIgnoreCase)) return h;
        return (DtsEventHandler)container.EventHandlers.Add(eventName);
    }

    /// <summary>Expression variable. `initial` sets the data type and is the design-time value.</summary>
    public static Variable ExprVar(this Package p, string name, object initial, string expr)
    {
        var v = p.Variables.Add(name, false, "User", initial);
        v.Expression = expr; v.EvaluateAsExpression = true;
        return v;
    }

    public static TaskHost SqlTask(this IDTSSequence parent, string name, ConnectionManager cm, string sql)
    {
        var th = (TaskHost)parent.Executables.Add("STOCK:SQLTask");
        th.Name = SafeName(name);
        th.Properties["Connection"].SetValue(th, cm.ID);
        th.Properties["SqlStatementSource"].SetValue(th, sql);
        return th;
    }

    /// <summary>File System Task that creates the folder held in a String variable (e.g. an expression variable
    /// "User::OutputFolder" = @[$Project::OutputFolder]). Succeeds if the folder already exists.
    /// Put it before any data flow that writes files there: Flat File destinations do not create folders.</summary>
    public static TaskHost CreateFolder(this IDTSSequence parent, string name, string folderVariable)
    {
        return FileTask(parent, name, FileOp.CreateFolder, folderVariable);   // overwrite = do not fail when the folder exists
    }

    /// <summary>File System Task. Paths come from String variables (usually expression variables or a Foreach loop's file
    /// variable): "User::CurrentFile". CopyFile/MoveFile: destination = the target folder (the file keeps its name; to change
    /// the name use RenameFile). RenameFile: destination = the new full path (a different folder moves it). CopyFolder/MoveFolder: destination
    /// = the target folder. DeleteFile/DeleteFolder/DeleteFolderContent/CreateFolder take no destination.
    /// overwrite: replace existing destination files (and for CreateFolder: succeed if the folder exists).</summary>
    public static TaskHost FileTask(this IDTSSequence parent, string name, FileOp op, string sourceVariable, string destinationVariable = null, bool overwrite = true)
    {
        bool needsDest = op == FileOp.CopyFile || op == FileOp.MoveFile || op == FileOp.RenameFile || op == FileOp.CopyFolder || op == FileOp.MoveFolder;
        if (needsDest && destinationVariable == null) throw new ArgumentException(name + ": " + op + " needs a destination variable");
        if (!needsDest && destinationVariable != null) throw new ArgumentException(name + ": " + op + " takes no destination");
        var th = (TaskHost)parent.Executables.Add("STOCK:FileSystemTask");
        th.Name = SafeName(name);
        th.Properties["Operation"].SetValue(th, (int)op);   // DTSFileSystemOperation values (verified)
        th.Properties["IsSourcePathVariable"].SetValue(th, true);
        th.Properties["Source"].SetValue(th, sourceVariable);
        if (needsDest)
        {
            th.Properties["IsDestinationPathVariable"].SetValue(th, true);
            th.Properties["Destination"].SetValue(th, destinationVariable);
        }
        th.Properties["OverwriteDestinationFile"].SetValue(th, overwrite);
        th.DelayValidation = true;   // paths are known only at run time (a loop's file variable is empty when the package is validated)
        return th;
    }

    /// <summary>Execute Package Task that runs another package of this project (project reference). The child sees the project
    /// parameters and connections; bindings set the child's package parameters: "ChildParam=User::Var" or "ChildParam=$Project::Param"
    /// (create them in the child with child.PackageParam(...)).</summary>
    public static TaskHost ExecutePackage(this IDTSSequence parent, string name, string childPackage, params string[] bindings)
    {
        if (string.IsNullOrWhiteSpace(childPackage)) throw new ArgumentException(name + ": name the child package, e.g. \"Child\"");
        childPackage = childPackage.Trim();
        string stream = childPackage.EndsWith(".dtsx", StringComparison.OrdinalIgnoreCase) ? childPackage : childPackage + ".dtsx";
        var parsed = new List<KeyValuePair<string, string>>();
        foreach (var b in bindings ?? new string[0])
        {
            int eq = b == null ? -1 : b.IndexOf('=');
            string param = eq < 1 ? "" : b.Substring(0, eq).Trim(), source = eq < 1 ? "" : b.Substring(eq + 1).Trim();
            if (param.Length == 0 || !Regex.IsMatch(source, @"^(User|System|\$Project|\$Package)::\S+$"))
                throw new ArgumentException(name + ": binding '" + b + "' must be \"ChildParam=User::Var\" or \"ChildParam=$Project::Param\"");
            if (parsed.Exists(x => string.Equals(x.Key, param, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException(name + ": child parameter " + param + " is bound twice");
            parsed.Add(new KeyValuePair<string, string>(param, source));
        }
        var th = (TaskHost)parent.Executables.Add("STOCK:ExecutePackageTask");
        th.Name = SafeName(name);
        th.Properties["UseProjectReference"].SetValue(th, true);
        th.Properties["PackageName"].SetValue(th, stream);
        // SsisProject.Save checks that the child exists and declares every bound parameter (SSIS itself ignores unknown names)
        PendingChildChecks.Add(Tuple.Create(th, stream, parsed.ConvertAll(x => x.Key)));
        if (parsed.Count > 0)
        {
            // The task is a COM object without IDispatch: reach its parameter assignments through the typed interop assembly of
            // the SSIS version being built (loaded here, so build scripts need no extra reference)
            var ver = typeof(Package).Assembly.GetName().Version;
            var wrap = System.Reflection.Assembly.Load("Microsoft.SqlServer.ExecPackageTaskWrap, Version=" + ver + ", Culture=neutral, PublicKeyToken=89845dcd8080cc91");
            const string ns = "Microsoft.SqlServer.Dts.Tasks.ExecutePackageTask.";
            Type task = wrap.GetType(ns + "IDTSExecutePackage100", true), list = wrap.GetType(ns + "IDTSParameterAssignments", true),
                 item = wrap.GetType(ns + "IDTSParameterAssignment", true);
            var assignments = task.GetProperty("ParameterAssignments").GetValue(th.InnerObject);
            foreach (var b in parsed)
            {
                var a = list.GetMethod("Add").Invoke(assignments, null);
                item.GetProperty("ParameterName").SetValue(a, b.Key);
                item.GetProperty("BindedVariableOrParameterName").SetValue(a, b.Value);
            }
        }
        return th;
    }

    internal static readonly List<Tuple<TaskHost, string, List<string>>> PendingChildChecks = new List<Tuple<TaskHost, string, List<string>>>();

    /// <summary>Errors for Execute Package tasks in this project whose child package or bound parameters do not exist.</summary>
    internal static List<string> CheckChildPackages(Project proj)
    {
        var errors = new List<string>();
        var packages = new Dictionary<string, Package>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<string>();
        foreach (PackageItem pi in proj.PackageItems) { packages[pi.StreamName] = pi.Package; ids.Add(pi.Package.ID); }
        foreach (var c in PendingChildChecks)
        {
            DtsContainer root = c.Item1;
            while (root != null && !(root is Package)) root = root.Parent;
            if (root == null || !ids.Contains(root.ID)) continue;   // a task of another project
            if (!packages.TryGetValue(c.Item2, out var child)) { errors.Add(c.Item1.Name + ": package " + c.Item2 + " is not in the project"); continue; }
            foreach (var prm in c.Item3)
                if (!child.Parameters.Contains(prm))
                    errors.Add(c.Item1.Name + ": " + c.Item2 + " has no parameter " + prm + " (declare it with child.PackageParam(\"" + prm + "\", ...))");
        }
        return errors;
    }

    /// <summary>Package parameter (for a child package run by ExecutePackage, or set per run with /Set). Project parameters
    /// (proj.Param) are usually simpler: every package sees them.</summary>
    public static Parameter PackageParam(this Package p, string name, TypeCode type, object value, bool required = false)
    {
        var prm = p.Parameters.Add(name, type);
        prm.Value = value; prm.Required = required; prm.Sensitive = false;
        return prm;
    }

    /// <summary>Expression Task: evaluates an assignment, e.g. "@[User::Total] = @[User::Total] + @[User::Rows]".</summary>
    public static TaskHost ExpressionTask(this IDTSSequence parent, string name, string expression)
    {
        string id = null;
        foreach (TaskInfo ti in new Application().TaskInfos)
            if (ti.CreationName.StartsWith("Microsoft.SqlServer.Dts.Tasks.ExpressionTask.ExpressionTask,")) { id = ti.CreationName; break; }
        if (id == null) throw new Exception("Expression Task is not installed with this SSIS version");
        var th = (TaskHost)parent.Executables.Add(id);
        th.Name = SafeName(name);
        th.Properties["Expression"].SetValue(th, expression);
        return th;
    }

    /// <summary>For Loop container: init, condition and step are SSIS expressions on variables, e.g.
    /// ForLoop("FLC Batches", "@[User::i] = 0", "@[User::i] < 3", "@[User::i] = @[User::i] + 1"). Add tasks to it like to a package.</summary>
    public static ForLoop ForLoop(this IDTSSequence parent, string name, string init, string condition, string step)
    {
        var loop = (ForLoop)parent.Executables.Add("STOCK:FORLOOP");
        loop.Name = SafeName(name);
        loop.InitExpression = init; loop.EvalExpression = condition; loop.AssignExpression = step;
        return loop;
    }

    /// <summary>Property expression on any task/connection, e.g. .Expr("SqlStatementSource", "...").</summary>
    public static T Expr<T>(this T obj, string property, string expression) where T : IDTSPropertiesProvider
    {
        obj.SetExpression(property, expression); return obj;
    }

    public static Flow DataFlow(this IDTSSequence parent, Package package, string name)
    {
        var th = (TaskHost)parent.Executables.Add("STOCK:PipelineTask");
        th.Name = SafeName(name);
        th.LocaleID = 1033;
        return new Flow { Pipe = (MainPipe)th.InnerObject, Task = th, Package = package };
    }
    public static Flow DataFlow(this Package p, string name) { return DataFlow((IDTSSequence)p, p, name); }

    public static Sequence Sequence(this IDTSSequence parent, string name)
    {
        var s = (Sequence)parent.Executables.Add("STOCK:SEQUENCE"); s.Name = SafeName(name); return s;
    }

    /// <summary>Foreach Loop over the files in a folder. folderExpr is an SSIS expression (e.g. "@[$Project::InboxFolder]"),
    /// fileSpec a mask ("*.csv"), fileVariable a String variable that receives each full path ("User::CurrentFile" - create it
    /// first with p.Var("CurrentFile", "")). Add tasks to the returned loop like to a package: loop.SqlTask(...), loop.DataFlow(p, ...).</summary>
    public static ForEachLoop ForEachFile(this IDTSSequence parent, string name, string folderExpr, string fileSpec, string fileVariable, bool recurse = false)
    {
        var loop = (ForEachLoop)parent.Executables.Add("STOCK:FOREACHLOOP");
        loop.Name = SafeName(name);
        var info = new Application().ForEachEnumeratorInfos["Foreach File Enumerator"];
        var en = info.CreateNew();
        en.Properties["FileSpec"].SetValue(en, fileSpec);
        en.Properties["FileNameRetrieval"].SetValue(en, 0);   // fully qualified path
        en.Properties["Recurse"].SetValue(en, recurse);
        en.SetExpression("Directory", folderExpr);
        loop.ForEachEnumerator = en;
        var map = loop.VariableMappings.Add();
        map.VariableName = fileVariable;
        map.ValueIndex = 0;
        return loop;
    }

    /// <summary>Success constraints a -> b -> c ...</summary>
    public static void Chain(this IDTSSequence parent, params Executable[] steps)
    {
        for (int i = 1; i < steps.Length; i++) parent.PrecedenceConstraints.Add(steps[i - 1], steps[i]).Value = DTSExecResult.Success;
    }

    /// <summary>Conditional constraint: run `to` after `from` succeeds AND the expression is true, e.g. "@[User::Rows] > 0".
    /// afterSuccess: false = the expression alone decides (from may have failed). Several constraints into one task must all
    /// hold (LogicalAnd); set .LogicalAnd = false on them for "any of".</summary>
    public static PrecedenceConstraint When(this IDTSSequence parent, Executable from, Executable to, string expression, bool afterSuccess = true)
    {
        if (string.IsNullOrWhiteSpace(expression)) throw new ArgumentException("When: give an SSIS boolean expression, e.g. \"@[User::Rows] > 0\"");
        var pc = parent.PrecedenceConstraints.Add(from, to);
        pc.Value = DTSExecResult.Success;
        pc.EvalOp = afterSuccess ? DTSPrecedenceEvalOp.ExpressionAndConstraint : DTSPrecedenceEvalOp.Expression;
        pc.Expression = expression;
        return pc;
    }

    /// <summary>Failure constraint: run `to` only when `from` fails (e.g. log the failure). The package still ends with
    /// failure, because the error counts against its MaximumErrorCount (default 1); to let a handled failure end in
    /// success, raise p.MaximumErrorCount above the number of errors the failure raises.</summary>
    public static PrecedenceConstraint OnFailure(this IDTSSequence parent, Executable from, Executable to)
    {
        var pc = parent.PrecedenceConstraints.Add(from, to); pc.Value = DTSExecResult.Failure; return pc;
    }

    /// <summary>Completion constraint: run `to` after `from` whether it succeeded or failed (e.g. clean-up).</summary>
    public static PrecedenceConstraint OnCompletion(this IDTSSequence parent, Executable from, Executable to)
    {
        var pc = parent.PrecedenceConstraints.Add(from, to); pc.Value = DTSExecResult.Completion; return pc;
    }

    // ------------------------------------------------------------------ Execute SQL Task bindings
    // The Execute SQL Task's binding collections are interfaces of an assembly build scripts do not reference: reached by reflection.
    static object SqlTaskObject(TaskHost th, string what)
    {
        var o = th.InnerObject;
        if (o == null || o.GetType().GetProperty("ResultSetBindings") == null)
            throw new ArgumentException(th.Name + ": " + what + " works on an Execute SQL Task (from SqlTask(...))");
        return o;
    }
    static object AddBinding(object task, string collection, string itemInterface, out Type item)
    {
        var list = task.GetType().GetProperty(collection).GetValue(task, null);
        var ilist = Array.Find(list.GetType().GetInterfaces(), i => i.Name == itemInterface + "s");   // IDTSResultBindings, IDTSParameterBindings
        var b = ilist.GetMethod("Add").Invoke(list, null);
        item = Array.Find(b.GetType().GetInterfaces(), i => i.Name == itemInterface);
        return b;
    }
    static void SetResultType(object task, string value)
    {
        var p = task.GetType().GetProperty("ResultSetType");
        p.SetValue(task, Enum.Parse(p.PropertyType, value), null);   // None = 1, SingleRow = 2, Rowset = 3, XML = 4
    }
    static Variable FindVariable(TaskHost th, string name)
    {
        DtsContainer c = th;
        while (c != null)
        {
            Variables vs = c is Package pk ? pk.Variables : c is TaskHost t ? t.Variables : c is Sequence s ? s.Variables
                         : c is ForLoop fl ? fl.Variables : c is ForEachLoop fe ? fe.Variables : null;
            if (vs != null && vs.Contains(name)) return vs[name];
            c = c.Parent;
        }
        throw new ArgumentException(th.Name + ": variable " + name + " not found - create it first (p.Var(\"" + name.Replace("User::", "") + "\", ...))");
    }

    /// <summary>Single-row result set: the columns of the query's first row go into these variables, in column order
    /// ("SELECT LoadedUpTo, LastRun FROM ..." with "User::UpTo", "User::LastRun"). The query must return exactly one row,
    /// and each variable's type must fit its column (int -> Int32 variable, bigint -> Int64, nvarchar -> String, datetime -> DateTime).</summary>
    public static TaskHost ResultTo(this TaskHost sqlTask, params string[] variables)
    {
        if (variables == null || variables.Length == 0) throw new ArgumentException(sqlTask.Name + ": ResultTo needs at least one variable");
        var task = SqlTaskObject(sqlTask, "ResultTo");
        SetResultType(task, "ResultSetType_SingleRow");
        for (int i = 0; i < variables.Length; i++)
        {
            FindVariable(sqlTask, variables[i]);
            var b = AddBinding(task, "ResultSetBindings", "IDTSResultBinding", out var it);
            it.GetProperty("ResultName").SetValue(b, i.ToString(), null);
            it.GetProperty("DtsVariableName").SetValue(b, variables[i], null);
        }
        return sqlTask;
    }

    /// <summary>Full result set into an Object variable (create it with p.Var("Rows", new object())), e.g. for a Foreach ADO loop.</summary>
    public static TaskHost ResultSetTo(this TaskHost sqlTask, string objectVariable)
    {
        var task = SqlTaskObject(sqlTask, "ResultSetTo");
        if (FindVariable(sqlTask, objectVariable).DataType != TypeCode.Object)
            throw new ArgumentException(sqlTask.Name + ": " + objectVariable + " must be an Object variable: p.Var(\"Name\", new object())");
        SetResultType(task, "ResultSetType_Rowset");
        var b = AddBinding(task, "ResultSetBindings", "IDTSResultBinding", out var it);
        it.GetProperty("ResultName").SetValue(b, "0", null);
        it.GetProperty("DtsVariableName").SetValue(b, objectVariable, null);
        return sqlTask;
    }

    /// <summary>Input parameters for the "?" markers of an Execute SQL Task on an OLE DB connection, in order:
    /// SqlTask(..., "UPDATE etl.LoadState SET LoadedUpTo = ? WHERE Feed = ?").SqlParams("User::UpTo", "$Project::Feed").
    /// The OLE DB type comes from each variable's type (Int32, Int64, String, DateTime, Boolean, Double, Decimal).</summary>
    public static TaskHost SqlParams(this TaskHost sqlTask, params string[] variables)
    {
        var task = SqlTaskObject(sqlTask, "SqlParams");
        for (int i = 0; i < variables.Length; i++)
        {
            var v = FindVariable(sqlTask, variables[i]);
            int oleType;
            switch (v.DataType)
            {
                case TypeCode.Int16: oleType = 2; break;
                case TypeCode.Int32: oleType = 3; break;
                case TypeCode.Int64: oleType = 20; break;
                case TypeCode.Boolean: oleType = 11; break;
                case TypeCode.Double: case TypeCode.Single: oleType = 5; break;
                case TypeCode.Decimal: oleType = 131; break;
                case TypeCode.DateTime: oleType = 7; break;     // DATE, as the designer binds DateTime variables (DBTIMESTAMP 135 fails: "Invalid time format")
                case TypeCode.String: oleType = 130; break;     // NVARCHAR
                default: throw new ArgumentException(sqlTask.Name + ": " + variables[i] + " has type " + v.DataType + ", not supported as an Execute SQL parameter");
            }
            var b = AddBinding(task, "ParameterBindings", "IDTSParameterBinding", out var it);
            it.GetProperty("ParameterName").SetValue(b, i.ToString(), null);
            it.GetProperty("DtsVariableName").SetValue(b, variables[i], null);
            var dir = it.GetProperty("ParameterDirection");
            dir.SetValue(b, Enum.Parse(dir.PropertyType, "Input"), null);
            it.GetProperty("DataType").SetValue(b, oleType, null);
            it.GetProperty("ParameterSize").SetValue(b, -1, null);
        }
        return sqlTask;
    }

    // ------------------------------------------------------------------ SSIS expression snippets
    /// <summary>C# text -> SSIS string literal, escaped: Ssis.Str("Report_") gives "Report_" (with the quotes); backslashes and quotes are escaped for you.</summary>
    public static string Str(string text)
    {
        return "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t") + "\"";
    }

    /// <summary>Joins SSIS expression parts with " + ": Ssis.Cat(Ssis.Str("Report_"), Ssis.YyyyMm(d), Ssis.Str(".csv")).</summary>
    public static string Cat(params string[] exprParts) { return string.Join(" + ", exprParts); }

    /// <summary>Folder expression + one backslash + file-name expression, e.g.
    /// Ssis.PathJoin("@[$Project::OutputFolder]", Ssis.Cat(Ssis.Str("Report_"), Ssis.YyyyMm(d), Ssis.Str(".csv"))). No hand-written backslashes needed.</summary>
    public static string PathJoin(string folderExpr, string fileNameExpr) { return Cat(folderExpr, Str("\\"), fileNameExpr); }

    /// <summary>File name (with extension) of a full-path expression, e.g. Ssis.FileName("@[User::File]") gives "orders.csv"
    /// for C:\in\orders.csv, \\srv\share\orders.csv or C:/in/orders.csv. A bare name is returned as is; "" and a path ending
    /// in a separator give "". No conditional: SSIS evaluates both branches of ? : and RIGHT with a negative length fails.</summary>
    public static string FileName(string pathExpr)
    {
        string bs = Str("\\"), q = "REPLACE(" + pathExpr + ", " + Str("/") + ", " + bs + ")";
        // a separator in front guarantees a match, so the length is 0..LEN
        return "RIGHT(" + q + ", FINDSTRING(REVERSE(" + bs + " + " + q + "), " + bs + ", 1) - 1)";
    }

    /// <summary>"yyyyMM" of a date expression, e.g. YyyyMm("@[$Project::RunDate]").</summary>
    public static string YyyyMm(string d) { return "(DT_WSTR,4)YEAR(" + d + ") + RIGHT(\"0\" + (DT_WSTR,2)MONTH(" + d + "), 2)"; }
    /// <summary>"yyyy-MM-dd" of a date expression (safe to embed in SQL as a literal).</summary>
    public static string IsoDate(string d)
    {
        return "(DT_WSTR,4)YEAR(" + d + ") + \"-\" + RIGHT(\"0\" + (DT_WSTR,2)MONTH(" + d + "), 2) + \"-\" + RIGHT(\"0\" + (DT_WSTR,2)DAY(" + d + "), 2)";
    }

    public class Events : DefaultEvents
    {
        public int Errors;
        public override bool OnError(DtsObject source, int errorCode, string subComponent, string description, string helpFile, int helpContext, string idofInterfaceWithError)
        { Errors++; Console.WriteLine("  ERROR " + subComponent + ": " + description.Trim()); return false; }
        public override void OnWarning(DtsObject source, int warningCode, string subComponent, string description, string helpFile, int helpContext, string idofInterfaceWithError)
        { Console.WriteLine("  WARN " + subComponent + ": " + description.Trim()); }
    }
}
