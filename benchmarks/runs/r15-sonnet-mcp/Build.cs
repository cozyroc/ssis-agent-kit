using System;
using System.IO;

class B {
  static string Log(string name) {
    return "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded, RowsRejected) VALUES (N'\" + @[System::PackageName] + \"', '\" + "
      + Ssis.IsoDate("@[$Project::LoadDate]") + " + \"', \" + (DT_WSTR,12)@[User::RowsLoaded] + \", \" + (DT_WSTR,12)@[User::RowsRejected] + \");\"";
  }
  static int Main(string[] args) {
    string root = @"<bench>\r15-sonnet55low-mcp";
    var proj = new SsisProject("CustomerSales");
    proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026, 11, 1));
    proj.Param("ExportFolder", TypeCode.String, root + @"\out");
    var src = proj.OleDb("Source", "localhost", "SsisCmp_Source");
    var dw = proj.OleDb("Warehouse", "localhost", "SsisCmp_r15_sonnet55low_mcp");

    // Package 1
    var p = proj.Package("Stg_Customer");
    p.Var("RowsLoaded", 0); p.Var("RowsRejected", 0);
    var t1 = p.SqlTask("SQL Truncate staging", dw, "TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");
    var f = p.DataFlow("DFT Load customers");
    var s = f.Source("SRC Customer", src,
      "SELECT c.CustomerID, c.AccountNumber, c.StoreID, c.TerritoryID, p.FirstName, p.LastName, e.EmailAddress " +
      "FROM Sales.Customer c JOIN Person.Person p ON c.PersonID = p.BusinessEntityID " +
      "LEFT JOIN Person.EmailAddress e ON e.BusinessEntityID = p.BusinessEntityID");
    var d = f.Derived("DER Columns", s.Out(),
      new Col("FullName", "wstr(110)", "UPPER(TRIM(LastName)) + \", \" + TRIM(FirstName)"),
      new Col("CustomerType", "wstr(10)", "ISNULL(StoreID) ? \"Individual\" : \"Store\""),
      new Col("EmailDomain", "wstr(50)", "ISNULL(EmailAddress) ? \"(none)\" : LOWER(SUBSTRING(EmailAddress, FINDSTRING(EmailAddress, \"@\", 1) + 1, LEN(EmailAddress)))"),
      new Col("LoadDate", "dbdate", "(DT_DBDATE)@[$Project::LoadDate]"));
    var sp = f.Split("SPL Territory", d.Out(), "Default", "Rejects", "ISNULL(TerritoryID)");
    var rej = f.Derived("DER Reject", sp.Out("Rejects"), new Col("RejectReason", "wstr(50)", "\"Missing TerritoryID\""));
    var rc2 = f.RowCount("CNT Rejected", rej.Out(), "User::RowsRejected");
    f.OleDbDest("DST Reject", rc2.Out(), dw, "[stg].[CustomerReject]");
    var rc1 = f.RowCount("CNT Loaded", sp.Out("Default"), "User::RowsLoaded");
    f.OleDbDest("DST Customer", rc1.Out(), dw, "[stg].[Customer]");
    var l1 = p.SqlTask("SQL Log run", dw, "SELECT 1");
    l1.Expr("SqlStatementSource", Log("x"));
    p.Chain(t1, f.Task, l1);

    // Package 2
    var q = proj.Package("Export_TerritorySales");
    q.Var("RowsLoaded", 0); q.Var("RowsRejected", 0);
    string ym = Ssis.YyyyMm("@[$Project::LoadDate]");
    q.ExprVar("ExportFile", "", Ssis.PathJoin("@[$Project::ExportFolder]", Ssis.Cat(Ssis.Str("TerritorySales_"), ym, Ssis.Str(".csv"))));
    q.ExprVar("Folder", "", "@[$Project::ExportFolder]");
    string baseSql = "SELECT SalesOrderID, CustomerID, TotalDue FROM Sales.SalesOrderHeader WHERE ";
    q.ExprVar("SourceQuery", baseSql + "1 = 0",
      "\"" + baseSql + "OrderDate >= '\" + " + ym + " + \"01' AND OrderDate < DATEADD(month, 1, '\" + " + ym + " + \"01')\"");
    var mk = q.CreateFolder("FST Make export folder", "User::Folder");
    var g = q.DataFlow("DFT Export");
    var s2 = g.SourceFromVariable("SRC Orders", src, "User::SourceQuery");
    var lk = g.Lookup("LKP Customer", s2.Out(), dw, "SELECT CustomerID, TerritoryID, CustomerType FROM stg.Customer",
      new[] { "CustomerID" }, new[] { "TerritoryID", "CustomerType" });
    g.RowCount("CNT Unmatched", lk.NoMatch, "User::RowsRejected");
    var ag = g.Aggregate("AGG", lk.Match, Agg.GroupBy("TerritoryID"), Agg.GroupBy("CustomerType"),
      Agg.Count("SalesOrderID", "OrderCount"), Agg.Sum("TotalDue"));
    var d2 = g.Derived("DER Metrics", ag.Out(),
      new Col("AvgOrderValue", "numeric(18,2)", "(DT_NUMERIC,18,2)ROUND((DT_R8)TotalDue / (DT_R8)OrderCount, 2)"),
      new Col("SalesBand", "wstr(10)", "TotalDue >= (DT_CY)50000 ? \"High\" : \"Normal\""));
    var so = g.Sort("SRT", d2.Out(), new[] { "TerritoryID", "CustomerType" });
    var rc = g.RowCount("CNT Loaded", so.Out(), "User::RowsLoaded");
    g.FlatFileDest("FF Export", rc.Out(), "Export CSV", root + @"\out\x.csv",
      new[] { "TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand" });
    q.Connections["Export CSV"].Expr("ConnectionString", "@[User::ExportFile]");
    var l2 = q.SqlTask("SQL Log run", dw, "SELECT 1");
    l2.Expr("SqlStatementSource", Log("x"));
    q.Chain(mk, g.Task, l2);

    return proj.Save(root + @"\CustomerSales.ispac") == 0 ? 0 : 2;
  }
}
