---
name: ssis-agent-kit
description: Create, change, run and debug SQL Server Integration Services (SSIS) projects and packages for SQL Server 2016-2025 from C# code, without Visual Studio - .dtsx, .ispac and .dtproj files, parameters, connection managers, control flow, data flows and SSIS expressions. Use for any request to build or change an SSIS package or project, generate .dtsx/.ispac files, run packages with dtexec, or debug SSIS validation and runtime errors.
---

# SSIS Agent Kit

Build SSIS projects **in C#** with the kit's helper library `<kit>/lib/SsisKit.cs` (`<kit>` = this skill's folder). One `Build.cs`
per project is the source of truth; regenerate instead of editing `.dtsx` XML. **Never open or run Visual Studio / devenv.**
Targets SQL Server 2025 (SSIS 17) by default; for 2016, 2017, 2019 or 2022 add `-Target <year>` to `build.ps1`.
Do not read `README.md`, `SsisKit.cs` or the scripts' source: this file and `<kit>/ref/` cover them. There is no example of *your*
project - write it from an example and the API below: one ~100-line `Build.cs` and a few build/run cycles of seconds. Keep going
until every package has run successfully; if command output is cut off, re-run it narrower instead of stopping.

**Read the modules your task needs in one turn, together with the schemas and the example:**
- `<kit>/ref/dataflow.md` - Lookup, Aggregate, flat-file output, sources filtered by a parameter, audit rows, expressions, all signatures
- `<kit>/ref/file-sources.md` - reading CSV/text files, bad rows to an error table
- `<kit>/ref/control-flow.md` - Foreach file loop, For Loop, Expression Task, File System copy/move/delete, Execute Package
- `<kit>/ref/connections.md` - ADO.NET and ODBC
- `<kit>/ref/transforms.md` - Union All, Merge Join, Slowly Changing Dimension, OLE DB Command, components without a helper
- `<kit>/ref/troubleshooting.md` - failures without a clear message, dtexec, sqlcmd, older SQL Server, changing an existing package

## Workflow

1. **Schemas**: `sqlcmd -S <server> -E -W -s "|" -d <db> -Q "SELECT TABLE_SCHEMA,TABLE_NAME,COLUMN_NAME,DATA_TYPE,CHARACTER_MAXIMUM_LENGTH,IS_NULLABLE FROM INFORMATION_SCHEMA.COLUMNS WHERE ..."`.
   Destination types decide your column types (nvarchar -> `wstr(n)`, varchar -> `str(n)`, date -> `dbdate`, money -> `cy`, bigint -> `i8`).
2. **Copy `<kit>/examples/CustomerSales/Build.cs`** to your folder and adapt it (params, connections, Execute SQL with an expression,
   Derived Column, Conditional Split, Row Count, Lookup, Aggregate, Sort, Flat File output). Also: `examples/Smoke` (Sequence,
   parameterised source, Multicast, Data Conversion), `examples/Extras` (Union All, Merge Join, SCD, Foreach loop).
   `<kit>/examples/Ingest/Build.cs` adds Flat File Source with error rows, File System archive, ADO.NET/ODBC, For Loop,
   Expression Task and Execute Package.
3. **Build, validate, run and write the project in one call**:
   `powershell -NoProfile -ExecutionPolicy Bypass -File <kit>/scripts/build.ps1 -Source Build.cs [program args] -Run * -Param "LoadDate=2026-10-15,ExportFolder=C:\out" -Dtproj <projectFolder>`
   compiles your program with the kit and runs it (validates every package, saves the `.ispac`), then runs every package in project
   order with those parameters (stops at the first failure) and writes the `.dtproj`. It takes 15-30 s: give the command that long
   (e.g. Codex `yield_time_ms: 60000`) instead of returning early and polling it. Success = exit 0 and a `SAVED` line.
   Read every `WARN` line (unmapped or mismatched destination columns). `VALIDATE x: Failure (n errors)` lists the errors above it;
   compile errors on kit calls print a `HINT:`. One package again: `<kit>/scripts/run.ps1 -Ispac X.ispac -Package Name -Param "..."`.
4. **Check the data** with sqlcmd and the output files - validation does not catch mapping, truncation or data errors.
   sqlcmd may print accented text garbled: `SELECT UNICODE(SUBSTRING(Name, 4, 1))` shows what is really stored.
5. **Review**: `python -I <kit>/scripts/review.py X.ispac [requirements.md]` - rows dropped by unconnected outputs, unmapped columns,
   tasks starting in parallel, and a checklist of the spec's lines. `python -I <kit>/scripts/inspect.py X.ispac [Package]` shows what you built.

Run the commands from PowerShell (Git Bash drops the backslashes). `-Dtproj` (or `python -I <kit>/scripts/dtproj.py X.ispac <folder>`)
writes a VS 2026/SSDT `.dtproj`, `.sln` and the packages; if a deliverable must be "the .ispac built from the .dtproj", ship the generated `.ispac`.

## API

