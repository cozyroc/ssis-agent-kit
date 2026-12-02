using System;
using System.IO;

static class Build
{
    static int Main()
    {
        const string server = "localhost";
        const string source = "SsisCmp_Source";
        const string warehouse = "SsisCmp_r13_sol62low_skill";
        const string customers = "SELECT CustomerID, AccountNumber, TerritoryID FROM Sales.Customer";
        string root = Directory.GetCurrentDirectory();
        string import = Path.Combine(root, "smoke", "import");
        var project = new SsisProject("OrderIngest");
        project.Param("ImportFolder", TypeCode.String, import);
        project.Param("ArchiveFolder", TypeCode.String, Path.Combine(root, "smoke", "archive"));
        var dw = project.OleDb("Warehouse", server, warehouse);
        var adoSource = project.AdoNet("Customer Source ADO", server, source);
        var adoWarehouse = project.AdoNet("Warehouse ADO", server, warehouse);
        var odbcSource = project.Odbc("Customer Source ODBC", OdbcConnection(source));
        var odbcWarehouse = project.Odbc("Warehouse ODBC", OdbcConnection(warehouse));

        var main = project.Package("Main");
        main.Var("File", "");
        main.Var("BatchNo", 1);
        main.Var("BatchTotal", 0);
        main.ExprVar("ArchiveFolder", "", "@[$Project::ArchiveFolder]");
        string path = "@[User::File]";
        string separator = Ssis.Str(@"\");
        string fileName = "TOKEN(" + path + ", " + separator + ", TOKENCOUNT(" + path + ", " + separator + "))";
        main.ExprVar("SourceFile", "", "LEN(" + path + ") == 0 ? " + Ssis.Str("") + " : " + fileName);

        var clear = main.SqlTask("Clear warehouse tables", dw, @"
TRUNCATE TABLE dbo.Orders;
TRUNCATE TABLE dbo.OrderErrors;
TRUNCATE TABLE dbo.CustomerAdo;
TRUNCATE TABLE dbo.CustomerOdbc;
TRUNCATE TABLE dbo.BatchLog;");
        var archive = main.CreateFolder("Create archive folder", "User::ArchiveFolder");
        var files = main.ForEachFile("For each order CSV", "@[$Project::ImportFolder]", "*.csv", "User::File");
        var orders = files.DataFlow(main, "Load order file");
        var csv = orders.FlatFileSource("Read order CSV", "Order CSV", Path.Combine(import, "sample.csv"),
            new[] { "OrderID:i4", "CustomerNameRaw:str(60)", "Amount:numeric(18,2)", "OrderDate:dbdate" },
            pathExpression: path, emptyAsNull: false);
        var rejected = orders.RedirectErrors(csv);
        var enriched = orders.Derived("Set customer name and source file", csv.Out(),
            new Col("CustomerName", "wstr(60)", "(DT_WSTR,60)CustomerNameRaw"),
            new Col("SourceFile", "wstr(260)", "(DT_WSTR,260)@[User::SourceFile]"));
        orders.OleDbDest("Insert orders", enriched.Out(), dw, "[dbo].[Orders]");
        orders.OleDbDest("Insert rejected records", rejected, dw, "[dbo].[OrderErrors]");
        var move = files.FileTask("Archive processed file", FileOp.MoveFile, "User::File", "User::ArchiveFolder", overwrite: true);
        files.Chain(orders.Task, move);

        var ado = main.DataFlow("Copy customers through ADO NET");
        var adoRows = ado.AdoNetSource("Read customers ADO", adoSource, customers);
        ado.AdoNetDest("Insert customers ADO", adoRows.Out(), adoWarehouse, "\"dbo\".\"CustomerAdo\"");

        var odbc = main.DataFlow("Copy customers through ODBC");
        var odbcRows = odbc.OdbcSource("Read customers ODBC", odbcSource, customers);
        odbc.OdbcDest("Insert customers ODBC", odbcRows.Out(), odbcWarehouse, "dbo.CustomerOdbc");

        var batch = project.Package("Batch");
        batch.PackageParam("BatchNo", TypeCode.Int32, 0);
        batch.SqlTask("Insert batch row", dw, "SELECT 1").Expr("SqlStatementSource",
            Ssis.Cat(Ssis.Str("INSERT dbo.BatchLog (BatchNo, Kind) VALUES ("), "(DT_WSTR,12)@[$Package::BatchNo]", Ssis.Str(", 'batch');")));

        var batches = main.ForLoop("Run three batches", "@[User::BatchNo] = 1",
            "@[User::BatchNo] <= 3", "@[User::BatchNo] = @[User::BatchNo] + 1");
        var add = batches.ExpressionTask("Add batch number to total", "@[User::BatchTotal] = @[User::BatchTotal] + @[User::BatchNo]");
        var execute = batches.ExecutePackage("Run batch package", "Batch", "BatchNo=User::BatchNo");
        batches.Chain(add, execute);
        var total = main.SqlTask("Insert batch total", dw, "SELECT 1").Expr("SqlStatementSource",
            Ssis.Cat(Ssis.Str("INSERT dbo.BatchLog (BatchNo, Kind) VALUES ("), "(DT_WSTR,12)@[User::BatchTotal]", Ssis.Str(", 'total');")));

        main.Chain(clear, archive, files, ado.Task, odbc.Task, batches, total);
        return project.Save(Path.Combine(root, "OrderIngest.ispac")) == 0 ? 0 : 2;
    }

    static string OdbcConnection(string database)
    {
        return "Driver={ODBC Driver 18 for SQL Server};Server=localhost;Database=" + database +
            ";Trusted_Connection=Yes;TrustServerCertificate=Yes;";
    }
}
