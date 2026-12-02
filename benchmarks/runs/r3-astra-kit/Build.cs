using System;
using System.IO;
using Microsoft.SqlServer.Dts.Runtime;

static class Build
{
    const string DateParam = "@[$Project::LoadDate]";
    static TaskHost Audit(Package p, ConnectionManager dw)
    {
        p.Var("RowsLoaded", 0);
        p.Var("RowsRejected", 0);
        var t = p.SqlTask("Log package run", dw, "SELECT 1");
        t.Expr("SqlStatementSource", "\"INSERT INTO etl.PackageRun(PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\" + @[System::PackageName] + \"', '\" + " + Ssis.IsoDate(DateParam) + " + \"', \" + (DT_WSTR,12)@[User::RowsLoaded] + \", \" + (DT_WSTR,12)@[User::RowsRejected] + \")\"");
        return t;
    }

    static int Main()
    {
        var proj = new SsisProject("CustomerSales");
        string folder = Path.GetFullPath("out");
        proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026,11,1));
        proj.Param("ExportFolder", TypeCode.String, folder);
        var src = proj.OleDb("Source", "localhost", "SsisCmp_Source");
        var dw = proj.OleDb("Warehouse", "localhost", "SsisCmp_R3_Astra");
        var p = proj.Package("Stg_Customer");
        var audit = Audit(p,dw);
        var reset = p.SqlTask("Clear staging",dw,"TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");
        var f = p.DataFlow("Stage customers");
        var s = f.Source("Read customers",src,"SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID, p.FirstName, p.LastName, e.EmailAddress FROM Sales.Customer c JOIN Person.Person p ON c.PersonID=p.BusinessEntityID LEFT JOIN Person.EmailAddress e ON e.BusinessEntityID=p.BusinessEntityID");
        var d = f.Derived("Customer attributes",s.Out(),
            new Col("FullName","wstr(110)","(DT_WSTR,110)(UPPER(TRIM(LastName)) + \", \" + TRIM(FirstName))"),
            new Col("CustomerType","wstr(10)","(DT_WSTR,10)(ISNULL(StoreID) ? \"Individual\" : \"Store\")"),
            new Col("EmailDomain","wstr(50)","(DT_WSTR,50)(ISNULL(EmailAddress) ? \"(none)\" : LOWER(RIGHT(EmailAddress,LEN(EmailAddress)-FINDSTRING(EmailAddress,\"@\",1))))"),
            new Col("LoadDate","dbdate","(DT_DBDATE)" + DateParam));
        var split = f.Split("Check territory",d.Out(),"Valid","Missing","ISNULL(TerritoryID)");
        var reason = f.Derived("Record reason",split.Out("Missing"),new Col("RejectReason","wstr(50)","(DT_WSTR,50)\"Missing TerritoryID\""));
        f.OleDbDest("Write rejects",f.RowCount("Count rejects",reason.Out(),"User::RowsRejected").Out(),dw,"[stg].[CustomerReject]");
        f.OleDbDest("Write customers",f.RowCount("Count customers",split.Out("Valid"),"User::RowsLoaded").Out(),dw,"[stg].[Customer]");
        p.Chain(reset,f.Task,audit);

        p = proj.Package("Export_TerritorySales");
        audit = Audit(p,dw);
        string ym = Ssis.YyyyMm(DateParam);
        p.ExprVar("Folder","","@[$Project::ExportFolder]");
        p.ExprVar("ExportFile","","@[$Project::ExportFolder] + \"\\\\TerritorySales_\" + " + ym + " + \".csv\"");
        var mkdir = p.CreateFolder("Create export folder","User::Folder");
        string select = "SELECT CustomerID, SalesOrderID, TotalDue FROM Sales.SalesOrderHeader WHERE ";
        p.ExprVar("OrdersSql",select+"1=0","\"" + select + "OrderDate >= '\" + " + ym + " + \"01' AND OrderDate < DATEADD(month,1,'\" + " + ym + " + \"01')\"");
        f = p.DataFlow("Export monthly sales");
        s = f.SourceFromVariable("Read monthly orders",src,"User::OrdersSql");
        var lk = f.Lookup("Find customer",s.Out(),dw,"SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",new[]{"CustomerID"},new[]{"TerritoryID","CustomerType"});
        f.RowCount("Count unmatched orders",lk.NoMatch,"User::RowsRejected");
        var ag = f.Aggregate("Summarize orders",lk.Match,Agg.GroupBy("TerritoryID"),Agg.GroupBy("CustomerType"),Agg.CountAll("OrderCount"),Agg.Sum("TotalDue"));
        d = f.Derived("Calculate average and band",ag.Out(),
            new Col("AvgOrderValue","numeric(18,2)","(DT_NUMERIC,18,2)ROUND((DT_NUMERIC,28,8)TotalDue / (DT_NUMERIC,18,0)OrderCount,2)"),
            new Col("SalesBand","wstr(6)","(DT_WSTR,6)(TotalDue >= 50000 ? \"High\" : \"Normal\")"));
        var sort = f.Sort("Order groups",d.Out(),new[]{"TerritoryID","CustomerType"});
        var counted = f.RowCount("Count file rows",sort.Out(),"User::RowsLoaded");
        f.FlatFileDest("Write territory sales",counted.Out(),"Export CSV",Path.Combine(folder,"TerritorySales_202611.csv"),new[]{"TerritoryID","CustomerType","OrderCount","TotalDue","AvgOrderValue","SalesBand"});
        p.Connections["Export CSV"].Expr("ConnectionString","@[User::ExportFile]");
        p.Chain(mkdir,f.Task,audit);
        return proj.Save(Path.GetFullPath("CustomerSales.ispac")) == 0 ? 0 : 2;
    }
}
