// Starter example: a two-package project over the demo data (examples\setup.sql). Shows the common pieces:
// project parameters and connections, Execute SQL with a property expression, expression variables, File System Task,
// Derived Column, Conditional Split, Row Count, Lookup with a no-match branch, Aggregate, Sort, Flat File output.
// Run: build.ps1 -Source Build.cs [outDir] [warehouseDb] -Run * -Param "RunDate=2025-03-15,OutputFolder=C:\temp\shop"
using System;
using System.IO;

static class Build
{
    static int Main(string[] args)
    {
        string outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "out");
        string wh = args.Length > 1 ? args[1] : "SsisKitDemo_DW";

        // Destination tables must exist while the generator runs (it reads their metadata), so create them first.
        const string ddl =
            "IF SCHEMA_ID('dw') IS NULL EXEC('CREATE SCHEMA dw'); IF SCHEMA_ID('etl') IS NULL EXEC('CREATE SCHEMA etl');" +
            "IF OBJECT_ID('dw.Product') IS NULL CREATE TABLE dw.Product (ProductID int NOT NULL PRIMARY KEY, Sku varchar(12) NOT NULL," +
            " Name nvarchar(60) NOT NULL, Category nvarchar(30) NOT NULL, ListPrice decimal(10,2) NOT NULL, PriceBand nvarchar(10) NOT NULL, LoadedOn date NOT NULL);" +
            "IF OBJECT_ID('dw.ProductSkipped') IS NULL CREATE TABLE dw.ProductSkipped (ProductID int NOT NULL, Reason nvarchar(40) NOT NULL, LoadedOn date NOT NULL);" +
            "IF OBJECT_ID('etl.JobLog') IS NULL CREATE TABLE etl.JobLog (JobLogID int IDENTITY PRIMARY KEY, Job nvarchar(100) NOT NULL," +
            " RunDate date NOT NULL, RowsOut int NOT NULL, RowsSkipped int NOT NULL, LoggedAt datetime2 NOT NULL DEFAULT SYSDATETIME());";
        using (var cn = new System.Data.SqlClient.SqlConnection("Data Source=localhost;Initial Catalog=" + wh + ";Integrated Security=SSPI"))
        { cn.Open(); new System.Data.SqlClient.SqlCommand(ddl, cn).ExecuteNonQuery(); }

        var proj = new SsisProject("ShopSales");
        proj.Param("RunDate", TypeCode.DateTime, new DateTime(2025, 6, 1));
        proj.Param("OutputFolder", TypeCode.String, Path.Combine(outDir, "files"));
        var src = proj.OleDb("Source", "localhost", "SsisKitDemo_Src");
        var dw = proj.OleDb("Warehouse", "localhost", wh);

        // audit row, built by a property expression (Row Count variables are set by then)
        string jobLog = "\"INSERT INTO etl.JobLog (Job, RunDate, RowsOut, RowsSkipped) VALUES (N'\" + @[System::PackageName] + \"', '\" + "
                      + Ssis.IsoDate("@[$Project::RunDate]") + " + \"', \" + (DT_WSTR,12)@[User::RowsOut] + \", \" + (DT_WSTR,12)@[User::RowsSkipped] + \");\"";

        // ---------------- Package 1: load the product dimension; discontinued products go to a "skipped" table
        var p1 = proj.Package("Load_Products");
        p1.Var("RowsOut", 0); p1.Var("RowsSkipped", 0);
        var clear = p1.SqlTask("SQL Clear products", dw, "TRUNCATE TABLE dw.Product; TRUNCATE TABLE dw.ProductSkipped;");
        var f1 = p1.DataFlow("DFT Load products");
        var s1 = f1.Source("SRC Products", src, "SELECT ProductID, Sku, Name, Category, ListPrice, Discontinued FROM shop.Product");
        var d1 = f1.Derived("DER Clean", s1.Out(),
            new Col("Name", "replace", "TRIM(Name)"),
            new Col("PriceBand", "wstr(10)", "ListPrice >= 100 ? \"Premium\" : \"Standard\""),
            new Col("LoadedOn", "dbdate", "(DT_DBDATE)@[$Project::RunDate]"));
        var sp = f1.Split("SPL Discontinued", d1.Out(), "Active", "Discontinued", "Discontinued");
        var rcOut = f1.RowCount("CNT Loaded", sp.Out("Active"), "User::RowsOut");
        f1.OleDbDest("DST Product", rcOut.Out(), dw, "[dw].[Product]");
        var why = f1.Derived("DER Reason", sp.Out("Discontinued"), new Col("Reason", "wstr(40)", "\"Discontinued\""));
        var rcSkip = f1.RowCount("CNT Skipped", why.Out(), "User::RowsSkipped");
        f1.OleDbDest("DST ProductSkipped", rcSkip.Out(), dw, "[dw].[ProductSkipped]");
        var log1 = p1.SqlTask("SQL Log job", dw, "SELECT 1").Expr("SqlStatementSource", jobLog);
        p1.Chain(clear, f1.Task, log1);

