// Extras example + regression test, over the demo data (examples\setup.sql): the helpers the Starter example does not use.
// Sequence container, query parameters (?), Lookup that ignores misses, Multicast, Aggregate (min/max/count distinct/avg),
// Data Conversion, Conditional Split with several cases, Union All, MarkSorted + Merge Join, Slowly Changing Dimension (Type 1)
// with an OLE DB Command, Foreach file loop, and the guard against wiring one output twice. Creates its own ex.* tables.
// Run: build.ps1 -Source Build.cs [outDir] [warehouseDb] -Run * -Param "RunDate=2025-04-20,InboxFolder=C:\temp\inbox"
using System;
using System.IO;

static class Build
{
    static int Main(string[] args)
    {
        string outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "out");
        string wh = args.Length > 1 ? args[1] : "SsisKitDemo_DW";

        // The generator reads destination metadata while it builds, so the tables must exist now (not only when the package runs).
        const string ddl =
            "IF SCHEMA_ID('ex') IS NULL EXEC('CREATE SCHEMA ex');" +
            "IF OBJECT_ID('ex.SaleStats') IS NULL CREATE TABLE ex.SaleStats (MinAmount decimal(12,2), MaxAmount decimal(12,2), Sales bigint, Products bigint, AvgAmount decimal(12,2));" +
            "IF OBJECT_ID('ex.BigSale') IS NULL CREATE TABLE ex.BigSale (SaleID int, AmountText varchar(20), Region nvarchar(20) NULL);" +
            "IF OBJECT_ID('ex.StoreUnion') IS NULL CREATE TABLE ex.StoreUnion (StoreID int, City nvarchar(40));" +
            "IF OBJECT_ID('ex.SaleProduct') IS NULL CREATE TABLE ex.SaleProduct (SaleID int, ProductID int, Category nvarchar(30));" +
            "IF OBJECT_ID('ex.DimProduct') IS NULL CREATE TABLE ex.DimProduct (ProductID int NOT NULL PRIMARY KEY, ListPrice decimal(10,2) NOT NULL);" +
            "IF OBJECT_ID('ex.InboxFile') IS NULL CREATE TABLE ex.InboxFile (FilePath nvarchar(400));";
        using (var cn = new System.Data.SqlClient.SqlConnection("Data Source=localhost;Initial Catalog=" + wh + ";Integrated Security=SSPI"))
        { cn.Open(); new System.Data.SqlClient.SqlCommand(ddl, cn).ExecuteNonQuery(); }

        var proj = new SsisProject("ShopExtras");
        proj.Param("RunDate", TypeCode.DateTime, new DateTime(2025, 6, 1));
        proj.Param("InboxFolder", TypeCode.String, Path.Combine(outDir, "inbox"));
        var src = proj.OleDb("Source", "localhost", "SsisKitDemo_Src");
        var dw = proj.OleDb("Warehouse", "localhost", wh);

        var p = proj.Package("Extras");
        p.Var("CurrentFile", "");
        p.ExprVar("Inbox", "", "@[$Project::InboxFolder]");
        p.ExprVar("MonthStart", new DateTime(2025, 1, 1), "DATEADD(\"d\", 1 - DAY(@[$Project::RunDate]), (DT_DATE)(DT_DBDATE)@[$Project::RunDate])");
        p.ExprVar("MonthEnd", new DateTime(2025, 2, 1), "DATEADD(\"m\", 1, @[User::MonthStart])");

        // Sequence container: make the inbox folder and empty the tables
        var seq = p.Sequence("SEQ Prepare");
        var mk = seq.CreateFolder("FST Make inbox", "User::Inbox");
        var clear = seq.SqlTask("SQL Clear tables", dw, ddl +
            "TRUNCATE TABLE ex.SaleStats; TRUNCATE TABLE ex.BigSale; TRUNCATE TABLE ex.StoreUnion; TRUNCATE TABLE ex.SaleProduct; TRUNCATE TABLE ex.InboxFile;");
        seq.Chain(mk, clear);

