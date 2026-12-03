---
name: ssis-authoring
description: Build, modify, run and troubleshoot SSIS projects and packages (.dtsx, .ispac, .dtproj, project parameters, connection managers, data flows, SSIS expressions) from code with the SSIS 17 object model, without Visual Studio. Use for any request to create or change an SSIS package or project, generate .dtsx files, run packages with dtexec, or debug SSIS validation/runtime errors.
---

# SSIS authoring with SsisKit

You build SSIS projects **in C#** with the managed object model, using the thin helpers in
`lib/SsisKit.cs` (in this skill's folder, referred to as `<kit>` below). One `Build.cs` per project is
the source of truth; regenerate instead of editing `.dtsx` XML.
**Do not open or run Visual Studio / devenv** (no designer check, no `devenv /build`): it is slow,
`devenv.com /build` never exits, and the scripts below cover validation, running and project files.

**Everything you need is in `<kit>`:** `lib/SsisKit.cs` (the library), `scripts/build.ps1`, `scripts/run.ps1`,
`scripts/inspect.py`, `scripts/dtproj.py`, and `examples/*/Build.cs`. There is no ready-made example of *your* project -
that is expected: write your own `Build.cs` from the cheat sheet and API reference below (you should not need to read
`SsisKit.cs`). A typical two-package project takes one `Build.cs` of ~100 lines and a few build/run cycles of seconds each;
keep going until every package has run successfully. If command output is cut off, re-run it narrower instead of stopping.

## Workflow

1. **Read the schemas** you touch (`sqlcmd -S <server> -E -W -s "|" -d <db> -Q "SELECT TABLE_SCHEMA,TABLE_NAME,COLUMN_NAME,DATA_TYPE,CHARACTER_MAXIMUM_LENGTH,IS_NULLABLE FROM INFORMATION_SCHEMA.COLUMNS WHERE ..."`).
   Destination types decide your Derived Column types (nvarchar -> `wstr(n)`, varchar -> `str(n)`, date -> `dbdate`, money -> `cy`, bigint -> `i8`).
2. **Copy `<kit>/examples/CustomerSales/Build.cs`** into your working folder and adapt it. It shows every common piece:
   project params, project connections, Execute SQL with a property expression, expression variables,
   Derived Column, Conditional Split, Row Count, Lookup with a no-match branch, Aggregate, Sort, Flat File output.
   `<kit>/examples/Smoke/Build.cs` adds Sequence, parameterised source, Multicast, Data Conversion, replace-column, more aggregates.
   `<kit>/examples/Extras/Build.cs` adds Union All, Merge Join (with MarkSorted), a Type 1 Slowly Changing Dimension with an
   OLE DB Command, and a Foreach file loop.
   `<kit>/examples/Ingest/Build.cs` adds Flat File Source with bad rows redirected to an error table, File System copy/delete
   (archive), ADO.NET and ODBC sources and destinations, For Loop + Expression Task, and Execute Package with a parameter binding.
3. **Build + validate**: `powershell -NoProfile -ExecutionPolicy Bypass -File <kit>/scripts/build.ps1 -Source Build.cs <args for your program>`
   It compiles with SsisKit and runs your program, which validates every package and saves the `.ispac`.
   **Do steps 3, 4 and 6 in one call** once it builds: add `-Run * -Param "LoadDate=2026-10-15,ExportFolder=C:\out" -Dtproj <projectFolder>`
   (runs every package in project order with those parameters, stops at the first failure, then writes the `.dtproj`).
   Compile errors on kit calls print a `HINT:` line saying where the method is defined and what to call it on.
   Older SQL Server: `-Target 2019` (or 2016/2017/2022) builds with that SSIS version; `run.ps1` then picks the matching dtexec.
   `build.ps1` finds the compiler itself (the Roslyn `csc.exe` inside the VS folder - just a compiler binary, this is not
   "using Visual Studio" - else the .NET SDK's `csc.dll`); no `-Csc` needed. Parallel builds in different folders are safe.
   Exit 0 + a `SAVED` line = all packages validated and the `.ispac` is written. Read every `WARN` line - unmapped or
   mismatched destination columns appear there. `VALIDATE x: Failure (n errors)` lists the errors just above it.
4. **Run each package for real** (validation does not catch parameter-mapping, truncation or data errors):
   `powershell -NoProfile -ExecutionPolicy Bypass -File <kit>/scripts/run.ps1 -Ispac X.ispac -Package Name -Param "LoadDate=2026-10-15,ExportFolder=C:\out"`
   Then check the data with sqlcmd / the output files (accented text: see the sqlcmd gotcha).
5. **Review** what you built: `python -I <kit>/scripts/inspect.py X.ispac [PackageName]` (tasks, expressions, components, paths), and
   `python -I <kit>/scripts/review.py X.ispac [requirements.md]` - read-only check for what validation misses (rows dropped by unconnected
   outputs, unmapped destination columns, flat files without locale 1033, tasks starting in parallel) plus a checklist of the spec's lines.
6. **Project for Visual Studio users**: `python -I <kit>/scripts/dtproj.py X.ispac <projectFolder>` writes the `.dtproj`
   (VS 2026/SSDT layout, manifest copied from the .ispac so it is consistent), `.database`, `.sln` and unpacks the packages.
   If a deliverable must be "the .ispac built from the .dtproj", ship the generated `.ispac` - it is equivalent.

Iterate on steps 3-4 only; they take seconds. New machine, or a build/run failing for no visible reason:
`powershell -NoProfile -ExecutionPolicy Bypass -File <kit>/scripts/doctor.ps1` checks SSIS versions, compiler, OLE DB driver and SQL Server.
Run these commands from PowerShell: Bash (Git Bash) drops the backslashes in Windows paths.

## SsisKit cheat sheet

```csharp
// using System; using System.IO;   -- plus, if your own helper methods name SSIS types (Package, ConnectionManager,
// Executable, IDTSOutput100 ...):  using Microsoft.SqlServer.Dts.Runtime;  using Microsoft.SqlServer.Dts.Pipeline.Wrapper;
var proj = new SsisProject("Name");                                   // DontSaveSensitive
proj.Param("LoadDate", TypeCode.DateTime, new DateTime(2026,11,1));    // $Project::LoadDate
var src = proj.OleDb("Source", "localhost", "SrcDb");                 // project .conmgr, MSOLEDBSQL, Windows auth
var p = proj.Package("Stg_X");                                        // LocaleID 1033; use the returned object
p.Var("RowsLoaded", 0);                                               // Int32 variable (type from the initial value)
p.ExprVar("File", "", Ssis.PathJoin("@[$Project::Folder]", Ssis.Str("x.csv")));  // EvaluateAsExpression variable
var t = p.SqlTask("SQL Truncate", dw, "TRUNCATE TABLE stg.X;");       // also on a Sequence: p.Sequence("SEQ").SqlTask(...)
var mk = p.CreateFolder("FST Make export folder", "User::Folder");     // File System Task; String variable holds the path
t.Expr("SqlStatementSource", "\"INSERT ... \" + (DT_WSTR,12)@[User::RowsLoaded]");   // property expression (tasks, connections)
var f = p.DataFlow("DFT Load");
var s = f.Source("SRC", src, "SELECT ...");          // or SourceFromVariable(name, cm, "User::Sql") / SourceWithParams(name, cm, "...?...", "$Project::LoadDate")
var d = f.Derived("DER", s.Out(), new Col("FullName","wstr(110)","UPPER(TRIM(LastName))"), new Col("LastName","replace","TRIM(LastName)"));
var sp = f.Split("SPL", d.Out(), "Default", "Rejects", "ISNULL(TerritoryID)", "Big", "Amount > 1000");  // sp.Out("Rejects")
var rc = f.RowCount("CNT", sp.Out("Default"), "User::RowsLoaded");
var lk = f.Lookup("LKP", rc.Out(), dw, "SELECT Id, Name FROM dim.X", new[]{"CustomerID=Id"}, new[]{"Name"}, noMatch: "redirect"); // lk.Match / lk.NoMatch; "ignore" | "fail"
var ag = f.Aggregate("AGG", lk.Match, Agg.GroupBy("Region"), Agg.Count("OrderID","Orders"), Agg.Sum("Amount"));  // also CountAll, CountDistinct, Min, Max, Avg
var cv = f.Convert("CNV", ag.Out(), new Col("Orders64", "i8", "Orders"));  // Data Conversion: (newName, type, sourceColumn)
var so = f.Sort("SRT", cv.Out(), new[]{"Region", "-Amount"});               // "-" = descending
var mc = f.Multicast("MC", so.Out()); var b1 = f.NewOutput(mc); var b2 = f.NewOutput(mc);
f.OleDbDest("DST", b1, dw, "[stg].[X]");                                    // maps by column name, warns on gaps/type mismatches
f.FlatFileDest("FF", b2, "Export CSV", @"C:\out\x.csv", new[]{"Region","Orders64"});  // creates the FLATFILE connection (1033, ',', header)
p.Connections["Export CSV"].Expr("ConnectionString", "@[User::File]");
var ua = f.UnionAll("UA", a.Out(), b.Out());                                // columns matched by name
var mj = f.MergeJoin("MJ", left, right, "inner", 1, new[]{"Id","Amount"}, new[]{"Name"});  // sorted inputs (f.Sort or f.MarkSorted)
var scd = f.Scd("SCD", s.Out(), dw, "dim.Customer", keys: new[]{"CustomerID"}, changing: new[]{"City"});  // + New/Changing outputs
var loop = p.ForEachFile("FEL Files", "@[$Project::ImportFolder]", "*.csv", "User::File");  // tasks go inside: loop.DataFlow(p, ...)
var lf = loop.DataFlow(p, "DFT Load file");                                 // a data flow INSIDE the loop
var ff = lf.FlatFileSource("FFS", "Orders File", @"C:\in\sample.csv", new[]{"Id:i4", "Name:str(50)", "Amount:numeric(18,2)"},
                           pathExpression: "@[User::File]");               // CSV (header, '"' qualifier, 1252, CRLF) from the loop's file
var bad = lf.RedirectErrors(ff);                                            // bad lines -> bad (ErrorCode, ErrorColumn, RawRecord); good -> ff.Out()
loop.Chain(lf.Task, loop.FileTask("FST Archive", FileOp.MoveFile, "User::File", "User::ArchiveFolder"));  // Copy/Move/Delete/Rename file, folders
var fn = new Col("SourceFile", "wstr(260)", "(DT_WSTR,260)" + Ssis.FileName("@[User::File]"));  // file name of the loop's path, for lf.Derived
var ado = proj.AdoNet("Src", "localhost", "Db"); var odbc = proj.Odbc("Dw", "localhost", "Db");  // ODBC: newest SQL Server driver
f.OdbcDest("DST", f.AdoNetSource("SRC", ado, "SELECT ...").Out(), odbc, "dbo.X");   // also f.OdbcSource, f.AdoNetDest(..., "\"dbo\".\"X\"")
var fl = p.ForLoop("FLC", "@[User::i] = 0", "@[User::i] < 3", "@[User::i] = @[User::i] + 1");  // add tasks inside: fl.SqlTask(...)
fl.ExpressionTask("EXP Sum", "@[User::Total] = @[User::Total] + @[User::i]");
child.PackageParam("Batch", TypeCode.Int32, 0);  fl.ExecutePackage("EPT Child", "Child", "Batch=User::i");  // project reference
p.Chain(t, f.Task, logTask);                                                // success precedence constraints
return proj.Save(@"C:\out\Name.ispac") == 0 ? 0 : 2;                        // validates all packages, then saves
```
Types: `wstr(n) str(n[,codepage]) i1 i2 i4 i8 ui1..ui8 r4 r8 cy bool guid numeric(p,s) decimal(s) date dbdate dbtime dbtimestamp dbtimestamp2(s) bytes(n) text ntext`.
Expression helpers (return SSIS expression text): `Ssis.Str("Sales_")` -> escaped string literal `"Sales_"`;
`Ssis.Cat(a, b, c)` -> `a + b + c`; `Ssis.PathJoin(folderExpr, fileExpr)` -> folder + one backslash + file;
`Ssis.IsoDate("@[$Project::LoadDate]")` -> `yyyy-MM-dd`; `Ssis.YyyyMm(...)` -> `yyyyMM`;
`Ssis.FileName("@[User::File]")` -> the file name of a full path (`orders.csv` from `C:\in\orders.csv`).
**Use `Ssis.Str`/`Ssis.PathJoin` instead of writing `\"` and `\\\\` by hand** - hand escaping was the most common build break.

## API reference (complete - you should not need to open SsisKit.cs)

```csharp
// SsisProject
SsisProject(string name)
Parameter         Param(string name, TypeCode type, object value, bool required = false)   // TypeCode.String/Int32/DateTime/Boolean...
ConnectionManager OleDb(string name, string server, string database)                        // project-level .conmgr
ConnectionManager AdoNet(string name, string server, string database)                       // ADO.NET SqlClient, Windows auth
ConnectionManager Odbc(string name, string server, string database, bool trustServerCertificate = true)
                                                                                            // SQL Server, Windows auth, Encrypt=Yes, newest installed "ODBC Driver NN for SQL Server"
ConnectionManager Odbc(string name, string connectionString)                                // any ODBC string, e.g. "DSN=MyDsn;"
Package           Package(string name)                                                      // adds Name.dtsx, LocaleID 1033
int               Save(string ispacPath)                    // validate all + save; returns validation error count (+1 if the save failed)

// Ssis (extension methods on Package / Sequence; "parent" = either)
Variable  p.Var(string name, object value)                                   // type from value: 0 -> Int32, "" -> String, DateTime...
Variable  p.ExprVar(string name, object initial, string expr)                // EvaluateAsExpression = true; "initial" is the design-time
                                                                             // value (a source reading SQL from it gets metadata from it)
TaskHost  parent.SqlTask(string name, ConnectionManager cm, string sql)      // Execute SQL Task
TaskHost  parent.CreateFolder(string name, string folderVariable)            // File System Task, "User::Folder"; ok if it exists
TaskHost  parent.FileTask(string name, FileOp op, string sourceVariable, string destinationVariable = null, bool overwrite = true)
                                                                             // FileOp.CopyFile MoveFile RenameFile DeleteFile CreateFolder CopyFolder
                                                                             // MoveFolder DeleteFolder DeleteFolderContent; paths in String variables;
                                                                             // copy/move destination = a folder variable, rename destination = full path
TaskHost  parent.ExecutePackage(string name, string childPackage, params string[] bindings)   // same project; bindings "ChildParam=User::Var"
                                                                             // or "ChildParam=$Project::P"; the child declares it with p.PackageParam
Parameter p.PackageParam(string name, TypeCode type, object value, bool required = false)    // $Package::Name
TaskHost  parent.ExpressionTask(string name, string expression)              // "@[User::Total] = @[User::Total] + 1"
ForLoop   parent.ForLoop(string name, string init, string condition, string step)   // tasks go inside, like ForEachFile
Flow      parent.DataFlow(Package p, string name)  /  p.DataFlow(string name)
Sequence  parent.Sequence(string name)
ForEachLoop parent.ForEachFile(string name, string folderExpr, string fileSpec, string fileVariable, bool recurse = false)
                                                                             // each full path -> fileVariable (create it: p.Var("File", ""))
void      parent.Chain(params Executable[] steps)                            // success constraints step1 -> step2 -> ...
T         obj.Expr(string property, string expression)                       // property expression on a task/connection/package
string    Ssis.Str(text)  Ssis.Cat(params parts)  Ssis.PathJoin(folderExpr, fileExpr)  Ssis.FileName(pathExpr)  Ssis.YyyyMm(dateExpr)  Ssis.IsoDate(dateExpr)  Ssis.SafeName(name)
          // all return SSIS expression fragments (unquoted), to be joined with Ssis.Cat or " + "; only Ssis.Str produces a quoted literal

// Flow (data flow); every method returns a Comp. Pass outputs as c.Out(), c.Out("Name"), lk.Match, lk.NoMatch, f.NewOutput(mc)
Source(name, cm, sql)                         SourceFromVariable(name, cm, "User::Sql")
SourceWithParams(name, cm, sqlWithQuestionMarks, params string[] variables)     // "$Project::LoadDate", "User::X"
AdoNetSource(name, adoCm, sql)                OdbcSource(name, odbcCm, sql, bool unicode = false)   // unicode: varchar as wstr (keeps all characters)
FlatFileSource(name, connName, initialPath, string[] columns, delimiter = ",", header = true, textQualifier = "\"", codePage = 1252,
               string pathExpression = null, bool emptyAsNull = true, string rowDelimiter = "\r\n")   // "\n" for Unix files
                                              // columns "Name:type" in file order; creates the FLATFILE connection;
                                              // pathExpression (e.g. "@[User::File]") sets its path at run time + delays validation
IDTSOutput100 RedirectErrors(Comp c)          // bad rows of c go to the returned error output: ErrorCode, ErrorColumn + the input columns
                                              // (transforms, destinations) or RawRecord = the failed line as text, with its line
                                              // ending (Flat File Source)
Derived(name, from, params Col[] cols)        // new Col(newName, type, expr) or new Col(existing, "replace", expr)
Split(name, from, defaultOutputName, params string[] nameExprPairs)            // "Big", "Amount > 1000", "Small", "Amount < 10"
RowCount(name, from, "User::Rows")            Multicast(name, from)   +  IDTSOutput100 NewOutput(Comp multicast)
Convert(name, from, params Col[] cols)        // Data Conversion: new Col(newName, type, sourceColumn)
Lookup(name, from, cm, refSql, string[] joins, string[] returns, string noMatch = "redirect")   // joins "In=Ref" or "Same"; "redirect"|"ignore"|"fail"
Aggregate(name, from, params Agg[] aggs)      // Agg.GroupBy(c) Count(c,out) CountAll(out) CountDistinct(c,out) Sum(c[,out]) Avg Min Max
                                              // output column = out if given, else the input column's name (Sum("TotalDue") -> TotalDue)
Sort(name, from, string[] keys, bool removeDuplicates = false)                 // "-Col" = descending
OleDbDest(name, from, cm, "[schema].[table]", fastLoadOptions = "TABLOCK,CHECK_CONSTRAINTS")   // maps by column name
UnionAll(name, params IDTSOutput100[] outputs)   // first input defines the columns; others matched by name (WARN for missing ones)
MarkSorted(output, params string[] keys)        // declare a source sorted (its SQL has ORDER BY); "-Col" = descending
MergeJoin(name, left, right, "inner"|"left"|"full", int keyCount, string[] leftColumns = null, string[] rightColumns = null)
                                              // keys = first keyCount sort keys of each side; columns "Col" or "OutName=Col"; null = all
OleDbCommand(name, from, cm, "UPDATE t SET A = ? WHERE Id = ?", params string[] paramColumns)   // row by row: small update sets only
Scd(name, from, cm, "dim.Table", string[] keys, string[] changing = null, string[] historical = null, string[] fixedColumns = null, string currentRowWhere = null)
                                              // outputs "New Output", "Changing Attribute Updates Output", "Historical Attribute Inserts Output",
                                              // "Unchanged Output", "Fixed Attribute Output". Type 1: New -> OleDbDest, Changing -> OleDbCommand UPDATE
FlatFileDest(name, from, connName, initialPath, string[] columns = null, string delimiter = ",", bool header = true)  // creates the FLATFILE connection; path via
                                                                                // p.Connections[connName].Expr("ConnectionString", "@[User::File]")
AdoNetDest(name, from, adoCm, "\"dbo\".\"X\"", batchSize = 0, bool bulk = true)   // maps by column name; bulk: false when error
                                                                // redirection must reject single rows (a failed bulk batch redirects all its rows)
OdbcDest(name, from, odbcCm, "dbo.X", batchSize = 1000)         // batch insert; maps by column name
// Low level, for components without a helper (class IDs: Microsoft.UnionAll, Microsoft.MergeJoin, Microsoft.Merge,
// Microsoft.OLEDBCommand, Microsoft.CharacterMap, ...):
Comp c = f.Add(classId, name);  f.Connect(output, c);  f.Use(c, column[, DTSUsageType.UT_READWRITE]);  c.W.SetComponentProperty(prop, value);  Flow.Reinit(c);  // reads metadata
```

## Recipes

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

## Facts and gotchas (all hit in practice)

**Running**
- `dtexec /Par` works **only with /ISServer**. For a file `.ispac` use `/Set "\Package.Variables[$Project::LoadDate];2026-10-15"` exactly
  (`.Value` or `.Properties[Value]` fail). `run.ps1 -Param` does this for you.
- dtexec: `C:\Program Files\Microsoft SQL Server\170\DTS\Binn\DTExec.exe` (64-bit, SSIS 17). Exit codes: 0 ok, 1 failure, 4 package not found, 5 load failed, 6 bad command line.
- **sqlcmd can print non-ASCII text in the wrong code page, even with `-f 65001`**, on some calls only (`José` comes out garbled).
  Before blaming the package, check the stored characters: `SELECT UNICODE(SUBSTRING(Name, 4, 1))` (233 = é) or
  `CONVERT(varchar(max), CAST(Name AS varbinary(max)), 2)`.
- In Git Bash, prefix dtexec calls with `MSYS_NO_PATHCONV=1` or `/Project` is rewritten to a path. Prefer running the PowerShell scripts.

**Building**
- Write the generator in **C#**, not PowerShell: calling the pipeline COM API from PowerShell 5.1 fails (`TYPE_E_ELEMENTNOTFOUND` on `Instantiate()`/`ProvideComponentProperties()`).
- `build.ps1` uses a Roslyn compiler (VS folder `csc.exe`, else .NET SDK `csc.dll`). The .NET Framework `csc.exe` only knows C# 5 and rejects the kit.
- `GENERATOR EXIT CODE` with no message, or `SAVE FAILED`: another process holds the `.ispac`/exe open - close it and rebuild.
- `ProvideComponentProperties()` resets the component name - set the name after it (the kit does).
- Object names may not contain `. \ / : [ ] " * ? < > |` (`stg.Customer` is invalid as a task name); the kit replaces them with spaces.
- Enumerate COM collections into a list before calling `SetUsageType`/`InsertOutputColumnAt` in a loop - changing the input while iterating throws `0xC0047041`.
- In expressions refer to columns **by name** (`TRIM(LastName)`); the kit wires the inputs. Never write lineage IDs (`#26`) yourself - dtexec fails with "references ID but no object has this ID".
- Get the package back from the project (`proj.Package(...)` does) so it sees project connections and `$Project::` parameters.
- The generator reads table and query metadata while it builds: destination tables (and anything a source query reads) must exist
  **before** the build - a table the package itself creates must be created once beforehand (sqlcmd), or the build fails in `Reinit`.
- One output feeds exactly one component (the kit stops you with an explanation): same rows to several places -> `f.Multicast` + `f.NewOutput(mc)`;
  several streams into one -> `f.UnionAll` / `f.MergeJoin`; Conditional Split / Lookup branches -> their other outputs.

**Data flow**
- **Locale**: packages follow the machine's locale unless LocaleID is set, so on many non-English machines files get **decimal commas**. The kit sets 1033 on packages, data flows and flat-file connections; keep it that way for any CSV/text output.
- **Aggregate** types: 0 GroupBy, 1 Count, 2 CountAll, 3 CountDistinct, 4 Sum, 5 Avg, 6 Min, 7 Max. Output types are enforced:
  Count/CountAll -> `DT_UI8`, CountDistinct -> `DT_UI4` ("Invalid output data type for aggregate type" otherwise).
  `AggregationColumnId` must be the input column's lineage ID ("AggregationColumnId is incorrect" otherwise).
  **Avg over money (`DT_CY`) is imprecise** (548.1923 vs exact 548.2014): use Sum + Count and divide in a Derived Column.
  Counts are unsigned 64-bit: convert (`i8`) before writing to `bigint`, or (`i4`) for `int`.
- **Lookup** returns reference columns with the reference query's types, and join columns must have identical types on both sides -
  `CAST` in the reference SQL (e.g. `CAST(Code AS varchar(10))`) when the input is `str` and the table is `nvarchar`. Unmatched rows:
  `redirect` sends them to `lk.NoMatch` (count them with a Row Count and leave it unattached or send them somewhere), `ignore` passes NULLs, `fail` fails the package.
- **Implicit conversion fails at run time** (`0xC02020F6`/`0xC020901C`), not at validation: make Derived Column types match the destination,
  or CAST in the source SQL, or use `f.Convert`. Read the kit's `WARN ... destination expects` lines.
- dtexec warning `The output column "X" ... is not subsequently used in the Data Flow task` is harmless; drop the column from the
  source SELECT to silence it. "Folder already exists" from the File System Task is also harmless (SSIS 17 has no switch to silence it).
  `run.ps1` marks both `(harmless: ...)`.
- **Flat File Source**: list every column of the file in order; `str` for a 1252 file (`wstr` needs `codePage: 1200`, a UTF-16 file -
  the kit stops you otherwise). Column names are yours (the header row is skipped, not matched): for an `nvarchar` destination read
  `"NameRaw:str(60)"` and `f.Derived(..., new Col("Name", "wstr(60)", "(DT_WSTR,60)NameRaw"))`, so the destination maps `Name` by name. Values that do not convert (e.g. `abc` in a numeric column) fail the package unless you call
  `f.RedirectErrors(src)` and send the returned output to a table (`ErrorCode int, ErrorColumn int, RawRecord varchar(max)` - the
  parsed columns are not in it). Empty fields become NULL (`emptyAsNull`). **Unix (LF) files need `rowDelimiter: "\n"`**: with the
  default CRLF such a file loads zero rows and succeeds - check row counts after runs.
- **Paths known only at run time** (a loop's file variable is empty when the package is validated) need `DelayValidation`:
  `FileTask` and `FlatFileSource(pathExpression: ...)` set it; set `task.DelayValidation = true` yourself on other tasks that read such a variable.
- **ADO.NET / ODBC**: the kit finds the built-in components by creation name (third-party ones with the same display name are skipped).
  ODBC needs the 64-bit driver on the machine that runs the package (dtexec is 64-bit); `Odbc(name, server, database)` saves
  the driver name found on the build machine and uses `TrustServerCertificate=Yes` (pass `false` for a server with a trusted certificate). ADO.NET destination table names are quoted `"dbo"."X"`.
  ODBC Source gives varchar as code page 1252 `str`: characters outside it change silently - use `unicode: true` for other languages.
- **Execute Package** uses a project reference: the child must be in the same project. Bind each child parameter
  (`p.PackageParam`) to a parent variable or parameter; values flow parent -> child only. SSIS ignores bindings to parameters the
  child does not have, so `Save` reports them (and a missing child package) as errors.
- Flat File destinations **do not create folders**: "Cannot open the datafile" means the folder is missing - add `CreateFolder` before the data flow.
- Flat File: the kit writes `wstr` columns as non-Unicode `str` (fine for CSV). Header names come from the upstream column names - name your columns as the file needs.
  Any numeric type can go straight to a flat file (`DT_UI8` counts need no conversion). `DT_CY` is written without trailing zeros
  (`22360.2`); for a fixed number of decimals derive `(DT_NUMERIC,18,2)` or a formatted string.
- Parameterised OLE DB source (`?`): SQL Server must infer each parameter's type to describe the query; inside functions
  (`MONTH(?)`, `YEAR(?)`) it often cannot and metadata discovery fails. For date ranges prefer an expression variable
  (see Recipes). The mapping uses the variable ID; validation passes even with a broken mapping - only a real run catches it.
- An OLE DB source that reads its SQL from a variable needs a valid design-time value for the variable (e.g. the same query with `WHERE 1 = 0`) so metadata can be read.

**Expressions (SSIS expression language, not T-SQL)**
- Strings use `"..."`; a literal backslash in an SSIS string is `\\`. From C# that means `\"` and `"\\\\"` - easy to get wrong,
  and shell heredocs/file-writing tools sometimes halve backslashes. Use `Ssis.Str(...)` and `Ssis.PathJoin(...)` instead.
- Dates: `(DT_DBDATE)@[$Project::LoadDate]`; `YEAR()`, `MONTH()`, `DAY()`; `RIGHT("0" + (DT_WSTR,2)MONTH(d), 2)` to pad.
  Build SQL date literals as `yyyyMMdd` or `yyyy-MM-dd` text (`Ssis.IsoDate`). Never `(DT_WSTR,30)` a date: the format depends on the locale.
- NULL handling: `ISNULL(col) ? "x" : col`; conditional `cond ? a : b`; string functions `TRIM UPPER LOWER SUBSTRING FINDSTRING REPLACE LEN RIGHT`.
- Numbers to text for SQL: `(DT_WSTR,12)@[User::RowsLoaded]`. Rounding: `ROUND(x, 2)`; cast to `(DT_NUMERIC,18,2)` for a fixed scale.
- Property expression SQL is evaluated before the task runs, so Row Count variables are current when the logging task runs after the data flow.

## Modifying an existing package

If the package was generated with the kit, change `Build.cs` and regenerate (IDs are new; that is fine for deployment).
For a hand-made package: `var app = new Application(); var p = app.LoadPackage(path, null);`, find the task
(`((TaskHost)p.Executables["DFT Load"]).InnerObject as MainPipe`), wrap it as `new Flow { Pipe = pipe, Task = th, Package = p }`,
use the same helpers, then `app.SaveToXml(path, p, null)`, `build`-style validate (`p.Validate(...)`) and run with dtexec `/F`.
Inspect it first with `inspect.py path.dtsx`.

## Done checklist
- `build.ps1` exits 0, prints `SAVED`, and has no `WARN` lines you have not consciously accepted.
- Every package ran with `run.ps1` using the parameter values the task cares about (and the defaults), and the data/file contents were checked.
- `dtproj.py` printed `CONSISTENT` if a Visual Studio project is part of the deliverable.
- `review.py` shows no `WARN` you have not consciously accepted, and every requirement line it lists is met.