```csharp
// using System;  (+ Microsoft.SqlServer.Dts.Runtime / Microsoft.SqlServer.Dts.Pipeline.Wrapper if your own methods name SSIS types)
var proj = new SsisProject("Name");
proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026,11,1));   // $Project::LoadDate
var src = proj.OleDb("Source", "localhost", "SrcDb");                // project connection, MSOLEDBSQL, Windows auth
var p = proj.Package("Stg_X");                                       // always get packages from the project
p.Var("RowsLoaded", 0);                                              // type from the value: 0 Int32, "" String, DateTime
p.ExprVar("File", "", Ssis.PathJoin("@[$Project::ExportFolder]", Ssis.Str("x.csv")));  // evaluated; 2nd arg = design-time value
var t = p.SqlTask("SQL Truncate", dw, "TRUNCATE TABLE stg.X;");      // tasks also go on p.Sequence("SEQ") and on loops
t.Expr("SqlStatementSource", "\"INSERT ... \" + (DT_WSTR,12)@[User::RowsLoaded]");    // property expression (tasks, connections)
var mk = p.CreateFolder("FST Make folder", "User::Folder");          // File System Task; fine if the folder exists
var f = p.DataFlow("DFT Load");                                      // Flow methods return a Comp; outputs c.Out(), c.Out("Name")
var s = f.Source("SRC", src, "SELECT ...");                          // or SourceFromVariable(name, cm, "User::Sql") /
                                                                     //    SourceWithParams(name, cm, "... = ?", "$Project::LoadDate")
var d = f.Derived("DER", s.Out(), new Col("FullName", "wstr(110)", "UPPER(TRIM(LastName))"), new Col("LastName", "replace", "TRIM(LastName)"));
var sp = f.Split("SPL", d.Out(), "Default", "Rejects", "ISNULL(TerritoryID)", "Big", "Amount > 1000");   // sp.Out("Rejects")
var rc = f.RowCount("CNT", sp.Out("Default"), "User::RowsLoaded");
var lk = f.Lookup("LKP", rc.Out(), dw, "SELECT Id, Name FROM dim.X", new[]{"CustomerID=Id"}, new[]{"Name"});  // lk.Match, lk.NoMatch
var ag = f.Aggregate("AGG", lk.Match, Agg.GroupBy("Region"), Agg.Count("OrderID", "Orders"), Agg.Sum("Amount"));  // + CountAll CountDistinct Avg Min Max
var cv = f.Convert("CNV", ag.Out(), new Col("Orders64", "i8", "Orders"));   // Data Conversion: (newName, type, sourceColumn)
var so = f.Sort("SRT", cv.Out(), new[]{"Region", "-Amount"});               // "-" = descending
var mc = f.Multicast("MC", so.Out()); var b1 = f.NewOutput(mc); var b2 = f.NewOutput(mc);
f.OleDbDest("DST", b1, dw, "[stg].[X]");                                    // maps columns by name
f.FlatFileDest("FF", b2, "Export CSV", @"C:\out\x.csv", new[]{"Region", "Orders64"});  // CSV with header, locale 1033
p.Connections["Export CSV"].Expr("ConnectionString", "@[User::File]");      // file path at run time
var bad = f.RedirectErrors(comp);                                           // comp's bad rows: ErrorCode, ErrorColumn + its input columns
p.Chain(mk, t, f.Task);                                                     // success constraints, in this order
return proj.Save(@"C:\out\Name.ispac") == 0 ? 0 : 2;                        // validates every package, then saves
```
Types: `wstr(n) str(n) i1 i2 i4 i8 ui1..ui8 r4 r8 cy bool guid numeric(p,s) date dbdate dbtime dbtimestamp dbtimestamp2(s) bytes(n) text ntext`.
Expression helpers return SSIS expression text: `Ssis.Str("x")` (the only one that quotes), `Ssis.Cat(a, b, ...)`, `Ssis.PathJoin(folder, file)`,
`Ssis.IsoDate(d)` (yyyy-MM-dd), `Ssis.YyyyMm(d)`, `Ssis.FileName(path)`. **Use them instead of writing `\"` and `\\\\` by hand.**

## Rules that break builds and runs

- Write the generator in C#, not PowerShell (the pipeline COM API fails under PowerShell 5.1).
- Destination tables, and anything a source query reads, must exist **before** the build: metadata is read while building
  (a table the package itself creates: create it once with sqlcmd first, or the build fails in `Reinit`).
- One output feeds one component: same rows to several places -> `Multicast` + `NewOutput`; several into one -> `ref/transforms.md`.
- Column types must match the destination, or the run fails (`0xC02020F6`/`0xC020901C`) although validation passed: derive with the
  destination's type, CAST in the source SQL or use `f.Convert`. Aggregate counts are `ui8`: convert to `i8`/`i4` for bigint/int.
- In expressions refer to columns by name; never write lineage IDs (`#26`).
- Flat File destinations do not create folders ("Cannot open the datafile"): add `CreateFolder` before the data flow.
- A source reading its SQL from a variable needs a valid design-time value (the same query with `WHERE 1 = 0`).
- Harmless: "output column ... is not subsequently used" and "Folder already exists" (`run.ps1` marks them).

## Done checklist
- `build.ps1` exits 0, prints `SAVED`, and has no `WARN` lines you have not consciously accepted.
- Every package ran with `run.ps1` using the parameter values the task cares about (and the defaults), and the data/file contents were checked.
- `dtproj.py` printed `CONSISTENT` if a Visual Studio project is part of the deliverable.
- `review.py` shows no `WARN` you have not consciously accepted, and every requirement line it lists is met.