        // Sales of RunDate's month: query parameters, Lookup ignoring misses, Multicast into statistics and a three-way split
        var f = p.DataFlow("DFT Month statistics");
        var s = f.SourceWithParams("SRC Sales in month", src,
            "SELECT SaleID, StoreID, ProductID, CAST(Quantity * UnitPrice AS decimal(12,2)) AS Amount FROM shop.Sale" +
            " WHERE SoldAt >= ? AND SoldAt < ?", "User::MonthStart", "User::MonthEnd");   // keep each ? a plain value: OLE DB must infer its type
        var lk = f.Lookup("LKP Region", s.Out(), src, "SELECT StoreID, Region FROM shop.Store",
            new[] { "StoreID" }, new[] { "Region" }, noMatch: "ignore");          // a miss keeps the row with Region = NULL
        var mc = f.Multicast("MC Sales", lk.Match);
        var ag = f.Aggregate("AGG Stats", f.NewOutput(mc),
            Agg.Min("Amount", "MinAmount"), Agg.Max("Amount", "MaxAmount"), Agg.CountAll("Sales_u"),
            Agg.CountDistinct("ProductID", "Products_u"), Agg.Avg("Amount", "AvgAmount"));
        var cv = f.Convert("CNV Counts", ag.Out(), new Col("Sales", "i8", "Sales_u"), new Col("Products", "i8", "Products_u"));
        f.OleDbDest("DST SaleStats", cv.Out(), dw, "[ex].[SaleStats]");
        var sp = f.Split("SPL Size", f.NewOutput(mc), "Small", "Big", "Amount >= 800", "Medium", "Amount >= 300");
        var txt = f.Convert("CNV Amount text", sp.Out("Big"), new Col("AmountText", "str(20)", "Amount"));
        f.OleDbDest("DST BigSale", txt.Out(), dw, "[ex].[BigSale]");

        // Union All; Merge Join needs both inputs sorted: one sorted by the query (MarkSorted), one by a Sort component
        var u = p.DataFlow("DFT Union and join");
        var a1 = u.Source("SRC Stores 1-10", src, "SELECT StoreID, City FROM shop.Store WHERE StoreID <= 10");
        var a2 = u.Source("SRC Stores 11+", src, "SELECT StoreID, City FROM shop.Store WHERE StoreID > 10");
        var ua = u.UnionAll("UA Stores", a1.Out(), a2.Out());
        u.OleDbDest("DST StoreUnion", ua.Out(), dw, "[ex].[StoreUnion]");
        var sales = u.Source("SRC Sales by product", src, "SELECT SaleID, ProductID FROM shop.Sale ORDER BY ProductID");
        u.MarkSorted(sales.Out(), "ProductID");
        var prods = u.Sort("SRT Products", u.Source("SRC Products", src, "SELECT ProductID AS PID, Category FROM shop.Product").Out(), new[] { "PID" });
        var mj = u.MergeJoin("MJ Sale product", sales.Out(), prods.Out(), "inner", 1, new[] { "SaleID", "ProductID" }, new[] { "Category" });
        u.OleDbDest("DST SaleProduct", mj.Out(), dw, "[ex].[SaleProduct]");

        // the guard: wiring the same output twice must fail with an explanation
        try { u.RowCount("CNT Twice", ua.Out(), "User::CurrentFile"); Console.WriteLine("GUARD FAILED: second connection was accepted"); return 3; }
        catch (InvalidOperationException e) { Console.WriteLine("GUARD OK: " + e.Message.Substring(0, 60) + "..."); }

        // Slowly Changing Dimension, Type 1: new products inserted, changed prices updated in place
        var g = p.DataFlow("DFT Product dimension");
        var dimSrc = g.Source("SRC Product prices", src, "SELECT ProductID, ListPrice FROM shop.Product");
        var scd = g.Scd("SCD Price", dimSrc.Out(), dw, "ex.DimProduct", keys: new[] { "ProductID" }, changing: new[] { "ListPrice" });
        g.OleDbDest("DST New products", scd.Out("New Output"), dw, "[ex].[DimProduct]");
        g.OleDbCommand("CMD Update price", scd.Out("Changing Attribute Updates Output"), dw,
            "UPDATE ex.DimProduct SET ListPrice = ? WHERE ProductID = ?", "ListPrice", "ProductID");

        // Foreach file loop: one row per *.txt file in the inbox
        var loop = p.ForEachFile("FEL Inbox files", "@[$Project::InboxFolder]", "*.txt", "User::CurrentFile");
        loop.SqlTask("SQL Note file", dw, "SELECT 1").Expr("SqlStatementSource",
            Ssis.Cat(Ssis.Str("INSERT INTO ex.InboxFile (FilePath) VALUES (N'"), "REPLACE(@[User::CurrentFile], \"'\", \"''\")", Ssis.Str("');")));

        p.Chain(seq, f.Task, u.Task, g.Task, loop);
        return proj.Save(Path.Combine(outDir, "ShopExtras.ispac")) == 0 ? 0 : 2;
    }
}
