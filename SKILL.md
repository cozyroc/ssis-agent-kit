---
name: ssis-agent-kit
description: Create, change, run and debug SQL Server Integration Services (SSIS) projects and packages for SQL Server 2016-2025 from C# code, without Visual Studio - .dtsx, .ispac and .dtproj files, parameters, connection managers, control flow, data flows and SSIS expressions. Use for any request to build or change an SSIS package or project, generate .dtsx/.ispac files, run packages with dtexec, or debug SSIS validation and runtime errors.
---

# SSIS Agent Kit

Build and change SSIS projects **in C#** with the kit's helper library `<kit>/lib/SsisKit.cs` (`<kit>` = this skill's folder), thin
helpers over Microsoft's SSIS object model. **Never open or run Visual Studio / devenv.** Builds for the newest SSIS
installed (`doctor.ps1` marks it); for another version add `-Target <year>` (2016-2025) to `build.ps1`. This file and `<kit>/ref/` cover the API, so start there.
When they do not answer something (a signature, what a helper sets, a component without a helper), search `SsisKit.cs` for that
method rather than reading it whole, or call the object model directly in your program. If command output is cut off, re-run it
narrower instead of stopping.

## Pick the workflow

Know before you start: server and databases, SQL Server version, which packages are **entry points** (started by a job or a
person) and which are children run by Execute Package, the parameter values to test with, what each package changes outside SSIS
(files moved or deleted, tables truncated, processes started), and whether existing IDs and names must stay. If the task does not
say and a guess could change files or data you were not asked to touch, ask.

- **Create** a project: one `Build.cs` (see Workflow) is the source of truth; change it and rebuild.
- **Change** a project: generated from a `Build.cs` you have -> edit it and rebuild. Made elsewhere (Visual Studio, another tool,
  another person) -> `<kit>/ref/existing.md`: open it with `SsisProject.Open`, change only what was asked, keep IDs and names;
  do not regenerate it from scratch.
- **Diagnose** a failing package: reproduce before changing anything. Run the entry point with the failing parameter values
  (`run.ps1`), read the first error rather than the last, look at the package with `inspect.py`, then `<kit>/ref/troubleshooting.md`.
  Fix the cause, then show that the same run succeeds.
- **Deploy** to an SSISDB catalog only when asked, to the server named. The `.ispac` is what gets deployed:
  `ISDeploymentWizard.exe /Silent /SourcePath:X.ispac /DestinationServer:<server> /DestinationPath:/SSISDB/<folder>/<project>`
  (next to dtexec). Then start an entry point from the catalog and check `SSISDB.catalog.executions` and `catalog.event_messages`.

**Read the modules your task needs in one turn, together with the schemas and the example:**
- `<kit>/ref/dataflow.md` - Lookup, Aggregate, flat-file output, sources filtered by a parameter, audit rows, expressions, all signatures
- `<kit>/ref/file-sources.md` - reading CSV/text files, bad rows to an error table, decimal commas and other locales
- `<kit>/ref/control-flow.md` - Foreach file loop, For Loop, Expression Task, File System copy/move/delete, Execute Package, event handlers (OnError logging)
- `<kit>/ref/incremental.md` - loading only new rows: watermark, Execute SQL results and `?` parameters, staging + MERGE, branching on a value or a failure
- `<kit>/ref/connections.md` - ADO.NET and ODBC
- `<kit>/ref/transforms.md` - Union All, Merge Join, Unpivot, Slowly Changing Dimension, OLE DB Command, components without a helper
- `<kit>/ref/existing.md` - **changing an existing project or package** (made elsewhere): open it, edit in place, keep IDs and names
- `<kit>/ref/troubleshooting.md` - failures without a clear message, dtexec, sqlcmd, other SQL Server versions

## Workflow

There is no example of *your* project: write it from an example and the API below, typically one ~100-line `Build.cs` and a few
build/run cycles of seconds.

