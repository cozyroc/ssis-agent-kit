using System;
using System.IO;
static class Build
{
    static int Main(string[] args)
    {
        string outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "out");
        string wh = args.Length > 1 ? args[1] : "SsisCmp_r13_sonnet55low_skill";
        var proj = new SsisProject("OrderIngest");
        proj.Param("ImportFolder", TypeCode.String, @"<bench>\r13-sonnet55low-skill\accept\in");
        proj.Param("ArchiveFolder", TypeCode.String, @"<bench>\r13-sonnet55low-skill\accept\archive");
        var dw = proj.OleDb("Warehouse", "localhost", wh);
        var ado = proj.AdoNet("SrcAdo", "localhost", "SsisCmp_Source");
        var adoDw = proj.AdoNet("DwAdo", "localhost", wh);
        var odbcSrc = proj.Odbc("SrcOdbc", "Driver={ODBC Driver 18 for SQL Server};Server=localhost;Database=SsisCmp_Source;Trusted_Connection=Yes;TrustServerCertificate=Yes;");
        var odbcDw = proj.Odbc("DwOdbc", "Driver={ODBC Driver 18 for SQL Server};Server=localhost;Database=" + wh + ";Trusted_Connection=Yes;TrustServerCertificate=Yes;");

        var b = proj.Package("Batch");
        b.PackageParam("BatchNo", TypeCode.Int32, 0);
        b.SqlTask("SQL Log batch", dw, "SELECT 1").Expr("SqlStatementSource",
            "\"INSERT INTO dbo.BatchLog (BatchNo, Kind) VALUES (\" + (DT_WSTR,12)@[$Package::BatchNo] + \", 'batch');\"");

        var p = proj.Package("Main");
        p.Var("File", ""); p.Var("BatchNo", 0); p.Var("BatchTotal", 0);
        p.ExprVar("ArchiveFolder", "", "@[$Project::ArchiveFolder]");
        p.ExprVar("FileName", "", "TOKEN(@[User::File], \"\\\\\", TOKENCOUNT(@[User::File], \"\\\\\"))");
        var clear = p.SqlTask("SQL Clear tables", dw, "DELETE FROM dbo.Orders; DELETE FROM dbo.OrderErrors; DELETE FROM dbo.CustomerAdo; DELETE FROM dbo.CustomerOdbc; DELETE FROM dbo.BatchLog;");
        var mk = p.CreateFolder("FST Make archive folder", "User::ArchiveFolder");
        var loop = p.ForEachFile("FEL Files", "@[$Project::ImportFolder]", "*.csv", "User::File");
        var lf = loop.DataFlow(p, "DFT Load file");
        var ff = lf.FlatFileSource("FFS Orders", "Orders File", @"<bench>\r13-sonnet55low-skill\accept\sample.csv",
            new[]{"OrderID:i4", "CustomerNameRaw:str(60)", "Amount:numeric(18,2)", "OrderDate:dbdate"}, pathExpression: "@[User::File]");
        var bad = lf.RedirectErrors(ff);
        var d = lf.Derived("DER Cols", ff.Out(),
            new Col("CustomerName", "wstr(60)", "(DT_WSTR,60)CustomerNameRaw"),
            new Col("SourceFile", "wstr(260)", "(DT_WSTR,260)@[User::FileName]"));
        lf.OleDbDest("DST Orders", d.Out(), dw, "[dbo].[Orders]");
        lf.OleDbDest("DST Errors", bad, dw, "[dbo].[OrderErrors]");
        loop.Chain(lf.Task, loop.FileTask("FST Archive", FileOp.MoveFile, "User::File", "User::ArchiveFolder"));

        var cf = p.DataFlow("DFT Customers");
        var a1 = cf.AdoNetSource("ADO SRC", ado, "SELECT CustomerID, AccountNumber, TerritoryID FROM Sales.Customer");
        var mc = cf.Multicast("MC", a1.Out());
        cf.AdoNetDest("ADO DST", cf.NewOutput(mc), adoDw, "\"dbo\".\"CustomerAdo\"");
        var cf2 = p.DataFlow("DFT Customers ODBC");
        var o1 = cf2.OdbcSource("ODBC SRC", odbcSrc, "SELECT CustomerID, AccountNumber, TerritoryID FROM Sales.Customer");
        cf2.OdbcDest("ODBC DST", o1.Out(), odbcDw, "dbo.CustomerOdbc");

        var fl = p.ForLoop("FLC Batches", "@[User::BatchNo] = 1", "@[User::BatchNo] <= 3", "@[User::BatchNo] = @[User::BatchNo] + 1");
        var ex = fl.ExpressionTask("EXP Total", "@[User::BatchTotal] = @[User::BatchTotal] + @[User::BatchNo]");
        var ep = fl.ExecutePackage("EPT Batch", "Batch", "BatchNo=User::BatchNo");
        fl.Chain(ex, ep);
        var log = p.SqlTask("SQL Log total", dw, "SELECT 1");
        log.Expr("SqlStatementSource", "\"INSERT INTO dbo.BatchLog (BatchNo, Kind) VALUES (\" + (DT_WSTR,12)@[User::BatchTotal] + \", 'total');\"");
        p.Chain(clear, mk, loop, cf.Task, cf2.Task, fl, log);
        return proj.Save(Path.Combine(outDir, "OrderIngest.ispac")) == 0 ? 0 : 2;
    }
}
