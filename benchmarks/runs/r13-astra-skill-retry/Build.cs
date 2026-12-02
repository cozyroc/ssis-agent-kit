using System;
using System.IO;
using Microsoft.SqlServer.Dts.Runtime;

static class Build
{
    const string Warehouse = "SsisCmp_r13retry_astra62low_skill";
    const string Customers = "SELECT CustomerID, AccountNumber, TerritoryID FROM Sales.Customer";

    static string OdbcConnection(string database)
    {
        return "Driver={ODBC Driver 18 for SQL Server};Server=localhost;Database=" + database
            + ";Trusted_Connection=Yes;TrustServerCertificate=Yes;";
    }

    static string LogInsert(string value, string kind)
    {
        return Ssis.Cat(Ssis.Str("INSERT INTO dbo.BatchLog (BatchNo, Kind) VALUES ("),
            "(DT_WSTR,12)" + value, Ssis.Str(", '" + kind + "')"));
    }

    static int Main()
    {
        string incoming = Path.GetFullPath("incoming");
        string archive = Path.GetFullPath("archive");
        Directory.CreateDirectory(incoming);
        string sample = Path.GetFullPath("metadata.csv");
        File.WriteAllText(sample, "OrderID,CustomerName,Amount,OrderDate\r\n");

        var proj = new SsisProject("OrderIngest");
        proj.Param("ImportFolder", TypeCode.String, incoming);
        proj.Param("ArchiveFolder", TypeCode.String, archive);
        var dw = proj.OleDb("Warehouse", "localhost", Warehouse);
        var main = proj.Package("Main");
        var child = proj.Package("Batch");
        child.PackageParam("BatchNo", TypeCode.Int32, 0);
        child.SqlTask("Log batch", dw, "SELECT 1").Expr("SqlStatementSource", LogInsert("@[$Package::BatchNo]", "batch"));

        main.Var("File", sample);
        main.ExprVar("Archive", archive, "@[$Project::ArchiveFolder]");
        main.ExprVar("Filename", "", "RIGHT(@[User::File], FINDSTRING(REVERSE(@[User::File]), "
            + Ssis.Str("\\") + ", 1) - 1)");
        main.Var("BatchNo", 0);
        main.Var("BatchTotal", 0);
        var clear = main.SqlTask("Clear warehouse", dw, "TRUNCATE TABLE dbo.Orders; TRUNCATE TABLE dbo.OrderErrors; "
            + "TRUNCATE TABLE dbo.CustomerAdo; TRUNCATE TABLE dbo.CustomerOdbc; TRUNCATE TABLE dbo.BatchLog;");
        var mkdir = main.CreateFolder("Create archive", "User::Archive");
        var files = main.ForEachFile("Process order files", "@[$Project::ImportFolder]", "*.csv", "User::File");
        var load = files.DataFlow(main, "Load orders");
        var source = load.FlatFileSource("Read order file", "Orders CSV", sample,
            new[]{"OrderID:i4", "NameRaw:str(60)", "Amount:numeric(18,2)", "OrderDate:dbdate"}, pathExpression: "@[User::File]");
        load.OleDbDest("Record invalid orders", load.RedirectErrors(source), dw, "[dbo].[OrderErrors]");
        var orders = load.Derived("Set order name and file", source.Out(),
            new Col("CustomerName", "wstr(60)", "(DT_WSTR,60)NameRaw"),
            new Col("SourceFile", "wstr(260)", "(DT_WSTR,260)@[User::Filename]"));
        load.OleDbDest("Write orders", orders.Out(), dw, "[dbo].[Orders]");
        files.Chain(load.Task, files.FileTask("Archive processed file", FileOp.MoveFile, "User::File", "User::Archive"));

        var ado = main.DataFlow("Copy customers using ADO NET");
        var adoSrc = ado.AdoNetSource("Read customers", proj.AdoNet("ADO Source", "localhost", "SsisCmp_Source"), Customers);
        ado.AdoNetDest("Write customers", adoSrc.Out(), proj.AdoNet("ADO Warehouse", "localhost", Warehouse), "\"dbo\".\"CustomerAdo\"");
        var odbc = main.DataFlow("Copy customers using ODBC");
        var odbcSrc = odbc.OdbcSource("Read customers", proj.Odbc("ODBC Source", OdbcConnection("SsisCmp_Source")), Customers);
        odbc.OdbcDest("Write customers", odbcSrc.Out(), proj.Odbc("ODBC Warehouse", OdbcConnection(Warehouse)), "dbo.CustomerOdbc");

        var batches = main.ForLoop("Run three batches", "@[User::BatchNo] = 1", "@[User::BatchNo] <= 3", "@[User::BatchNo] = @[User::BatchNo] + 1");
        batches.Chain(batches.ExpressionTask("Add batch number", "@[User::BatchTotal] = @[User::BatchTotal] + @[User::BatchNo]"),
            batches.ExecutePackage("Run batch", "Batch", "BatchNo=User::BatchNo"));
        var total = main.SqlTask("Log total", dw, "SELECT 1").Expr("SqlStatementSource", LogInsert("@[User::BatchTotal]", "total"));
        main.Chain(clear, mkdir, files, ado.Task, odbc.Task, batches, total);
        return proj.Save(Path.GetFullPath("OrderIngest.ispac")) == 0 ? 0 : 2;
    }
}