1. **Schemas**: `sqlcmd -S <server> -E -W -s "|" -d <db> -Q "SELECT TABLE_SCHEMA,TABLE_NAME,COLUMN_NAME,DATA_TYPE,CHARACTER_MAXIMUM_LENGTH,IS_NULLABLE FROM INFORMATION_SCHEMA.COLUMNS WHERE ..."`.
   Destination types decide your column types (nvarchar -> `wstr(n)`, varchar -> `str(n)`, date -> `dbdate`, money -> `cy`, bigint -> `i8`).
2. **Copy `<kit>/examples/Starter/Build.cs`** to your folder and adapt it (params, connections, Execute SQL with an expression,
   Derived Column, Conditional Split, Row Count, Lookup, Aggregate, Sort, Flat File output). More in `<kit>/examples/`: `Extras`
   (Sequence, `?` source parameters, Multicast, Data Conversion, Union All, Merge Join, SCD, Foreach loop), `Files` (Flat File Source
   with error rows, File System move, ADO.NET/ODBC, For Loop, Expression Task, Execute Package), `Incremental` (watermark, Execute SQL
   results and parameters, MERGE, conditional and failure paths). They run on a demo shop database (`examples/setup.sql`): take the
   calls from them, and the tables, names and rules from your task.
3. **Build, validate, run and write the project in one call**:
   `powershell -NoProfile -ExecutionPolicy Bypass -File <kit>/scripts/build.ps1 -Source Build.cs [program args] -Run Main -Param "RunDate=2025-03-15,OutputFolder=C:\out" -Dtproj <projectFolder>`
   compiles your program with the kit and runs it (validates every package, saves the `.ispac`), then runs the listed packages in
   order with those parameters (stops at the first failure) and writes the `.dtproj`. List the **entry points** (`-Run Main,Export`);
   `-Run *` runs every package in project order and fits only when each one is independent: a child run on its own gets no values
   from its parent, and a package that moves files or truncates tables does that again on every run. Leave `-Run` out while you fix
   compile and validation errors. It takes 15-30 s: give the command that long
   (e.g. Codex `yield_time_ms: 60000`) instead of returning early and polling it. Success = exit 0 and a `SAVED` line.
   Read every `WARN` line (unmapped or mismatched destination columns). `VALIDATE x: Failure (n errors)` lists the errors above it;
   compile errors on kit calls print a `HINT:`. One package again: `<kit>/scripts/run.ps1 -Ispac X.ispac -Package Name -Param "..."`.
4. **Check the data** with sqlcmd and the output files, as in "Checking a run" below - validation does not catch mapping,
   truncation or data errors.
5. **Review**: `python -I <kit>/scripts/review.py X.ispac [requirements.md]` - rows dropped by unconnected outputs, unmapped columns,
   tasks starting in parallel, and a checklist of the spec's lines. `python -I <kit>/scripts/inspect.py X.ispac [Package]` shows what you built.

Run the commands from PowerShell (Git Bash drops the backslashes). `-Dtproj` (or `python -I <kit>/scripts/dtproj.py X.ispac <folder>`)
writes a VS 2026/SSDT `.dtproj`, `.sln` and the packages; if a deliverable must be "the .ispac built from the .dtproj", ship the generated `.ispac`.

## Checking a run

- Run the **entry points** with the parameter values the task cares about; children run through their parent.
- Check the data: row counts against the source, no duplicate keys, no NULLs in required columns, totals that should match;
  output files byte for byte where the format matters (header, delimiter, decimal separator, encoding).
- Know what a run changed before the next one: restore moved files and reset tables, or expect the difference.
  Incremental or restartable loads: run twice and check that the second run adds no duplicates.
- **Expected failures**: when the task says what happens on bad input or a failed step (error rows, OnError logging, a failure
  path, a restart from a checkpoint), cause it on purpose (a bad file, a failing parameter value), check the result, restore the input.
- sqlcmd may print accented text garbled: `SELECT UNICODE(SUBSTRING(Name, 4, 1))` shows what is really stored.

## API

