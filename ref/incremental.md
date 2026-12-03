## Module: incremental loads, Execute SQL results and parameters, conditional and failure paths

**Recipe** (full program: `<kit>/examples/Incremental/Build.cs`): read the watermark, load what is newer, fold it in, move the watermark.
```csharp
p.Var("Feed", "sales"); p.Var("After", new DateTime(2000, 1, 1)); p.Var("RowsIn", 0);       // the variables' types decide the ? types
p.ExprVar("UpTo", new DateTime(2000, 1, 1), "@[$Project::UpTo]");    // a fixed upper bound keeps a run repeatable
var get = p.SqlTask("SQL Read watermark", dw, "SELECT LoadedUpTo FROM etl.LoadState WHERE Feed = ?")
           .SqlParams("User::Feed").ResultTo("User::After");          // first row, column 0 -> User::After
var clear = p.SqlTask("SQL Clear stage", dw, "TRUNCATE TABLE stage.Daily;");
var f = p.DataFlow("DFT New rows");
var s = f.SourceWithParams("SRC New", src, "SELECT ... FROM dbo.Sale WHERE SoldAt > ? AND SoldAt <= ?", "User::After", "User::UpTo");
var rc = f.RowCount("CNT Rows in", s.Out(), "User::RowsIn");
// ... Multicast: detail rows -> fact table, Aggregate -> stage table
var merge = p.SqlTask("SQL Merge", dw, "MERGE dw.Daily AS t USING stage.Daily AS s ON t.Day = s.Day " +
    "WHEN MATCHED THEN UPDATE SET Amount = t.Amount + s.Amount WHEN NOT MATCHED THEN INSERT (Day, Amount) VALUES (s.Day, s.Amount);");
var advance = p.SqlTask("SQL Advance", dw, "UPDATE etl.LoadState SET LoadedUpTo = ? WHERE Feed = ?").SqlParams("User::UpTo", "User::Feed");
p.Chain(get, clear, f.Task, merge, advance);
p.When(advance, logLoaded, "@[User::RowsIn] > 0");     // success AND expression
p.When(advance, logEmpty, "@[User::RowsIn] == 0");
p.OnFailure(f.Task, logFailed);                        // runs only if the data flow fails; merge and advance do not run then
```
Advance the watermark to the bound you loaded up to (or `MAX(key)` of what arrived), in the same run, after the data is in.
A key watermark (`WHERE ID > ?`) works the same way with an `Int32`/`Int64` variable.

**Signatures**
```csharp
TaskHost sqlTask.ResultTo(params string[] variables)      // ResultSetType SingleRow; column i -> variables[i] (a variable per column)
TaskHost sqlTask.ResultSetTo(string objectVariable)       // full result set: all rows into an Object variable (for a Foreach ADO loop)
TaskHost sqlTask.SqlParams(params string[] variables)     // ? markers in order (OLE DB: names 0, 1, 2 ...); input direction;
                                                          // types from the variables: Int16/32/64, Boolean, Double, Decimal, DateTime, String
PrecedenceConstraint parent.When(from, to, string expression, bool afterSuccess = true)   // false: expression only, whatever the outcome
PrecedenceConstraint parent.OnFailure(from, to)           PrecedenceConstraint parent.OnCompletion(from, to)
```

- A single-row result with **no row** fails the task ("The result binding ... single row"): make the query always return one row
  (`SELECT ISNULL(MAX(x), 0)`, or seed the state table).
- For a `DateTime` variable, return `datetime` (`CAST(x AS datetime)` for a `datetime2` column). `ResultTo` binds the columns
  by position, so the order of the SELECT list matters.
- Branches: two constraints into one task mean "both" by default. Give each path its own target task, or set
  `LogicalAnd = false` on the returned constraints for "any of them".
- A failure handled by an `OnFailure` path still makes the package fail (it counts as an error). That is right for a failed
  load; when the handler fully recovers, raise `p.MaximumErrorCount` (or the container's) so the package ends in success.
- Rows the fact table already has (a watermark set back) fail the destination on its primary key: keep the source range and the
  watermark consistent, or load through staging and `MERGE`/`NOT EXISTS`.
- `inspect.py` prints `RESULT`, `PARAM ?` and `FLOW ... WHEN / ON FAILURE` lines: check them after the build.
