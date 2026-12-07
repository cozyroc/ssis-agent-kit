// Reference solution for benchmarks/task-dimension (not shown to agents). Build with -Target 2019.
// Needs work.T1 (CustomerID, Name, Email) and work.T2 (CustomerID, Name, City, Segment, Email) in the warehouse.
using System;
using System.IO;

static class Build
{
    static int Main(string[] args)
    {
        string outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "out");
        string wh = args.Length > 1 ? args[1] : "SsisCmp_WH_DimRef";
        var proj = new SsisProject("CustomerDim");
        proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026, 11, 1));
        var dw = proj.OleDb("Warehouse", "localhost", wh);
        var p = proj.Package("LoadDimCustomer");
        foreach (var v in new[] { "Inserted", "NewVersions", "Updated", "Closed" }) p.Var(v, 0);
        string day = Ssis.IsoDate("@[$Project::LoadDate]");
        string q(string a, string b = null) => b == null ? Ssis.Str(a) : Ssis.Cat(Ssis.Str(a), day, Ssis.Str(b));

        var clear = p.SqlTask("SQL Clear work", dw, "TRUNCATE TABLE work.T1; TRUNCATE TABLE work.T2;");

        var f = p.DataFlow("DFT Detect changes");
        var s = f.Source("SRC Customer", dw, "SELECT CustomerID, Name, City, Segment, Email FROM src.Customer");
        var lk = f.Lookup("LKP Current row", s.Out(), dw,
            "SELECT CustomerID AS DCustomerID, Name AS DName, City AS DCity, Segment AS DSegment, Email AS DEmail FROM dw.DimCustomer WHERE IsCurrent = 1",
            new[] { "CustomerID=DCustomerID" }, new[] { "DName", "DCity", "DSegment", "DEmail" });
        var cn = f.RowCount("CNT Inserted", lk.NoMatch, "User::Inserted");
        var nd = f.Derived("DER New row", cn.Out(),
            new Col("ValidFrom", "dbdate", "(DT_DBDATE)@[$Project::LoadDate]"), new Col("IsCurrent", "bool", "(DT_BOOL)1"));
        f.OleDbDest("DST New customers", nd.Out(), dw, "[dw].[DimCustomer]");

        var mc = f.Multicast("MC Existing", lk.Match);
        var s2 = f.Split("SPL Type 2", f.NewOutput(mc), "Same", "Type2", "City != DCity || Segment != DSegment");
        var c2 = f.RowCount("CNT NewVersions", s2.Out("Type2"), "User::NewVersions");
        f.OleDbDest("DST Type 2", c2.Out(), dw, "[work].[T2]");
        var s1 = f.Split("SPL Type 1", f.NewOutput(mc), "Same", "Type1",
            "Name != DName || ISNULL(Email) != ISNULL(DEmail) || REPLACENULL(Email, \"\") != REPLACENULL(DEmail, \"\")");
        var c1 = f.RowCount("CNT Updated", s1.Out("Type1"), "User::Updated");
        f.OleDbDest("DST Type 1", c1.Out(), dw, "[work].[T1]");

        var apply = p.SqlTask("SQL Apply changes", dw, "SELECT 1").Expr("SqlStatementSource", Ssis.Cat(
            q("UPDATE d SET Name = t.Name, Email = t.Email FROM dw.DimCustomer d JOIN work.T1 t ON t.CustomerID = d.CustomerID; " +
              "UPDATE d SET ValidTo = DATEADD(day, -1, '", "'), IsCurrent = 0 FROM dw.DimCustomer d JOIN work.T2 t ON t.CustomerID = d.CustomerID WHERE d.IsCurrent = 1; "),
            q("INSERT dw.DimCustomer (CustomerID, Name, City, Segment, Email, ValidFrom, ValidTo, IsCurrent) SELECT CustomerID, Name, City, Segment, Email, '", "', NULL, 1 FROM work.T2;")));
        var close = p.SqlTask("SQL Close removed", dw, "SELECT 0 AS Closed").Expr("SqlStatementSource",
            q("SET NOCOUNT ON; UPDATE dw.DimCustomer SET ValidTo = DATEADD(day, -1, '", "'), IsCurrent = 0 WHERE IsCurrent = 1 AND CustomerID NOT IN (SELECT CustomerID FROM src.Customer); SELECT @@ROWCOUNT AS Closed;"))
            .ResultTo("User::Closed");
        var log = p.SqlTask("SQL Log", dw, "SELECT 1").Expr("SqlStatementSource", Ssis.Cat(
            q("INSERT etl.LoadLog (LoadDate, Inserted, NewVersions, Updated, Closed) VALUES ('", "', "),
            "(DT_WSTR,12)@[User::Inserted]", Ssis.Str(", "), "(DT_WSTR,12)@[User::NewVersions]", Ssis.Str(", "),
            "(DT_WSTR,12)@[User::Updated]", Ssis.Str(", "), "(DT_WSTR,12)@[User::Closed]", Ssis.Str(")")));
        p.Chain(clear, f.Task, apply, close, log);
        return proj.Save(Path.Combine(outDir, "CustomerDim.ispac")) == 0 ? 0 : 2;
    }
}
