using System;
using System.IO;
using Microsoft.SqlServer.Dts.Runtime;

internal static class Build
{
    private const string Warehouse = "SsisCmp_r13_sol62low_mcp";
    private const string Customers = "SELECT CustomerID, AccountNumber, TerritoryID FROM Sales.Customer";

    private static int Main(string[] args)
    {
        string root = Directory.GetCurrentDirectory();
        string import = Path.Combine(root, "import");
        string archive = Path.Combine(root, "archive");
        Directory.CreateDirectory(import);

        var project = new SsisProject("OrderIngest");
        project.Param("ImportFolder", TypeCode.String, import);
        project.Param("ArchiveFolder", TypeCode.String, archive);
        var warehouse = project.OleDb("Warehouse", "localhost", Warehouse);
        var adoSource = project.AdoNet("Source ADO", "localhost", "SsisCmp_Source");
        var adoTarget = project.AdoNet("Warehouse ADO", "localhost", Warehouse);
        const string odbc = "Driver={ODBC Driver 18 for SQL Server};Server=localhost;Trusted_Connection=Yes;TrustServerCertificate=Yes;Database=";
        var odbcSource = project.Odbc("Source ODBC", odbc + "SsisCmp_Source;");
        var odbcTarget = project.Odbc("Warehouse ODBC", odbc + Warehouse + ";");

        var main = project.Package("Main");
        var child = project.Package("Batch");
        child.PackageParam("BatchNo", TypeCode.Int32, 0);
        child.SqlTask("Log batch", warehouse, "SELECT 1").Expr("SqlStatementSource",
            Ssis.Cat(Ssis.Str("INSERT dbo.BatchLog (BatchNo, Kind) VALUES ("),
                "(DT_WSTR,12)@[$Package::BatchNo]", Ssis.Str(", 'batch');")));

        main.Var("File", "");
        main.Var("BatchNo", 1);
        main.Var("BatchTotal", 0);
        main.ExprVar("Archive", archive, "@[$Project::ArchiveFolder]");
        string slash = Ssis.Str(@"\");
        main.ExprVar("FileName", "", "TOKEN(@[User::File], " + slash +
            ", TOKENCOUNT(@[User::File], " + slash + "))");

        var clear = main.SqlTask("Clear warehouse tables", warehouse,
            "TRUNCATE TABLE dbo.Orders; TRUNCATE TABLE dbo.OrderErrors; " +
            "TRUNCATE TABLE dbo.CustomerAdo; TRUNCATE TABLE dbo.CustomerOdbc; TRUNCATE TABLE dbo.BatchLog;");
        var create = main.CreateFolder("Create archive folder", "User::Archive");
        var files = main.ForEachFile("For each CSV", "@[$Project::ImportFolder]", "*.csv", "User::File");
        var orders = files.DataFlow(main, "Load order file");
        var csv = orders.FlatFileSource("Read order CSV", "Order CSV", Path.Combine(import, "orders.csv"),
            new[] { "OrderID:i4", "CustomerNameRaw:str(60)", "Amount:numeric(18,2)", "OrderDate:dbdate" },
            pathExpression: "@[User::File]", emptyAsNull: false);
        var rejects = orders.RedirectErrors(csv);
        var formatted = orders.Derived("Set customer name and source file", csv.Out(),
            new Col("CustomerName", "wstr(60)", "(DT_WSTR,60)CustomerNameRaw"),
            new Col("SourceFile", "wstr(260)", "(DT_WSTR,260)@[User::FileName]"));
        orders.OleDbDest("Insert orders", formatted.Out(), warehouse, "[dbo].[Orders]");
        orders.OleDbDest("Insert order errors", rejects, warehouse, "[dbo].[OrderErrors]");
        var move = files.FileTask("Archive order CSV", FileOp.MoveFile, "User::File", "User::Archive", overwrite: true);
        files.Chain(orders.Task, move);

        var ado = main.DataFlow("Copy customers through ADO NET");
        var adoCustomers = ado.AdoNetSource("Read customers through ADO NET", adoSource, Customers);
        ado.AdoNetDest("Insert customers through ADO NET", adoCustomers.Out(), adoTarget, "\"dbo\".\"CustomerAdo\"");
        var driver = main.DataFlow("Copy customers through ODBC");
        var driverCustomers = driver.OdbcSource("Read customers through ODBC", odbcSource, Customers);
        driver.OdbcDest("Insert customers through ODBC", driverCustomers.Out(), odbcTarget, "dbo.CustomerOdbc");

        var batches = main.ForLoop("For each batch", "@[User::BatchNo] = 1",
            "@[User::BatchNo] <= 3", "@[User::BatchNo] = @[User::BatchNo] + 1");
        var add = batches.ExpressionTask("Add batch number", "@[User::BatchTotal] = @[User::BatchTotal] + @[User::BatchNo]");
        var run = batches.ExecutePackage("Run Batch", "Batch", "BatchNo=User::BatchNo");
        batches.Chain(add, run);
        var total = main.SqlTask("Log batch total", warehouse, "SELECT 1").Expr("SqlStatementSource",
            Ssis.Cat(Ssis.Str("INSERT dbo.BatchLog (BatchNo, Kind) VALUES ("),
                "(DT_WSTR,12)@[User::BatchTotal]", Ssis.Str(", 'total');")));
        main.Chain(clear, create, files, ado.Task, driver.Task, batches, total);

        return project.Save(Path.Combine(root, "OrderIngest.ispac")) == 0 ? 0 : 2;
    }
}

