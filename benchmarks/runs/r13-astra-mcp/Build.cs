using System;
using System.IO;

class Build
{
    const string Warehouse = "SsisCmp_r13_astra62low_mcp";
    const string Source = "SsisCmp_Source";

    static string OdbcConnection(string database)
    {
        return "Driver={ODBC Driver 18 for SQL Server};Server=localhost;Database=" + database
            + ";Trusted_Connection=Yes;TrustServerCertificate=Yes;";
    }

    static string LogExpression(string variable, string kind)
    {
        return Ssis.Cat(Ssis.Str("INSERT INTO dbo.BatchLog (BatchNo, Kind) VALUES ("),
            "(DT_WSTR,12)@[" + variable + "]", Ssis.Str(", '" + kind + "')"));
    }

    static int Main(string[] args)
    {
        string root = Path.GetDirectoryName(typeof(Build).Assembly.Location);
        if (args.Length > 0) root = args[0];
        string inbox = Path.Combine(root, "import");
        string archive = Path.Combine(root, "archive");
        Directory.CreateDirectory(inbox);
        var proj = new SsisProject("OrderIngest");
        proj.Param("ImportFolder", TypeCode.String, inbox);
        proj.Param("ArchiveFolder", TypeCode.String, archive);
        var dw = proj.OleDb("Warehouse", "localhost", Warehouse);
        var main = proj.Package("Main");
        var child = proj.Package("Batch");
        child.PackageParam("BatchNo", TypeCode.Int32, 0);
        child.SqlTask("Log batch", dw, "SELECT 1").Expr("SqlStatementSource", LogExpression("$Package::BatchNo", "batch"));

        var clear = main.SqlTask("Clear warehouse", dw,
            "TRUNCATE TABLE dbo.Orders; TRUNCATE TABLE dbo.OrderErrors; TRUNCATE TABLE dbo.CustomerAdo; "
            + "TRUNCATE TABLE dbo.CustomerOdbc; TRUNCATE TABLE dbo.BatchLog;");
        main.ExprVar("Archive", archive, "@[$Project::ArchiveFolder]");
        var makeArchive = main.CreateFolder("Create archive", "User::Archive");
        string sample = Path.Combine(root, "layout.csv");
        File.WriteAllText(sample, "OrderID,CustomerName,Amount,OrderDate\r\n");
        main.Var("File", sample);
        string file = "@[User::File]";
        main.ExprVar("FileName", "", "RIGHT(" + file + ",FINDSTRING(REVERSE(" + file + "),"
            + Ssis.Str("\\") + ",1)-1)");
        var files = main.ForEachFile("Process order files", "@[$Project::ImportFolder]", "*.csv", "User::File");
        var load = files.DataFlow(main, "Load orders");
        var rows = load.FlatFileSource("Read order rows", "Order file", sample,
            new[]{"OrderID:i4", "NameRaw:str(60)", "Amount:numeric(18,2)", "OrderDate:dbdate"}, pathExpression: file);
        load.OleDbDest("Record invalid orders", load.RedirectErrors(rows), dw, "[dbo].[OrderErrors]");
        var good = load.Derived("Set order name and file", rows.Out(),
            new Col("CustomerName", "wstr(60)", "(DT_WSTR,60)NameRaw"),
            new Col("SourceFile", "wstr(260)", "(DT_WSTR,260)@[User::FileName]"));
        load.OleDbDest("Save orders", good.Out(), dw, "[dbo].[Orders]");
        files.Chain(load.Task, files.FileTask("Archive file", FileOp.MoveFile, "User::File", "User::Archive"));

        const string query = "SELECT CustomerID, AccountNumber, TerritoryID FROM Sales.Customer";
        var ado = main.DataFlow("Copy customers with ADO NET");
        var customers = ado.AdoNetSource("Read customers", proj.AdoNet("ADO Source", "localhost", Source), query);
        ado.AdoNetDest("Save customers", customers.Out(), proj.AdoNet("ADO Warehouse", "localhost", Warehouse), "\"dbo\".\"CustomerAdo\"");
        var odbc = main.DataFlow("Copy customers with ODBC");
        var odbcRows = odbc.OdbcSource("Read customers", proj.Odbc("ODBC Source", OdbcConnection(Source)), query);
        odbc.OdbcDest("Save customers", odbcRows.Out(), proj.Odbc("ODBC Warehouse", OdbcConnection(Warehouse)), "dbo.CustomerOdbc");

        main.Var("BatchNo", 0);
        main.Var("BatchTotal", 0);
        var batches = main.ForLoop("Process batches", "@[User::BatchNo] = 1", "@[User::BatchNo] <= 3", "@[User::BatchNo] = @[User::BatchNo] + 1");
        batches.Chain(batches.ExpressionTask("Add batch number", "@[User::BatchTotal] = @[User::BatchTotal] + @[User::BatchNo]"),
            batches.ExecutePackage("Run batch", "Batch", "BatchNo=User::BatchNo"));
        var total = main.SqlTask("Log total", dw, "SELECT 1").Expr("SqlStatementSource", LogExpression("User::BatchTotal", "total"));
        main.Chain(clear, makeArchive, files, ado.Task, odbc.Task, batches, total);
        return proj.Save(Path.Combine(root, "OrderIngest.ispac")) == 0 ? 0 : 2;
    }
}
