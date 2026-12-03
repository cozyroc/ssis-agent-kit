## Module: data flow details, recipes, expressions

**Recipes**
```csharp
// Source filtered to the calendar month of a DateTime parameter: build the SQL in an expression variable.
string ym = Ssis.YyyyMm("@[$Project::LoadDate]");
p.ExprVar("SourceQuery", "SELECT OrderID, CustomerID, Amount FROM dbo.Orders WHERE 1 = 0",      // design-time value: valid, empty
    "\"SELECT OrderID, CustomerID, Amount FROM dbo.Orders WHERE OrderDate >= '\" + " + ym + " + \"01' AND OrderDate < DATEADD(month, 1, '\" + " + ym + " + \"01')\"");
var s = f.SourceFromVariable("SRC Orders in month", src, "User::SourceQuery");

// Lookup: count and drop rows with no match (they must not fail the package).
var lk = f.Lookup("LKP Customer", s.Out(), dw, "SELECT CustomerID, Region FROM dim.Customer", new[]{"CustomerID"}, new[]{"Region"});
f.RowCount("CNT Unmatched", lk.NoMatch, "User::RowsRejected");   // nothing after it = rows are dropped
// continue with lk.Match

// Audit row after the data flow, SQL built by a property expression (Row Count variables are already set then).
p.SqlTask("SQL Log run", dw, "SELECT 1").Expr("SqlStatementSource",
    "\"INSERT INTO etl.PackageRun (PackageName, LoadDate, RowsLoaded) VALUES (N'\" + @[System::PackageName] + \"', '\" + "
    + Ssis.IsoDate("@[$Project::LoadDate]") + " + \"', \" + (DT_WSTR,12)@[User::RowsLoaded] + \");\"");

// Export file name from parameters; make sure the folder exists first.
p.ExprVar("Folder", "", "@[$Project::ExportFolder]");
p.ExprVar("ExportFile", "", Ssis.PathJoin("@[$Project::ExportFolder]", Ssis.Cat(Ssis.Str("Sales_"), ym, Ssis.Str(".csv"))));
var mk = p.CreateFolder("FST Make export folder", "User::Folder");
// ... f.FlatFileDest(..., "Export CSV", initialPath, columns); p.Connections["Export CSV"].Expr("ConnectionString", "@[User::ExportFile]");
p.Chain(mk, f.Task);
```

**All signatures of the core calls**
```csharp
Parameter proj.Param(string name, TypeCode type, object value, bool required = false)
int       proj.Save(string ispacPath)          // validation error count (+1 if the save failed)
Variable  p.ExprVar(string name, object initial, string expr)   // a source reading SQL from it gets metadata from "initial"
Flow      parent.DataFlow(Package p, string name)  /  p.DataFlow(string name)      // parent = package, Sequence or loop
Sequence  parent.Sequence(string name)         string Ssis.SafeName(name)     // object name without invalid characters
Split(name, from, defaultOutputName, params string[] nameExprPairs)              // "Big", "Amount > 1000", "Small", "Amount < 10"
Lookup(name, from, cm, refSql, string[] joins, string[] returns, string noMatch = "redirect")   // joins "In=Ref" or "Same"
Aggregate(name, from, params Agg[] aggs)       // Agg.GroupBy(c) Count(c,out) CountAll(out) CountDistinct(c,out) Sum(c[,out]) Avg Min Max;
                                               // output column = out if given, else the input column's name (Sum("TotalDue") -> TotalDue)
Sort(name, from, string[] keys, bool removeDuplicates = false)
OleDbDest(name, from, cm, "[schema].[table]", fastLoadOptions = "TABLOCK,CHECK_CONSTRAINTS")
FlatFileDest(name, from, connName, initialPath, string[] columns = null, string delimiter = ",", bool header = true)
```

**Lookup**: reference columns come back with the reference query's types, and join columns must have identical types on both sides -
`CAST` in the reference SQL (e.g. `CAST(Code AS varchar(10))`) when the input is `str` and the table is `nvarchar`. Unmatched rows:
`noMatch: "redirect"` (default) sends them to `lk.NoMatch` (count them with a Row Count and leave it unattached, or send them somewhere),
`"ignore"` passes NULLs, `"fail"` fails the package.

**Aggregate**: Count/CountAll give `DT_UI8`, CountDistinct `DT_UI4`. **Avg over money (`DT_CY`) is imprecise** (548.1923 vs exact
548.2014): use Sum + Count and divide in a Derived Column.

**Flat File output**: the kit writes `wstr` columns as non-Unicode `str` (fine for CSV). Header names are the upstream column names -
name your columns as the file needs. Any numeric type can go straight to a file (`DT_UI8` counts need no conversion). `DT_CY` is
written without trailing zeros (`22360.2`); for a fixed number of decimals derive `(DT_NUMERIC,18,2)` or a formatted string.
**Locale**: packages follow the machine's locale unless LocaleID is set, so many non-English machines write decimal commas; the kit sets
1033 on packages, data flows and flat-file connections - keep it that way.

**Parameterised OLE DB source** (`?`): SQL Server must infer each parameter's type; inside functions (`MONTH(?)`, `YEAR(?)`) it often
cannot and metadata discovery fails - for date ranges use an expression variable (recipe above). Validation passes even with a broken
parameter mapping; only a real run catches it.

**Expressions (SSIS expression language, not T-SQL)**
- Strings use `"..."`; a literal backslash is `\\`. From C# that means `\"` and `"\\\\"` - easy to get wrong, and shell heredocs or
  file-writing tools sometimes halve backslashes. Use `Ssis.Str(...)` and `Ssis.PathJoin(...)`.
- Dates: `(DT_DBDATE)@[$Project::LoadDate]`; `YEAR()`, `MONTH()`, `DAY()`; `RIGHT("0" + (DT_WSTR,2)MONTH(d), 2)` to pad.
  Build SQL date literals as `yyyyMMdd` or `yyyy-MM-dd` text (`Ssis.IsoDate`). Never `(DT_WSTR,30)` a date: the format depends on the locale.
- NULL handling: `ISNULL(col) ? "x" : col`; conditional `cond ? a : b` (both branches are evaluated); string functions
  `TRIM UPPER LOWER SUBSTRING FINDSTRING REPLACE LEN RIGHT`.
- Numbers to text for SQL: `(DT_WSTR,12)@[User::RowsLoaded]`. Rounding: `ROUND(x, 2)`; cast to `(DT_NUMERIC,18,2)` for a fixed scale.
- Property expression SQL is evaluated just before the task runs, so Row Count variables are current for a logging task after the data flow.
