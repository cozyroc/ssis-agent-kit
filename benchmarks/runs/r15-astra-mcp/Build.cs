using System;
using System.IO;
using Microsoft.SqlServer.Dts.Runtime;

class Build
{
    const string LoadDate = "@[$Project::LoadDate]";

    static TaskHost Audit(Package p, ConnectionManager warehouse)
    {
        p.Var("RowsLoaded", 0);
        p.Var("RowsRejected", 0);
        return p.SqlTask("Log package run", warehouse, "SELECT 1").Expr("SqlStatementSource",
            Ssis.Cat(Ssis.Str("INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'"),
                "@[System::PackageName]", Ssis.Str("','"), Ssis.IsoDate(LoadDate), Ssis.Str("',"),
                "(DT_WSTR,12)@[User::RowsLoaded]", Ssis.Str(","), "(DT_WSTR,12)@[User::RowsRejected]", Ssis.Str(")")));
    }

    static void Stage(Package p, ConnectionManager src, ConnectionManager dw)
    {
        var log = Audit(p, dw);
        var clear = p.SqlTask("Clear staging tables", dw, "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");
        var f = p.DataFlow("Load customers");
        var customers = f.Source("Read customers", src, @"SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID,
            p.FirstName, p.LastName, e.EmailAddress FROM Sales.Customer c
            JOIN Person.Person p ON p.BusinessEntityID = c.PersonID
            LEFT JOIN Person.EmailAddress e ON e.BusinessEntityID = p.BusinessEntityID");
        var derived = f.Derived("Derive customer attributes", customers.Out(),
            new Col("FullName","wstr(110)","(DT_WSTR,110)(UPPER(TRIM(LastName)) + \", \" + TRIM(FirstName))"),
            new Col("CustomerType","wstr(10)","(DT_WSTR,10)(ISNULL(StoreID) ? \"Individual\" : \"Store\")"),
            new Col("EmailDomain","wstr(50)","(DT_WSTR,50)(ISNULL(EmailAddress) ? \"(none)\" : LOWER(RIGHT(EmailAddress,LEN(EmailAddress)-FINDSTRING(EmailAddress,\"@\",1))))"),
            new Col("LoadDate","dbdate","(DT_DBDATE)" + LoadDate));
        var split = f.Split("Check territory", derived.Out(), "Accepted", "Rejected", "ISNULL(TerritoryID)");
        var accepted = f.RowCount("Count customers", split.Out("Accepted"), "User::RowsLoaded");
        f.OleDbDest("Write customers", accepted.Out(), dw, "[stg].[Customer]");
        var reason = f.Derived("Set reject reason", split.Out("Rejected"),
            new Col("RejectReason","wstr(50)","(DT_WSTR,50)\"Missing TerritoryID\""));
        var rejected = f.RowCount("Count rejects", reason.Out(), "User::RowsRejected");
        f.OleDbDest("Write rejects", rejected.Out(), dw, "[stg].[CustomerReject]");
        p.Chain(clear, f.Task, log);
    }

    static void Export(Package p, ConnectionManager src, ConnectionManager dw, string folder)
    {
        var log = Audit(p, dw);
        string ym = Ssis.YyyyMm(LoadDate);
        p.ExprVar("Folder", folder, "@[$Project::ExportFolder]");
        p.ExprVar("ExportFile", "", Ssis.PathJoin("@[$Project::ExportFolder]",
            Ssis.Cat(Ssis.Str("TerritorySales_"), ym, Ssis.Str(".csv"))));
        var mkdir = p.CreateFolder("Create export folder", "User::Folder");
        const string select = "SELECT CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE ";
        p.ExprVar("OrderQuery", select + "1=0", Ssis.Cat(Ssis.Str(select + "OrderDate >= '"), ym,
            Ssis.Str("01' AND OrderDate < DATEADD(month,1,'"), ym, Ssis.Str("01')")));
        var f = p.DataFlow("Export monthly sales");
        f.Task.DelayValidation = true;
        var orders = f.SourceFromVariable("Read monthly orders", src, "User::OrderQuery");
        var lookup = f.Lookup("Look up customer", orders.Out(), dw,
            "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",
            new[]{"CustomerID"}, new[]{"TerritoryID","CustomerType"});
        f.RowCount("Count unmatched orders", lookup.NoMatch, "User::RowsRejected");
        var groups = f.Aggregate("Summarize orders", lookup.Match, Agg.GroupBy("TerritoryID"),
            Agg.GroupBy("CustomerType"), Agg.CountAll("OrderCount"), Agg.Sum("TotalDue"));
        var metrics = f.Derived("Calculate sales metrics", groups.Out(),
            new Col("AvgOrderValue","numeric(18,2)","(DT_NUMERIC,18,2)ROUND((DT_NUMERIC,25,8)TotalDue / (DT_NUMERIC,20,0)OrderCount,2)"),
            new Col("SalesBand","wstr(6)","(DT_WSTR,6)(TotalDue >= 50000 ? \"High\" : \"Normal\")"));
        var sorted = f.Sort("Sort territories", metrics.Out(), new[]{"TerritoryID","CustomerType"});
        var counted = f.RowCount("Count export rows", sorted.Out(), "User::RowsLoaded");
        f.FlatFileDest("Write sales CSV", counted.Out(), "Export CSV", Path.Combine(folder,"TerritorySales_202611.csv"),
            new[]{"TerritoryID","CustomerType","OrderCount","TotalDue","AvgOrderValue","SalesBand"});
        p.Connections["Export CSV"].Expr("ConnectionString", "@[User::ExportFile]");
        p.Chain(mkdir, f.Task, log);
    }

    static int Main(string[] args)
    {
        string root = args[0];
        string folder = Path.Combine(root, "out");
        Directory.CreateDirectory(folder);
        var proj = new SsisProject("CustomerSales");
        proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026,11,1));
        proj.Param("ExportFolder", TypeCode.String, folder);
        var src = proj.OleDb("Source", "localhost", "SsisCmp_Source");
        var dw = proj.OleDb("Warehouse", "localhost", "SsisCmp_r15_astra62low_mcp");
        Stage(proj.Package("Stg_Customer"), src, dw);
        Export(proj.Package("Export_TerritorySales"), src, dw, folder);
        return proj.Save(Path.Combine(root,"CustomerSales.ispac")) == 0 ? 0 : 2;
    }
}
