// Example + regression test for file ingestion, more connection types and package orchestration:
// Flat File Source in a Foreach loop with bad rows redirected to an error table, File System Task copy + delete (archive),
// ADO.NET and ODBC sources and destinations, For Loop + Expression Task, Execute Package with a parameter binding.
// Needs SsisCmp_Source, a warehouse database and a 64-bit "ODBC Driver NN for SQL Server"; creates dbo.Kit* tables.
// Run: build.ps1 -Source Build.cs <outDir> <warehouseDb>, then run "Master" with ImportFolder = a folder of *.csv files
// (header Id,Name,Amount,OrderDate) and ArchiveFolder = where processed files go.
using System;
using System.IO;

static class Build
{
    static int Main(string[] args)
    {
        string outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "out");
        string wh = args.Length > 1 ? args[1] : "SsisCmp_WH_Kit";
        var proj = new SsisProject("KitIngest");
        proj.Param("ImportFolder", TypeCode.String, Path.Combine(outDir, "import"));
        proj.Param("ArchiveFolder", TypeCode.String, Path.Combine(outDir, "archive"));
        var dw = proj.OleDb("Warehouse", "localhost", wh);
        var srcAdo = proj.AdoNet("SourceAdo", "localhost", "SsisCmp_Source");
        var srcOdbc = proj.Odbc("SourceOdbc", "localhost", "SsisCmp_Source");   // newest SQL Server ODBC driver
        var dwAdo = proj.AdoNet("WarehouseAdo", "localhost", wh);
        var dwOdbc = proj.Odbc("WarehouseOdbc", "localhost", wh);

        // destination tables must exist while the generator runs (it reads their metadata)
        const string ddl =
            "IF OBJECT_ID('dbo.KitFlat') IS NULL CREATE TABLE dbo.KitFlat (Id int, Name varchar(50), Amount numeric(18,2), OrderDate date, SourceFile varchar(260));" +
            "IF COL_LENGTH('dbo.KitFlat', 'SourceFile') IS NULL ALTER TABLE dbo.KitFlat ADD SourceFile varchar(260);" +
            "IF OBJECT_ID('dbo.KitFlatErrors') IS NULL CREATE TABLE dbo.KitFlatErrors (ErrorCode int, ErrorColumn int, RawRecord varchar(max));" +
            "IF COL_LENGTH('dbo.KitFlatErrors', 'RawRecord') IS NULL ALTER TABLE dbo.KitFlatErrors ADD RawRecord varchar(max);" +
            "IF OBJECT_ID('dbo.KitAdo') IS NULL CREATE TABLE dbo.KitAdo (CustomerID int, TerritoryID int NULL);" +
            "IF OBJECT_ID('dbo.KitOdbc') IS NULL CREATE TABLE dbo.KitOdbc (CustomerID int, TerritoryID int NULL);" +
            "IF OBJECT_ID('dbo.KitRuns') IS NULL CREATE TABLE dbo.KitRuns (Batch int, Kind varchar(10));";
        using (var cn = new System.Data.SqlClient.SqlConnection("Data Source=localhost;Initial Catalog=" + wh + ";Integrated Security=SSPI"))
        { cn.Open(); new System.Data.SqlClient.SqlCommand(ddl, cn).ExecuteNonQuery(); }

        // Child: records which batch it was called with (a package parameter set by the parent)
        var child = proj.Package("Child");
        child.PackageParam("Batch", TypeCode.Int32, 0);
        child.SqlTask("SQL Record batch", dw, "SELECT 1").Expr("SqlStatementSource",
            Ssis.Cat(Ssis.Str("INSERT INTO dbo.KitRuns (Batch, Kind) VALUES ("), "(DT_WSTR,10)@[$Package::Batch]", Ssis.Str(", 'child');")));

        var p = proj.Package("Master");
        p.Var("CurrentFile", "");
        p.ExprVar("ArchiveFolder", "", "@[$Project::ArchiveFolder]");
        p.Var("i", 0);
        p.Var("Total", 0);
        var mk = p.CreateFolder("FST Create archive folder", "User::ArchiveFolder");
        var prep = p.SqlTask("SQL Prepare tables", dw, ddl +
            "TRUNCATE TABLE dbo.KitFlat; TRUNCATE TABLE dbo.KitFlatErrors; TRUNCATE TABLE dbo.KitAdo; TRUNCATE TABLE dbo.KitOdbc; TRUNCATE TABLE dbo.KitRuns;");

        // every *.csv in ImportFolder: load it with its file name (bad rows to an error table), then archive it (copy + delete)
        var loop = p.ForEachFile("FEL Import files", "@[$Project::ImportFolder]", "*.csv", "User::CurrentFile");
        var f = loop.DataFlow(p, "DFT Load file");
        var file = f.FlatFileSource("FFS Orders", "OrdersFile", Path.Combine(outDir, "import", "sample.csv"),
            new[] { "Id:i4", "Name:str(50)", "Amount:numeric(18,2)", "OrderDate:dbdate" }, pathExpression: "@[User::CurrentFile]");
        var bad = f.RedirectErrors(file);
        var named = f.Derived("DER Source file", file.Out(),   // file name only, e.g. good.csv
            new Col("SourceFile", "str(260)", "(DT_STR,260,1252)" + Ssis.FileName("@[User::CurrentFile]")));
        f.OleDbDest("DST KitFlat", named.Out(), dw, "[dbo].[KitFlat]");
        f.OleDbDest("DST KitFlatErrors", bad, dw, "[dbo].[KitFlatErrors]");
        var copy = loop.FileTask("FST Copy to archive", FileOp.CopyFile, "User::CurrentFile", "User::ArchiveFolder");
        var del = loop.FileTask("FST Delete original", FileOp.DeleteFile, "User::CurrentFile");
        loop.Chain(f.Task, copy, del);

        // ADO.NET and ODBC: the same 300 customers through each
        var g = p.DataFlow("DFT ADO NET and ODBC");
        g.AdoNetDest("ADO DST KitAdo", g.AdoNetSource("ADO SRC Customers", srcAdo, "SELECT CustomerID, TerritoryID FROM Sales.Customer").Out(),
                     dwAdo, "\"dbo\".\"KitAdo\"");
        g.OdbcDest("ODBC DST KitOdbc", g.OdbcSource("ODBC SRC Customers", srcOdbc, "SELECT CustomerID, TerritoryID FROM Sales.Customer").Out(),
                   dwOdbc, "dbo.KitOdbc");

        // For Loop i = 0..2: add i to Total (Expression Task) and run Child with Batch = i
        var fl = p.ForLoop("FLC Batches", "@[User::i] = 0", "@[User::i] < 3", "@[User::i] = @[User::i] + 1");
        var add = fl.ExpressionTask("EXP Add to total", "@[User::Total] = @[User::Total] + @[User::i]");
        var run = fl.ExecutePackage("EPT Run child", "Child", "Batch=User::i");
        fl.Chain(add, run);
        var total = p.SqlTask("SQL Record total", dw, "SELECT 1").Expr("SqlStatementSource",
            Ssis.Cat(Ssis.Str("INSERT INTO dbo.KitRuns (Batch, Kind) VALUES ("), "(DT_WSTR,10)@[User::Total]", Ssis.Str(", 'total');")));

        p.Chain(mk, prep, loop, g.Task, fl, total);
        return proj.Save(Path.Combine(outDir, "KitIngest.ispac")) == 0 ? 0 : 2;
    }
}
