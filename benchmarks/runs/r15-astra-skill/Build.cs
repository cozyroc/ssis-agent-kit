using System;
using System.IO;
using Microsoft.SqlServer.Dts.Runtime;

static class Build
{
    const string Date = "@[$Project::LoadDate]";
    static TaskHost Audit(Package p, ConnectionManager warehouse)
    {
        p.Var("RowsLoaded", 0);
        p.Var("RowsRejected", 0);
        return p.SqlTask("Log package run", warehouse, "SELECT 1").Expr("SqlStatementSource",
            Ssis.Cat(Ssis.Str("INSERT INTO etl.PackageRun(PackageName,LoadDate,RowsLoaded,RowsRejected) VALUES(N'"),
                "@[System::PackageName]", Ssis.Str("','"), Ssis.IsoDate(Date), Ssis.Str("',"),
                "(DT_WSTR,12)@[User::RowsLoaded]", Ssis.Str(","), "(DT_WSTR,12)@[User::RowsRejected]", Ssis.Str(")")));
    }

    static void Stage(Package p, ConnectionManager src, ConnectionManager dw)
    {
        var log = Audit(p, dw);
        var clear = p.SqlTask("Clear staging tables", dw, "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");
        var f = p.DataFlow("Stage customers");
        var customers = f.Source("Read customers", src, @"SELECT c.CustomerID,c.AccountNumber,c.StoreID,c.TerritoryID,p.LastName,p.FirstName,e.EmailAddress
            FROM Sales.Customer c JOIN Person.Person p ON c.PersonID=p.BusinessEntityID
            LEFT JOIN Person.EmailAddress e ON p.BusinessEntityID=e.BusinessEntityID");
        var derived = f.Derived("Format customer fields", customers.Out(),
            new Col("FullName","wstr(110)","(DT_WSTR,110)(UPPER(TRIM(LastName)) + \", \" + TRIM(FirstName))"),
            new Col("CustomerType","wstr(10)","(DT_WSTR,10)(ISNULL(StoreID) ? \"Individual\" : \"Store\")"),
            new Col("EmailDomain","wstr(50)","(DT_WSTR,50)(ISNULL(EmailAddress) ? \"(none)\" : LOWER(SUBSTRING(EmailAddress,FINDSTRING(EmailAddress,\"@\",1)+1,50)))"),
            new Col("LoadDate","dbdate","(DT_DBDATE)" + Date));
        var split = f.Split("Check territory", derived.Out(), "Accepted", "Rejected", "ISNULL(TerritoryID)");
        var accepted = f.RowCount("Count customers", split.Out("Accepted"), "User::RowsLoaded");
        f.OleDbDest("Write customers", accepted.Out(), dw, "[stg].[Customer]");
        var reason = f.Derived("Set reject reason", split.Out("Rejected"), new Col("RejectReason","wstr(50)","(DT_WSTR,50)\"Missing TerritoryID\""));
        var rejected = f.RowCount("Count rejects", reason.Out(), "User::RowsRejected");
        f.OleDbDest("Write rejects", rejected.Out(), dw, "[stg].[CustomerReject]");
        p.Chain(clear, f.Task, log);
    }

    static void Export(Package p, ConnectionManager src, ConnectionManager dw, string folder)
    {
        var log = Audit(p, dw);
        var month = Ssis.YyyyMm(Date);
        p.ExprVar("Folder", folder, "@[$Project::ExportFolder]");
        p.ExprVar("ExportFile", "", Ssis.PathJoin("@[User::Folder]", Ssis.Cat(Ssis.Str("TerritorySales_"),month,Ssis.Str(".csv"))));
        var create = p.CreateFolder("Create export folder","User::Folder");
        const string query = "SELECT CustomerID,TotalDue FROM Sales.SalesOrderHeader WHERE ";
        p.ExprVar("OrderQuery", query + "1=0", Ssis.Cat(Ssis.Str(query+"OrderDate >= '"),month,Ssis.Str("01' AND OrderDate < DATEADD(month,1,'"),month,Ssis.Str("01')")));
        var f = p.DataFlow("Export territory sales");
        var orders = f.SourceFromVariable("Read monthly orders",src,"User::OrderQuery");
        var lookup = f.Lookup("Find customer",orders.Out(),dw,"SELECT CustomerID,TerritoryID,CustomerType FROM stg.Customer",new[]{"CustomerID"},new[]{"TerritoryID","CustomerType"});
        f.RowCount("Count unmatched orders",lookup.NoMatch,"User::RowsRejected");
        var totals = f.Aggregate("Summarize orders",lookup.Match,Agg.GroupBy("TerritoryID"),Agg.GroupBy("CustomerType"),Agg.CountAll("OrderCount"),Agg.Sum("TotalDue"));
        var metrics = f.Derived("Calculate sales metrics",totals.Out(),
            new Col("AvgOrderValue","numeric(18,2)","(DT_NUMERIC,18,2)ROUND((DT_NUMERIC,28,8)TotalDue / (DT_NUMERIC,20,0)OrderCount,2)"),
            new Col("SalesBand","wstr(6)","TotalDue >= 50000 ? \"High\" : \"Normal\""));
        var sorted = f.Sort("Sort by territory and type",metrics.Out(),new[]{"TerritoryID","CustomerType"});
        var counted = f.RowCount("Count file rows",sorted.Out(),"User::RowsLoaded");
        f.FlatFileDest("Write territory sales",counted.Out(),"Sales CSV",Path.Combine(folder,"TerritorySales_202611.csv"),
            new[]{"TerritoryID","CustomerType","OrderCount","TotalDue","AvgOrderValue","SalesBand"});
        p.Connections["Sales CSV"].Expr("ConnectionString","@[User::ExportFile]");
        f.Task.DelayValidation = true;
        p.Chain(create,f.Task,log);
    }

    static int Main()
    {
        string folder = Path.GetFullPath("out");
        var project = new SsisProject("CustomerSales");
        project.Param("LoadDate",TypeCode.DateTime,new DateTime(2026,11,1));
        project.Param("ExportFolder",TypeCode.String,folder);
        var src = project.OleDb("Source","localhost","SsisCmp_Source");
        var dw = project.OleDb("Warehouse","localhost","SsisCmp_r15_astra62low_skill");
        Stage(project.Package("Stg_Customer"),src,dw);
        Export(project.Package("Export_TerritorySales"),src,dw,folder);
        return project.Save(Path.GetFullPath("CustomerSales.ispac")) == 0 ? 0 : 2;
    }
}
