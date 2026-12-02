using System;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.SqlServer.Dts.Runtime;
using Microsoft.SqlServer.Dts.Pipeline;
using Microsoft.SqlServer.Dts.Pipeline.Wrapper;
using RW = Microsoft.SqlServer.Dts.Runtime.Wrapper;
using DT = Microsoft.SqlServer.Dts.Runtime.Wrapper.DataType;

internal static class Build
{
    private const string LoadDate = "@[$Project::LoadDate]";
    private const string DateText = "(DT_WSTR,10)(DT_DBDATE)" + LoadDate;
    private const string MonthText = "(DT_WSTR,4)YEAR(" + LoadDate
        + ") + RIGHT(\"0\" + (DT_WSTR,2)MONTH(" + LoadDate + "),2)";
    private const string SalesQuery = "SELECT CustomerID, TotalDue FROM Sales.SalesOrderHeader";
    private const string Header = "TerritoryID,CustomerType,OrderCount,TotalDue,AvgOrderValue,SalesBand";
    private const string SqlTaskClass = "STOCK:SQLTask";

    [STAThread]
    private static int Main()
    {
        try
        {
            string folder = Path.Combine(Directory.GetCurrentDirectory(), "out");
            Directory.CreateDirectory(folder);
            using (var project = Project.CreateProject())
            {
                project.Name = "CustomerSales";
                project.TargetServerVersion = DTSTargetServerVersion.SQLServer2025;
                project.ProtectionLevel = DTSProtectionLevel.DontSaveSensitive;
                project.Parameters.Add("LoadDate", TypeCode.DateTime).Value = new DateTime(2026, 11, 1);
                project.Parameters.Add("ExportFolder", TypeCode.String).Value = folder;
                var source = Database(project, "Source", "SsisCmp_Source");
                var warehouse = Database(project, "Warehouse", "SsisCmp_R2_SolPlain");
                BuildStage(NewPackage(project, "Stg_Customer"), source, warehouse);
                BuildExport(NewPackage(project, "Export_TerritorySales"), source, warehouse, folder);
                project.SaveAs("CustomerSales.ispac");
            }
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            return 1;
        }
    }

    private static ConnectionManager Database(Project project, string name, string database)
    {
        var cm = project.ConnectionManagerItems.Add("OLEDB", name + ".conmgr").ConnectionManager;
        cm.Name = name;
        cm.ConnectionString = "Data Source=localhost;Initial Catalog=" + database
            + ";Provider=MSOLEDBSQL;Integrated Security=SSPI;TrustServerCertificate=True;";
        return cm;
    }

    private static Package NewPackage(Project project, string name)
    {
        var package = new Package { Name = name, LocaleID = 1033, ProtectionLevel = DTSProtectionLevel.DontSaveSensitive };
        project.PackageItems.Add(package, name + ".dtsx");
        project.PackageItems[name + ".dtsx"].EntryPoint = true;
        package.Variables.Add("RowsLoaded", false, "User", 0);
        package.Variables.Add("RowsRejected", false, "User", 0);
        return package;
    }

    private static TaskHost Sql(Package p, ConnectionManager cm, string name, string sql)
    {
        var host = (TaskHost)p.Executables.Add(SqlTaskClass);
        host.Name = name;
        host.Properties["Connection"].SetValue(host, cm.ID);
        host.Properties["SqlStatementSource"].SetValue(host, sql);
        return host;
    }

    private static TaskHost Flow(Package p, string name)
    {
        var host = (TaskHost)p.Executables.Add("SSIS.Pipeline.9");
        host.Name = name;
        host.DelayValidation = true;
        return host;
    }

    private static void LogRun(Package p, ConnectionManager warehouse, TaskHost flow)
    {
        var log = Sql(p, warehouse, "Log package run", "SELECT 1;");
        log.DelayValidation = true;
        log.SetExpression("SqlStatementSource",
            "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\""
            + " + REPLACE(@[System::PackageName], \"'\", \"''\") + \"', '\" + " + DateText
            + " + \"', \" + (DT_WSTR,12)@[User::RowsLoaded] + \", \" + (DT_WSTR,12)@[User::RowsRejected] + \");\"");
        p.PrecedenceConstraints.Add(flow, log);
    }

    private sealed class Component
    {
        public readonly IDTSComponentMetaData100 Meta;
        public readonly CManagedComponentWrapper Design;

