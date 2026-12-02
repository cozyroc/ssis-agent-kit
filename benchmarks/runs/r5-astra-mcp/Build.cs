using System;
using System.IO;
using Microsoft.SqlServer.Dts.Runtime;

class Build {
    const string DateParam = "@[$Project::LoadDate]";
    static TaskHost Audit(Package p, ConnectionManager dw) {
        p.Var("RowsLoaded", 0);
        p.Var("RowsRejected", 0);
        return p.SqlTask("Audit run", dw, "SELECT 1").Expr("SqlStatementSource", Ssis.Cat(
            Ssis.Str("INSERT INTO etl.PackageRun(PackageName,LoadDate,RowsLoaded,RowsRejected) VALUES(N'"),
            "@[System::PackageName]", Ssis.Str("','"), Ssis.IsoDate(DateParam), Ssis.Str("',"),
            "(DT_WSTR,12)@[User::RowsLoaded]", Ssis.Str(","), "(DT_WSTR,12)@[User::RowsRejected]", Ssis.Str(")")));
    }

    static int Main(string[] args) {
        var proj = new SsisProject("CustomerSales");
        string folder = Path.GetFullPath("out");
        Directory.CreateDirectory(folder);
        proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026,11,1));
        proj.Param("ExportFolder", TypeCode.String, folder);
        var src = proj.OleDb("Source","localhost","SsisCmp_Source");
        var dw = proj.OleDb("Warehouse","localhost","SsisCmp_R5_Astra");
        var p = proj.Package("Stg_Customer");
        var audit = Audit(p,dw);
        var clear = p.SqlTask("Clear staging",dw,"TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject");
        var f = p.DataFlow("Stage customers");
        var s = f.Source("Read customers",src,@"SELECT c.CustomerID,c.AccountNumber,c.StoreID,c.TerritoryID,p.LastName,p.FirstName,e.EmailAddress
            FROM Sales.Customer c JOIN Person.Person p ON c.PersonID=p.BusinessEntityID
            LEFT JOIN Person.EmailAddress e ON p.BusinessEntityID=e.BusinessEntityID");
        var derived = f.Derived("Customer attributes",s.Out(),
            new Col("FullName","wstr(110)","(DT_WSTR,110)(UPPER(TRIM(LastName)) + \", \" + TRIM(FirstName))"),
            new Col("CustomerType","wstr(10)","(DT_WSTR,10)(ISNULL(StoreID) ? \"Individual\" : \"Store\")"),
            new Col("EmailDomain","wstr(50)","(DT_WSTR,50)(ISNULL(EmailAddress) ? \"(none)\" : LOWER(RIGHT(EmailAddress,LEN(EmailAddress)-FINDSTRING(EmailAddress,\"@\",1))))"),
            new Col("LoadDate","dbdate","(DT_DBDATE)"+DateParam));
        var split = f.Split("Check territory",derived.Out(),"Accepted","Rejected","ISNULL(TerritoryID)");
        var accepted = f.RowCount("Count accepted",split.Out("Accepted"),"User::RowsLoaded");
        f.OleDbDest("Load customers",accepted.Out(),dw,"[stg].[Customer]");
        var reason = f.Derived("Record reason",split.Out("Rejected"),new Col("RejectReason","wstr(50)","(DT_WSTR,50)\"Missing TerritoryID\""));
        var rejected = f.RowCount("Count rejects",reason.Out(),"User::RowsRejected");
        f.OleDbDest("Load rejects",rejected.Out(),dw,"[stg].[CustomerReject]");
        p.Chain(clear,f.Task,audit);

        var e = proj.Package("Export_TerritorySales");
        var exportAudit = Audit(e,dw);
        var ym = Ssis.YyyyMm(DateParam);
        e.ExprVar("Folder",folder,"@[$Project::ExportFolder]");
        var mk = e.CreateFolder("Create export folder","User::Folder");
        e.ExprVar("ExportFile","",Ssis.PathJoin("@[$Project::ExportFolder]",Ssis.Cat(Ssis.Str("TerritorySales_"),ym,Ssis.Str(".csv"))));
        string query = "SELECT SalesOrderID,CustomerID,TotalDue FROM Sales.SalesOrderHeader WHERE ";
        e.ExprVar("OrderQuery",query+"1=0",Ssis.Cat(Ssis.Str(query+"OrderDate >= '"),ym,Ssis.Str("01' AND OrderDate < DATEADD(month,1,'"),ym,Ssis.Str("01')")));
        var flow = e.DataFlow("Export territory sales");
        var orders = flow.SourceFromVariable("Read monthly orders",src,"User::OrderQuery");
        var lookup = flow.Lookup("Match customer",orders.Out(),dw,"SELECT CustomerID,TerritoryID,CustomerType FROM stg.Customer",new[]{"CustomerID"},new[]{"TerritoryID","CustomerType"});
        flow.RowCount("Count unmatched",lookup.NoMatch,"User::RowsRejected");
        var grouped = flow.Aggregate("Group sales",lookup.Match,Agg.GroupBy("TerritoryID"),Agg.GroupBy("CustomerType"),Agg.Count("SalesOrderID","OrderCount"),Agg.Sum("TotalDue","TotalDue"));
        var metrics = flow.Derived("Calculate metrics",grouped.Out(),
            new Col("AvgOrderValue","numeric(18,2)","(DT_NUMERIC,18,2)ROUND((DT_DECIMAL,8)TotalDue / (DT_DECIMAL,0)OrderCount,2)"),
            new Col("SalesBand","wstr(6)","(DT_WSTR,6)(TotalDue >= 50000 ? \"High\" : \"Normal\")"));
        var sorted = flow.Sort("Sort territory and type",metrics.Out(),new[]{"TerritoryID","CustomerType"});
        var rows = flow.RowCount("Count file rows",sorted.Out(),"User::RowsLoaded");
        flow.FlatFileDest("Write sales",rows.Out(),"Export CSV",Path.Combine(folder,"TerritorySales_202611.csv"),new[]{"TerritoryID","CustomerType","OrderCount","TotalDue","AvgOrderValue","SalesBand"});
        e.Connections["Export CSV"].Expr("ConnectionString","@[User::ExportFile]");
        e.Chain(mk,flow.Task,exportAudit);
        return proj.Save("CustomerSales.ispac")==0 ? 0 : 2;
    }
}
