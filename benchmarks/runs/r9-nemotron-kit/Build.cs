using System;
using System.IO;
using Microsoft.SqlServer.Dts.Runtime;

public class Build
{
    public static int Main(string[] args)
    {
        string outDir = args.Length > 0 ? args[0] : "out";
        string whDb = args.Length > 1 ? args[1] : "SsisCmp_R9_NemotronKit";

        var proj = new SsisProject("CustomerSales");
        proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026, 11, 1));
        proj.Param("ExportFolder", TypeCode.String, Path.Combine(outDir, "out"));

        var p1 = proj.Package("Stg_Customer");
        // Create User variables needed by Row Count components
        p1.Var("RowsLoaded", 0);
        p1.Var("RowsRejected", 0);

        var src = proj.OleDb("Source", "localhost", "SsisCmp_Source");
        var dw = proj.OleDb("Warehouse", "localhost", whDb);

        // -------------------------------------------------------
        // Package 1: Stg_Customer
        // -------------------------------------------------------
        var p1 = proj.Package("Stg_Customer");

        // Control-flow sequence: truncate → data flow → insert PackageRun
        var seq1 = p1.Sequence("SEQ StgCustomer");
        seq1.SqlTask("SQL Truncate", dw, "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");

        // Data flow
        var f1 = p1.DataFlow("DFT Load");

        // --- Source ---
        var s1 = f1.Source("SRC Customer", src,
            "SELECT c.CustomerID, c.PersonID, c.StoreID, c.AccountNumber, p.FirstName, p.LastName, e.EmailAddress, c.TerritoryID " +
            "FROM Sales.Customer c " +
            "JOIN Person.Person p ON p.BusinessEntityID = c.PersonID " +
            "LEFT JOIN Person.EmailAddress e ON e.BusinessEntityID = p.BusinessEntityID");

        // --- Derived Column: FullName, CustomerType, EmailDomain, LoadDate ---
        var d1 = f1.Derived("DER Customer", s1.Out(),
            new Col("FullName", "wstr(110)", "UPPER(TRIM(LastName)) + \", \" + TRIM(FirstName)"),
            new Col("CustomerType", "wstr(10)", "ISNULL(StoreID) ? \"Individual\" : \"Store\""),
            // Use FINDSTRING instead of CHARINDEX to avoid single-quote issues in SSIS expressions
            new Col("EmailDomain", "wstr(50)", "IIF(ISNULL(EmailAddress), \"(none)\", LOWER(SUBSTRING(EmailAddress, FINDSTRING(EmailAddress, \"@\", 1) + 1, 50)))"),
            new Col("LoadDate", "dbdate", "@[$Project::LoadDate]")
        );

        // --- Conditional Split: NULL TerritoryID → Reject, otherwise → Customer ---
        var split1 = f1.Split("SPL Customer", d1.Out(), "Customer", "Rejects", "ISNULL(TerritoryID)");

        // ------- Reject path -------
        // Add RejectReason, count rejections, write to stg.CustomerReject
        var dr = f1.Derived("DER RejectReason", split1.Out("Rejects"),
            new Col("RejectReason", "wstr(50)", "\"Missing TerritoryID\""));
        var rcReject = f1.RowCount("CNT Reject", dr.Out(), "User::RowsRejected");
        f1.OleDbDest("DST CustomerReject", rcReject.Out(), dw, "[stg].[CustomerReject]");

        // ------- Customer path -------
        // Count loaded rows, write to stg.Customer
        var rcLoad = f1.RowCount("CNT Load", split1.Out("Customer"), "User::RowsLoaded");
        f1.OleDbDest("DST Customer", rcLoad.Out(), dw, "[stg].[Customer]");

        // --- Property expression on Execute SQL Task: insert PackageRun row ---
        // Use the recipe-proven pattern: concatenate package name, ISO date, and row-count variables
        var insertTask = seq1.SqlTask("SQL Insert PackageRun", dw, "SELECT 1");
        insertTask.Expr("SqlStatementSource",
            "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\" + @[System::PackageName] + \"', '\" + \" + Ssis.IsoDate(\"@[$Project::LoadDate]\") + \" + \"', \" + (DT_WSTR,12)@[User::RowsLoaded] + \", \" + (DT_WSTR,12)@[User::RowsRejected] + \");\"");

        p1.Chain(seq1, f1.Task);

        // -------------------------------------------------------
        // Package 2: Export_TerritorySales
        // -------------------------------------------------------
        var p2 = proj.Package("Export_TerritorySales");

        // Recreate User variables for this package
        p2.Var("RowsLoaded", 0);
        p2.Var("RowsRejected", 0);

        // Control-flow sequence
        var seq2 = p2.Sequence("SEQ ExportTerritory");

        // Data flow
        var f2 = p2.DataFlow("DFT Export");

        // Variable: ExportFile (EvaluateAsExpression = true)
        // Path: ExportFolder + \"TerritorySales_\" + yyyyMM of LoadDate + \".csv\"
        p2.ExprVar("ExportFile", "",
            Ssis.PathJoin("@[$Project::ExportFolder]", Ssis.Cat(Ssis.Str("TerritorySales_"), Ssis.YyyyMm("@[$Project::LoadDate]"), Ssis.Str(".csv"))));

        // --- Source: Sales.SalesOrderHeader filtered to calendar month of LoadDate ---
        var s2 = f2.SourceWithParams("SRC Orders", src,
            "SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE OrderDate >= ? AND OrderDate < DATEADD(month, 1, ?)",
            "$Project::LoadDate", "$Project::LoadDate");

        // --- Lookup on stg.Customer by CustomerID, return TerritoryID and CustomerType -------
        // Unmatched rows are redirected; they will be counted and dropped.
        var lk = f2.Lookup("LKP Customer", s2.Out(), dw,
            "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",
            new[] { "CustomerID" }, new[] { "TerritoryID", "CustomerType" }, noMatch: "redirect");

        // --- Row Count: unmatched orders → User::RowsRejected -------
        f2.RowCount("CNT Rejected", lk.NoMatch, "User::RowsRejected");

        // --- Aggregate: group by TerritoryID, CustomerType -------
        // Include GroupBy inputs so group-by columns appear in output.
        var ag = f2.Aggregate("AGG Stats", lk.Match,
            Agg.GroupBy("TerritoryID"),
            Agg.GroupBy("CustomerType"),
            Agg.Count("SalesOrderID", "OrderCount"),
            Agg.Sum("TotalDue", "TotalDue"));

        // --- Derived Column: AvgOrderValue and SalesBand -------
        var d2 = f2.Derived("DER Stats", ag.Out(),
            new Col("AvgOrderValue", "numeric(18,2)", "ROUND(TotalDue / OrderCount, 2)"),
            new Col("SalesBand", "wstr(10)", "TotalDue >= 50000 ? \"High\" : \"Normal\"")
        );

        // --- Sort by TerritoryID, then CustomerType -------
        var so = f2.Sort("SRT", d2.Out(), new[] { "TerritoryID", "CustomerType" });

        // --- Row Count into User::RowsLoaded -------
        var rc2 = f2.RowCount("CNT Export", so.Out(), "User::RowsLoaded");

        // --- Flat File Destination: comma-delimited, header row -------
        f2.FlatFileDest("FF", rc2.Out(), "Export CSV", "",
            new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" });

        // --- Property expression on FlatFile connection: ConnectionString = @[User::ExportFile] ---
        p2.Connections["Export CSV"].Expr("ConnectionString", "@[User::ExportFile]");

        // --- Execute SQL Task: insert etl.PackageRun row -------
        var insertTask2 = seq2.SqlTask("SQL Insert PackageRun", dw, "SELECT 1");
        insertTask2.Expr("SqlStatementSource",
            "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\" + @[System::PackageName] + \"', '\" + \" + Ssis.IsoDate(\"@[$Project::LoadDate]\") + \" + \"', \" + (DT_WSTR,12)@[User::RowsLoaded] + \", \" + (DT_WSTR,12)@[User::RowsRejected] + \");\"");

        p2.Chain(seq2, f2.Task);

        // -------------------------------------------------------
        // Save .ispac (validates + writes)
        // -------------------------------------------------------
        int errors = proj.Save(Path.Combine(outDir, "CustomerSales.ispac"));
        if (errors > 0)
        {
            Console.WriteLine("BUILD: " + errors + " validation error(s); .ispac saved anyway");
        }

        return (errors == 0) ? 0 : 1;
    }
}