        public Component(MainPipe flow, string type, string name)
        {
            Meta = flow.ComponentMetaDataCollection.New();
            Meta.ComponentClassID = "Microsoft." + type;
            Design = Meta.Instantiate();
            Design.ProvideComponentProperties();
            Meta.Name = name;
        }

        public IDTSInput100 Input { get { return Meta.InputCollection[0]; } }
        public IDTSOutput100 Output { get { return Meta.OutputCollection[0]; } }

        public void Set(string name, object value)
        {
            Design.SetComponentProperty(name, value);
        }

        public void Connect(ConnectionManager manager)
        {
            var runtimeConnection = Meta.RuntimeConnectionCollection[0];
            runtimeConnection.ConnectionManager = DtsConvert.GetExtendedInterface(manager);
            runtimeConnection.ConnectionManagerID = manager.ID;
        }

        public void Refresh()
        {
            Design.AcquireConnections(null);
            try { Design.ReinitializeMetaData(); }
            finally { Design.ReleaseConnections(); }
        }

        public IDTSVirtualInputColumn100 VirtualColumn(string name)
        {
            return Input.GetVirtualInput().VirtualInputColumnCollection[name];
        }

        public IDTSInputColumn100 Read(string name)
        {
            var input = Input;
            var view = input.GetVirtualInput();
            int lineage = view.VirtualInputColumnCollection[name].LineageID;
            foreach (IDTSInputColumn100 existing in Input.InputColumnCollection)
                if (existing.LineageID == lineage) return existing;
            return Design.SetUsageType(input.ID, view, lineage, DTSUsageType.UT_READONLY);
        }

        public void Derive(string name, DT type, int length, string expression, int precision = 0, int scale = 0)
        {
            var col = Design.InsertOutputColumnAt(Output.ID, Output.OutputColumnCollection.Count, name, "");
            Design.SetOutputColumnDataTypeProperties(Output.ID, col.ID, type, length, precision, scale, 0);
            string lineage = Regex.Replace(expression, @"\{(\w+)\}", m => "#" + Read(m.Groups[1].Value).LineageID);
            col.CustomPropertyCollection["Expression"].Value = lineage;
            col.CustomPropertyCollection["FriendlyExpression"].Value = Regex.Replace(expression, @"\{(\w+)\}", "$1");
        }
    }

    private static void Link(MainPipe flow, IDTSOutput100 from, Component to)
    {
        flow.PathCollection.New().AttachPathAndPropagateNotifications(from, to.Input);
    }

    private static Component Source(MainPipe flow, ConnectionManager connection, string name, string sql)
    {
        var source = new Component(flow, "OLEDBSource", name);
        source.Connect(connection);
        source.Set("AccessMode", 2); // SQL command
        source.Set("SqlCommand", sql);
        source.Refresh();
        return source;
    }

    private static Component Count(MainPipe flow, IDTSOutput100 output, string variable)
    {
        var count = new Component(flow, "RowCount", "Count " + variable);
        count.Set("VariableName", "User::" + variable);
        Link(flow, output, count);
        return count;
    }

    private static void Map(Component destination, string[] columns)
    {
        foreach (string name in columns)
        {
            var inputColumn = destination.Read(name);
            var externalColumn = destination.Input.ExternalMetadataColumnCollection[name];
            destination.Design.MapInputColumn(destination.Input.ID, inputColumn.ID, externalColumn.ID);
        }
    }

    private static void WarehouseDestination(MainPipe flow, IDTSOutput100 output, ConnectionManager warehouse,
        string table, params string[] columns)
    {
        var destination = new Component(flow, "OLEDBDestination", "Write " + table.Replace("[", "").Replace("]", "").Replace(".", " "));
        destination.Connect(warehouse);
        destination.Set("AccessMode", 3); // Table or view, fast load
        destination.Set("OpenRowset", table);
        Link(flow, output, destination);
        destination.Refresh();
        Map(destination, columns);
    }

