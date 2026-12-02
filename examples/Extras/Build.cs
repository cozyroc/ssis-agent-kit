// Example + regression test for the SsisKit helpers added after the CustomerSales/Smoke examples:
// Union All, MarkSorted + Merge Join, Slowly Changing Dimension (Type 1) with an OLE DB Command, Foreach file loop,
// and the guard against wiring one output twice.
// Needs SsisCmp_Source and a warehouse database; creates its own dbo.Kit* tables there.
// Run: build.ps1 -Source Build.cs <outDir> <warehouseDb>   (then run the package with ImportFolder = a folder with *.txt files)
using System;
using System.IO;

static class Build
{
    static int Main(string[] args)
    {
        string outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "out");
        string wh = args.Length > 1 ? args[1] : "SsisCmp_WH_Kit";
        var proj = new SsisProject("KitExtras");
        proj.Param("ImportFolder", TypeCode.String, Path.Combine(outDir, "import"));
        var src = proj.OleDb("Source", "localhost", "SsisCmp_Source");
        var dw = proj.OleDb("Warehouse", "localhost", wh);

        // The generator reads destination metadata while it builds, so the tables must exist now (not only when the package runs).
        const string ddl =
            "IF OBJECT_ID('dbo.KitUnion') IS NULL CREATE TABLE dbo.KitUnion (CustomerID int, TerritoryID int NULL);" +
            "IF OBJECT_ID('dbo.KitJoin') IS NULL CREATE TABLE dbo.KitJoin (CustomerID int, PersonID int, LastName nvarchar(50));" +
            "IF OBJECT_ID('dbo.KitFiles') IS NULL CREATE TABLE dbo.KitFiles (FilePath nvarchar(400));" +
            "IF OBJECT_ID('dbo.KitDimTerritory') IS NULL CREATE TABLE dbo.KitDimTerritory (CustomerID int NOT NULL PRIMARY KEY, TerritoryID int NOT NULL);";
        using (var cn = new System.Data.SqlClient.SqlConnection("Data Source=localhost;Initial Catalog=" + wh + ";Integrated Security=SSPI"))
        { cn.Open(); new System.Data.SqlClient.SqlCommand(ddl, cn).ExecuteNonQuery(); }

        var p = proj.Package("Extras");
        p.Var("CurrentFile", "");
        var prep = p.SqlTask("SQL Prepare tables", dw, ddl + "TRUNCATE TABLE dbo.KitUnion; TRUNCATE TABLE dbo.KitJoin; TRUNCATE TABLE dbo.KitFiles;");

        // Union All + Merge Join
        var f = p.DataFlow("DFT Union and join");
        var low = f.Source("SRC Low ids", src, "SELECT CustomerID, TerritoryID FROM Sales.Customer WHERE CustomerID <= 20150");
        var high = f.Source("SRC High ids", src, "SELECT CustomerID, TerritoryID FROM Sales.Customer WHERE CustomerID > 20150");
        var ua = f.UnionAll("UA All customers", low.Out(), high.Out());
        f.OleDbDest("DST KitUnion", ua.Out(), dw, "[dbo].[KitUnion]");

        var cust = f.Source("SRC Customers by person", src, "SELECT CustomerID, PersonID FROM Sales.Customer ORDER BY PersonID");
        f.MarkSorted(cust.Out(), "PersonID");
        var pers = f.Sort("SRT Persons", f.Source("SRC Persons", src, "SELECT BusinessEntityID, LastName FROM Person.Person").Out(), new[] { "BusinessEntityID" });
        var mj = f.MergeJoin("MJ Customer person", cust.Out(), pers.Out(), "inner", 1, new[] { "CustomerID", "PersonID" }, new[] { "LastName" });
        f.OleDbDest("DST KitJoin", mj.Out(), dw, "[dbo].[KitJoin]");

        // the guard: wiring the same output twice must fail with an explanation
        try { f.RowCount("CNT Twice", ua.Out(), "User::CurrentFile"); Console.WriteLine("GUARD FAILED: second connection was accepted"); return 3; }
        catch (InvalidOperationException e) { Console.WriteLine("GUARD OK: " + e.Message.Substring(0, 60) + "..."); }

        // Slowly Changing Dimension, Type 1: new rows inserted, changed rows updated
        var g = p.DataFlow("DFT Dimension");
        var dimSrc = g.Source("SRC Territory per customer", src, "SELECT CustomerID, CAST(ISNULL(TerritoryID, 0) AS int) AS TerritoryID FROM Sales.Customer");
        var scd = g.Scd("SCD Territory", dimSrc.Out(), dw, "dbo.KitDimTerritory", keys: new[] { "CustomerID" }, changing: new[] { "TerritoryID" });
        g.OleDbDest("DST New members", scd.Out("New Output"), dw, "[dbo].[KitDimTerritory]");
        g.OleDbCommand("CMD Update changed", scd.Out("Changing Attribute Updates Output"), dw,
            "UPDATE dbo.KitDimTerritory SET TerritoryID = ? WHERE CustomerID = ?", "TerritoryID", "CustomerID");

        // Foreach file loop: one row per *.txt file in ImportFolder
        var loop = p.ForEachFile("FEL Import files", "@[$Project::ImportFolder]", "*.txt", "User::CurrentFile");
        loop.SqlTask("SQL Log file", dw, "SELECT 1").Expr("SqlStatementSource",
            Ssis.Cat(Ssis.Str("INSERT INTO dbo.KitFiles (FilePath) VALUES (N'"), "REPLACE(@[User::CurrentFile], \"'\", \"''\")", Ssis.Str("');")));

        p.Chain(prep, f.Task, g.Task, loop);
        return proj.Save(Path.Combine(outDir, "KitExtras.ispac")) == 0 ? 0 : 2;
    }
}