```csharp
// using System;  (+ Microsoft.SqlServer.Dts.Runtime / Microsoft.SqlServer.Dts.Pipeline.Wrapper if your own methods name SSIS types)
var proj = new SsisProject("Name");
proj.Param("RunDate", TypeCode.DateTime, new DateTime(2025,3,15));   // $Project::RunDate
var src = proj.OleDb("Source", "localhost", "SrcDb");                // project connection, MSOLEDBSQL, Windows auth
var p = proj.Package("Load_Items");                                  // always get packages from the project
p.Var("RowsOut", 0);                                                 // type from the value: 0 Int32, "" String, DateTime
p.ExprVar("File", "", Ssis.PathJoin("@[$Project::OutputFolder]", Ssis.Str("x.csv")));  // evaluated; 2nd arg = design-time value
var t = p.SqlTask("SQL Truncate", dw, "TRUNCATE TABLE dw.Item;");    // tasks also go on p.Sequence("SEQ") and on loops
t.Expr("SqlStatementSource", "\"INSERT ... \" + (DT_WSTR,12)@[User::RowsOut]");       // property expression (tasks, connections)
var q = p.SqlTask("SQL Read", dw, "SELECT A, B FROM etl.State WHERE Name = ?").SqlParams("User::Name").ResultTo("User::A", "User::B");
                                                                     // ? <- variables; first row's columns -> variables (ResultSetTo: all rows)
var mk = p.CreateFolder("FST Make folder", "User::Folder");          // File System Task; fine if the folder exists
var f = p.DataFlow("DFT Load");                                      // Flow methods return a Comp; outputs c.Out(), c.Out("Name")
var s = f.Source("SRC", src, "SELECT ...");                          // or SourceFromVariable(name, cm, "User::Sql") /
                                                                     //    SourceWithParams(name, cm, "... >= ?", "User::From")
var d = f.Derived("DER", s.Out(), new Col("Label", "wstr(80)", "UPPER(TRIM(Title))"), new Col("Title", "replace", "TRIM(Title)"));
var sp = f.Split("SPL", d.Out(), "Default", "NoGroup", "ISNULL(GroupID)", "Big", "Amount > 1000");   // sp.Out("NoGroup")
var rc = f.RowCount("CNT", sp.Out("Default"), "User::RowsOut");
var lk = f.Lookup("LKP", rc.Out(), dw, "SELECT Id, Name FROM dw.Grp", new[]{"GroupID=Id"}, new[]{"Name"});  // lk.Match, lk.NoMatch
var ag = f.Aggregate("AGG", lk.Match, Agg.GroupBy("Name"), Agg.Count("ItemID", "Items"), Agg.Sum("Amount"));  // + CountAll CountDistinct Avg Min Max
var cv = f.Convert("CNV", ag.Out(), new Col("Items64", "i8", "Items"));     // Data Conversion: (newName, type, sourceColumn)
var so = f.Sort("SRT", cv.Out(), new[]{"Name", "-Amount"});                 // "-" = descending
var mc = f.Multicast("MC", so.Out()); var b1 = f.NewOutput(mc); var b2 = f.NewOutput(mc);
f.OleDbDest("DST", b1, dw, "[dw].[ItemSummary]");                           // maps columns by name
f.FlatFileDest("FF", b2, "Out CSV", @"C:\out\x.csv", new[]{"Name", "Items64"});  // CSV with header, locale 1033
p.Connections["Out CSV"].Expr("ConnectionString", "@[User::File]");         // file path at run time
var bad = f.RedirectErrors(comp);                                           // comp's bad rows: ErrorCode, ErrorColumn + its input columns
p.Chain(mk, t, f.Task);                                                     // success constraints, in this order
p.When(a, b, "@[User::RowsOut] > 0"); p.OnFailure(a, c); p.OnCompletion(a, d);   // run b if a succeeded and the expression holds, ...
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
- Every entry point ran with `run.ps1` using the parameter values the task cares about (and the defaults), children through
  their parents; the data/file contents were checked, and each failure behavior the task describes was triggered once and checked.
- Changing an existing project: the package IDs (`DTSID` on each `===` line of `inspect.py`) and the names that existed before are
  unchanged, and only what was asked differs (compare `inspect.py` before and after).
- `dtproj.py` printed `CONSISTENT` if a Visual Studio project is part of the deliverable.
- `review.py` shows no `WARN` you have not consciously accepted, and every requirement line it lists is met.