    private static void BuildStage(Package package, ConnectionManager source, ConnectionManager warehouse)
    {
        var clear = Sql(package, warehouse, "Clear staging tables",
            "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");
        var host = Flow(package, "Stage customers");
        package.PrecedenceConstraints.Add(clear, host);
        var flow = (MainPipe)host.InnerObject;
        var customers = Source(flow, source, "Read customers",
            @"SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID, p.FirstName, p.LastName, e.EmailAddress
              FROM Sales.Customer AS c JOIN Person.Person AS p ON c.PersonID = p.BusinessEntityID
              LEFT JOIN Person.EmailAddress AS e ON p.BusinessEntityID = e.BusinessEntityID;");
        var fields = new Component(flow, "DerivedColumn", "Derive customer fields");
        Link(flow, customers.Output, fields);
        fields.Derive("FullName", DT.DT_WSTR, 110, "(DT_WSTR,110)(UPPER(TRIM({LastName})) + \", \" + TRIM({FirstName}))");
        fields.Derive("CustomerType", DT.DT_WSTR, 10, "(DT_WSTR,10)(ISNULL({StoreID}) ? \"Individual\" : \"Store\")");
        fields.Derive("EmailDomain", DT.DT_WSTR, 50, "(DT_WSTR,50)(ISNULL({EmailAddress}) ? \"(none)\" : "
            + "LOWER(SUBSTRING({EmailAddress}, FINDSTRING({EmailAddress}, \"@\", 1) + 1, 50)))");
        fields.Derive("LoadDate", DT.DT_DBDATE, 0, "(DT_DBDATE)" + LoadDate);
        fields.Derive("RejectReason", DT.DT_WSTR, 50, "(DT_WSTR,50)\"Missing TerritoryID\"");

        var split = new Component(flow, "ConditionalSplit", "Check territory");
        Link(flow, fields.Output, split);
        var accepted = split.Output;
        accepted.Name = "Present territory";
        var rejected = split.Design.InsertOutput(DTSInsertPlacement.IP_BEFORE, accepted.ID);
        rejected.Name = "Missing territory";
        int territory = split.Read("TerritoryID").LineageID;
        rejected.CustomPropertyCollection["Expression"].Value = "ISNULL(#" + territory + ")";
        rejected.CustomPropertyCollection["FriendlyExpression"].Value = "ISNULL(TerritoryID)";
        rejected.CustomPropertyCollection["EvaluationOrder"].Value = 0;

        WarehouseDestination(flow, Count(flow, accepted, "RowsLoaded").Output, warehouse, "[stg].[Customer]",
            "CustomerID", "AccountNumber", "FullName", "CustomerType", "TerritoryID", "EmailDomain", "LoadDate");
        WarehouseDestination(flow, Count(flow, rejected, "RowsRejected").Output, warehouse, "[stg].[CustomerReject]",
            "CustomerID", "RejectReason", "LoadDate");
        LogRun(package, warehouse, host);
    }

    private static void BuildExport(Package package, ConnectionManager source, ConnectionManager warehouse, string folder)
    {
        string file = Path.Combine(folder, "TerritorySales_202611.csv");
        var fileVariable = package.Variables.Add("ExportFile", false, "User", file);
        fileVariable.Expression = "TRIM(@[$Project::ExportFolder]) + \"\\\\TerritorySales_\" + "
            + MonthText + " + \".csv\"";
        fileVariable.EvaluateAsExpression = true;
        var query = package.Variables.Add("MonthlySalesQuery", false, "User", SalesQuery);
        const string monthStart = "DATEFROMPARTS(";
        query.Expression = "\"" + SalesQuery + " WHERE OrderDate >= " + monthStart
            + "\" + (DT_WSTR,4)YEAR(" + LoadDate + ") + \",\" + (DT_WSTR,2)MONTH(" + LoadDate
            + ") + \",1) AND OrderDate < DATEADD(month,1," + monthStart
            + "\" + (DT_WSTR,4)YEAR(" + LoadDate + ") + \",\" + (DT_WSTR,2)MONTH(" + LoadDate + ") + \",1));\"";
        query.EvaluateAsExpression = true;

        var host = Flow(package, "Summarize monthly sales");
        var flow = (MainPipe)host.InnerObject;
        var orders = Source(flow, source, "Read monthly orders", SalesQuery);
        orders.Set("SqlCommandVariable", "User::MonthlySalesQuery");
        orders.Set("AccessMode", 3); // SQL command from variable

        var lookup = new Component(flow, "Lookup", "Find staged customer");
        lookup.Connect(warehouse);
        lookup.Set("SqlCommand", "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer;");
        lookup.Set("NoMatchBehavior", 1); // Send missing keys to the no-match output
        Link(flow, orders.Output, lookup);
        lookup.Refresh();
        var key = lookup.Read("CustomerID");
        lookup.Design.SetInputColumnProperty(lookup.Input.ID, key.ID, "JoinToReferenceColumn", "CustomerID");
        LookupColumn(lookup, "TerritoryID");
        LookupColumn(lookup, "CustomerType");
        Count(flow, lookup.Meta.OutputCollection[1], "RowsRejected");

        var aggregate = new Component(flow, "Aggregate", "Summarize by territory and customer type");
        Link(flow, lookup.Output, aggregate);
        Aggregate(aggregate, "TerritoryID", "TerritoryID", 0);
        Aggregate(aggregate, "CustomerType", "CustomerType", 0);
        Aggregate(aggregate, "OrderCount", null, 2);
        Aggregate(aggregate, "TotalDue", "TotalDue", 4);

        var metrics = new Component(flow, "DerivedColumn", "Derive sales metrics");
        Link(flow, aggregate.Output, metrics);
        metrics.Derive("AvgOrderValue", DT.DT_NUMERIC, 0,
            "(DT_NUMERIC,19,2)ROUND((DT_R8){TotalDue} / (DT_R8){OrderCount}, 2)", 19, 2);
        metrics.Derive("SalesBand", DT.DT_WSTR, 6, "(DT_WSTR,6)({TotalDue} >= 50000 ? \"High\" : \"Normal\")");

        var sort = new Component(flow, "Sort", "Sort by territory and customer type");
        Link(flow, metrics.Output, sort);
        string[] names = Header.Split(',');
        foreach (string name in names) sort.Read(name);
        SortKey(sort, "TerritoryID", 1);
        SortKey(sort, "CustomerType", 2);
        var count = Count(flow, sort.Output, "RowsLoaded");

        var destination = new Component(flow, "FlatFileDestination", "Write sales CSV");
        destination.Connect(FlatFile(package, file, count, names));

        destination.Set("Overwrite", true);
        Link(flow, count.Output, destination);
        destination.Refresh();
        Map(destination, names);
        LogRun(package, warehouse, host);
    }

    private static void LookupColumn(Component lookup, string name)
    {
        var col = lookup.Design.InsertOutputColumnAt(lookup.Output.ID, lookup.Output.OutputColumnCollection.Count, name, "");
        lookup.Design.SetOutputColumnProperty(lookup.Output.ID, col.ID, "CopyFromReferenceColumn", name);
    }

    private static void Aggregate(Component aggregate, string name, string source, int operation)
    {

        var output = aggregate.Output;
        var col = aggregate.Design.InsertOutputColumnAt(output.ID, output.OutputColumnCollection.Count, name, "");
        if (source != null)
            aggregate.Design.SetOutputColumnProperty(output.ID, col.ID, "AggregationColumnId", aggregate.Read(source).LineageID);
        aggregate.Design.SetOutputColumnProperty(output.ID, col.ID, "AggregationType", operation);
    }

    private static void SortKey(Component sort, string name, int position)
    {
        sort.Design.SetInputColumnProperty(sort.Input.ID, sort.Read(name).ID, "NewSortKeyPosition", position);
    }

    private static ConnectionManager FlatFile(Package package, string file, Component count, string[] names)
    {
        var manager = package.Connections.Add("FLATFILE");
        manager.Name = "Territory sales CSV";
        manager.ConnectionString = file;
        var format = (RW.IDTSConnectionManagerFlatFile100)manager.InnerObject;
        format.Format = "Delimited";
        format.CodePage = 65001;
        format.LocaleID = 1033;
        format.ColumnNamesInFirstDataRow = true;
        format.TextQualifier = "<none>";
        format.HeaderRowDelimiter = "\r\n";
        for (int i = 0; i < names.Length; i++)
        {
            var input = count.VirtualColumn(names[i]);
            var column = format.Columns.Add();
            ((RW.IDTSName100)column).Name = names[i];
            column.ColumnType = "Delimited";
            column.ColumnDelimiter = i == names.Length - 1 ? "\r\n" : ",";
            column.DataType = input.DataType;
            column.MaximumWidth = input.Length;
            column.DataPrecision = input.Precision;
            column.DataScale = input.Scale;
        }
        manager.SetExpression("ConnectionString", "@[User::ExportFile]");
        return manager;
    }
}