        // ---------------- Package 2: revenue per region and category for the month of RunDate, as a CSV file
        var p2 = proj.Package("Export_RegionSales");
        p2.Var("RowsOut", 0); p2.Var("RowsSkipped", 0);
        string ym = Ssis.YyyyMm("@[$Project::RunDate]");
        p2.ExprVar("Folder", "", "@[$Project::OutputFolder]");
        p2.ExprVar("OutputFile", "", Ssis.PathJoin("@[$Project::OutputFolder]", Ssis.Cat(Ssis.Str("RegionSales_"), ym, Ssis.Str(".csv"))));
        // the month filter is built in an expression variable; its design-time value is a valid query that returns nothing
        p2.ExprVar("SalesQuery", "SELECT StoreID, ProductID, Quantity, UnitPrice, Discount FROM shop.Sale WHERE 1 = 0",
            "\"SELECT StoreID, ProductID, Quantity, UnitPrice, Discount FROM shop.Sale WHERE SoldAt >= '\" + " + ym +
            " + \"01' AND SoldAt < DATEADD(month, 1, '\" + " + ym + " + \"01')\"");
        var mk = p2.CreateFolder("FST Make output folder", "User::Folder");
        var f2 = p2.DataFlow("DFT Region sales");
        var s2 = f2.SourceFromVariable("SRC Sales in month", src, "User::SalesQuery");
        var store = f2.Lookup("LKP Store region", s2.Out(), src, "SELECT StoreID, Region FROM shop.Store", new[] { "StoreID" }, new[] { "Region" });
        f2.RowCount("CNT Unknown store", store.NoMatch, "User::RowsSkipped");       // counted and dropped, not a failure
        var prod = f2.Lookup("LKP Product category", store.Match, dw, "SELECT ProductID, Category FROM dw.Product", new[] { "ProductID" }, new[] { "Category" });
        f2.RowCount("CNT Inactive product", prod.NoMatch, "User::RowsSkipped");     // discontinued products are not in dw.Product
        var line = f2.Derived("DER Line amount", prod.Match,
            new Col("Region", "replace", "REPLACENULL(Region, \"(none)\")"),
            new Col("Amount", "numeric(12,2)", "(DT_NUMERIC,12,2)(Quantity * UnitPrice * (1 - REPLACENULL(Discount, 0)))"));
        var ag = f2.Aggregate("AGG Region x Category", line.Out(),
            Agg.GroupBy("Region"), Agg.GroupBy("Category"), Agg.CountAll("Sales"), Agg.Sum("Amount", "Revenue"));
        var avg = f2.Derived("DER Average", ag.Out(),
            new Col("AvgSale", "numeric(12,2)", "(DT_NUMERIC,12,2)ROUND((DT_R8)Revenue / (DT_R8)Sales, 2)"));
        var so = f2.Sort("SRT Region, Revenue", avg.Out(), new[] { "Region", "-Revenue" });
        var rc2 = f2.RowCount("CNT Rows written", so.Out(), "User::RowsOut");
        f2.FlatFileDest("FFD Region sales", rc2.Out(), "RegionSales CSV", Path.Combine(outDir, "files", "RegionSales.csv"),
            new[] { "Region", "Category", "Sales", "Revenue", "AvgSale" });
        p2.Connections["RegionSales CSV"].Expr("ConnectionString", "@[User::OutputFile]");
        var log2 = p2.SqlTask("SQL Log job", dw, "SELECT 1").Expr("SqlStatementSource", jobLog);
        p2.Chain(mk, f2.Task, log2);

        return proj.Save(Path.Combine(outDir, "ShopSales.ispac")) == 0 ? 0 : 2;
    }
}
