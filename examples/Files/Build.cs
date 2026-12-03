// Files example + regression test, over the demo data (examples\setup.sql): file ingestion, more connection types, orchestration.
// Flat File Source in a Foreach loop with bad lines redirected to an error table, File System Task copy + delete (move to a
// done folder), ADO.NET and ODBC sources and destinations, For Loop + Expression Task, Execute Package with a parameter binding.
// Needs a 64-bit "ODBC Driver NN for SQL Server"; creates its own ex.* tables.
// Run: build.ps1 -Source Build.cs [outDir] [warehouseDb] -Run Import_Counts -Param "InboxFolder=C:\temp\counts,DoneFolder=C:\temp\done"
// The inbox holds stock-count files *.csv with the header StoreCode,Sku,Counted,CountedOn.
using System;
using System.IO;

static class Build
{
    static int Main(string[] args)
    {
        string outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "out");
        string wh = args.Length > 1 ? args[1] : "SsisKitDemo_DW";

        // destination tables must exist while the generator runs (it reads their metadata)
        const string ddl =
            "IF SCHEMA_ID('ex') IS NULL EXEC('CREATE SCHEMA ex');" +
            "IF OBJECT_ID('ex.StockCount') IS NULL CREATE TABLE ex.StockCount (StoreCode varchar(8), Sku varchar(12), Counted int, CountedOn date, SourceFile varchar(260));" +
            "IF OBJECT_ID('ex.StockCountError') IS NULL CREATE TABLE ex.StockCountError (ErrorCode int, ErrorColumn int, BadLine varchar(max));" +
            "IF OBJECT_ID('ex.StoreAdo') IS NULL CREATE TABLE ex.StoreAdo (StoreID int, City nvarchar(40));" +
            "IF OBJECT_ID('ex.StoreOdbc') IS NULL CREATE TABLE ex.StoreOdbc (StoreID int, City nvarchar(40));" +
            "IF OBJECT_ID('ex.Wave') IS NULL CREATE TABLE ex.Wave (Wave int, Kind varchar(10));";
        using (var cn = new System.Data.SqlClient.SqlConnection("Data Source=localhost;Initial Catalog=" + wh + ";Integrated Security=SSPI"))
        { cn.Open(); new System.Data.SqlClient.SqlCommand(ddl, cn).ExecuteNonQuery(); }

        var proj = new SsisProject("StockCounts");
        proj.Param("InboxFolder", TypeCode.String, Path.Combine(outDir, "inbox"));
        proj.Param("DoneFolder", TypeCode.String, Path.Combine(outDir, "done"));
        var dw = proj.OleDb("Warehouse", "localhost", wh);
        var srcAdo = proj.AdoNet("SourceAdo", "localhost", "SsisKitDemo_Src");
        var srcOdbc = proj.Odbc("SourceOdbc", "localhost", "SsisKitDemo_Src");   // newest SQL Server ODBC driver
        var dwAdo = proj.AdoNet("WarehouseAdo", "localhost", wh);
        var dwOdbc = proj.Odbc("WarehouseOdbc", "localhost", wh);

        // Child: records which wave it was called with (a package parameter set by the parent)
        var child = proj.Package("Restock");
        child.PackageParam("Wave", TypeCode.Int32, 0);
        child.SqlTask("SQL Record wave", dw, "SELECT 1").Expr("SqlStatementSource",
            Ssis.Cat(Ssis.Str("INSERT INTO ex.Wave (Wave, Kind) VALUES ("), "(DT_WSTR,10)@[$Package::Wave]", Ssis.Str(", 'child');")));

        var p = proj.Package("Import_Counts");
        p.Var("CurrentFile", "");
        p.ExprVar("Done", "", "@[$Project::DoneFolder]");
        p.Var("w", 0);
        p.Var("Total", 0);
        var mk = p.CreateFolder("FST Make done folder", "User::Done");
        var prep = p.SqlTask("SQL Clear tables", dw, ddl +
            "TRUNCATE TABLE ex.StockCount; TRUNCATE TABLE ex.StockCountError; TRUNCATE TABLE ex.StoreAdo; TRUNCATE TABLE ex.StoreOdbc; TRUNCATE TABLE ex.Wave;");

        // every *.csv in the inbox: load it with its file name (bad lines to an error table), then move it (copy + delete)
        var loop = p.ForEachFile("FEL Count files", "@[$Project::InboxFolder]", "*.csv", "User::CurrentFile");
        var f = loop.DataFlow(p, "DFT Load counts");
        var file = f.FlatFileSource("FFS Counts", "CountFile", Path.Combine(outDir, "inbox", "sample.csv"),
            new[] { "StoreCode:str(8)", "Sku:str(12)", "Counted:i4", "CountedOn:dbdate" }, pathExpression: "@[User::CurrentFile]");
        var bad = f.RedirectErrors(file, "BadLine");     // the raw line lands in a column named BadLine
        var named = f.Derived("DER Source file", file.Out(),   // file name only, e.g. north.csv
            new Col("SourceFile", "str(260)", "(DT_STR,260,1252)" + Ssis.FileName("@[User::CurrentFile]")));
        f.OleDbDest("DST StockCount", named.Out(), dw, "[ex].[StockCount]");
        f.OleDbDest("DST StockCountError", bad, dw, "[ex].[StockCountError]");
        var copy = loop.FileTask("FST Copy to done", FileOp.CopyFile, "User::CurrentFile", "User::Done");
        var del = loop.FileTask("FST Delete original", FileOp.DeleteFile, "User::CurrentFile");
        loop.Chain(f.Task, copy, del);

        // ADO.NET and ODBC: the same 20 stores through each
        var g = p.DataFlow("DFT ADO NET and ODBC");
        g.AdoNetDest("ADO DST StoreAdo", g.AdoNetSource("ADO SRC Stores", srcAdo, "SELECT StoreID, City FROM shop.Store").Out(),
                     dwAdo, "\"ex\".\"StoreAdo\"");
        g.OdbcDest("ODBC DST StoreOdbc", g.OdbcSource("ODBC SRC Stores", srcOdbc, "SELECT StoreID, City FROM shop.Store").Out(),
                   dwOdbc, "ex.StoreOdbc");

        // For Loop w = 1..3: add w to Total (Expression Task) and run Restock with Wave = w
        var fl = p.ForLoop("FLC Waves", "@[User::w] = 1", "@[User::w] <= 3", "@[User::w] = @[User::w] + 1");
        var add = fl.ExpressionTask("EXP Add to total", "@[User::Total] = @[User::Total] + @[User::w]");
        var run = fl.ExecutePackage("EPT Run restock", "Restock", "Wave=User::w");
        fl.Chain(add, run);
        var total = p.SqlTask("SQL Record total", dw, "SELECT 1").Expr("SqlStatementSource",
            Ssis.Cat(Ssis.Str("INSERT INTO ex.Wave (Wave, Kind) VALUES ("), "(DT_WSTR,10)@[User::Total]", Ssis.Str(", 'total');")));

        p.Chain(mk, prep, loop, g.Task, fl, total);
        return proj.Save(Path.Combine(outDir, "StockCounts.ispac")) == 0 ? 0 : 2;
    }
}
