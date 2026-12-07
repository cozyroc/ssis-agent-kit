# Changes

After the low-effort benchmark round (2026-11-21):

- **Parallel builds are safe.** `build.ps1` no longer stops every process named `Build`, so builds in different folders don't kill each other's generators.
- **The compiler can come from the .NET SDK.** If there is no Visual Studio Roslyn compiler, `build.ps1` uses the .NET SDK's `csc.dll`, and `-Csc` accepts either. Standard library references are passed explicitly, so both compilers behave the same.
- **Saves don't leave broken files.** `Save` writes to a temp file and then renames it. A failed save prints `SAVE FAILED <reason>` and leaves the previous `.ispac` intact, instead of exiting with -1 and an empty file.
- **No hand-written escapes.** `Ssis.Str`, `Ssis.Cat` and `Ssis.PathJoin` build SSIS string expressions, so nobody writes `\"` or `\\\\` by hand. Hand escaping was the most common build break.
- **Kit v3 (after rounds 7-11, 2026-11-23):** one-call build + run + `.dtproj` in `build.ps1`; errors that say what to do (wiring one
  output twice, unknown types and reference columns, tables missing at build time, `HINT:` lines on compile errors); harmless warnings
  marked; SQL Server 2016-2022 targets with the matching dtexec (stdin from a file - dtexec 15 rejects a piped stdin); Union All,
  Merge Join, SCD, OLE DB Command and Foreach file helpers; `review.py` / `ssis_review`; `doctor.ps1` / `ssis_doctor`; `install.ps1`;
  `benchmarks/run.ps1`.
- **More built-in components (2026-12-02):** Flat File Source, error-row redirect, File System copy/move/rename/delete, Execute Package
  (project reference with parameter bindings), Expression Task, For Loop, ADO.NET and ODBC connections, sources and destinations.
- **After benchmark round 13 (2026-12-03):** `Ssis.FileName(pathExpr)` (the file name of a loop's full path) and
  `proj.Odbc(name, server, database)` (newest installed SQL Server ODBC driver, `Encrypt=Yes`, a clear error when none is
  installed), which every kit run had written by hand;
  SKILL.md warns that `sqlcmd` can garble accented text and no longer suggests that `-Csc` is needed.
- **From held-out set 1 (2026-12-07):** general gaps the held-out tasks exposed, fixed without anything task-specific
  (`benchmarks/leakcheck.py` checks that no task's tables, packages or projects appear in the kit):
  `SsisProject.Open` changes an existing project in place (keeps package and connection IDs, names and parameters), with
  `p.Find`, `p.OpenFlow`, `f.Get`, `f.Unlink`, `f.MapColumn` (new module `ref/existing.md`); `f.Unpivot`; `container.OnEvent("OnError")`
  event handlers; `localeId` on flat-file sources and destinations (decimal commas, `dd.MM.yyyy`); `MergeJoin` warns when text keys
  are sorted by the database and rejects join keys of different types. Also removed a Delta table name from a doc comment.
- **SKILL.md has a complete API reference.** Every model had been opening the 34 KB `SsisKit.cs` to find signatures. SKILL.md also has an opening that says what the kit contains and to keep going, compact `sqlcmd -W` schema output, the using directives for SSIS types, and flat-file facts (`DT_UI8` goes straight in; `DT_CY` drops trailing zeros).
