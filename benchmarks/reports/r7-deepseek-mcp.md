# R7 DeepSeek V4.1 Flash Free Low + MCP

- run folder: `r7-deepseek-mcp`
- provider: opencode, model: opencode/deepseek-v4.1-flash-free, options: {"variant": "low"}
- status: completed

## Final report (agent's own words, unverified)

Done — **ALL PASSED** on the first acceptance run.

## Results

**Acceptance:** `python -I -X utf8 shared\acceptance.py --ispac ... --dtproj ... --warehouse SsisCmp_R7_DeepseekMcp --export-folder ...\out` → all 34 checks PASS, `ALL PASSED` (exit 0).

**Deliverables**
- `.ispac`: [CustomerSales.ispac](<bench>\r7-deepseek-mcp\out\CustomerSales.ispac)
- `.dtproj`: [CustomerSales.dtproj](<bench>\r7-deepseek-mcp\CustomerSales.dtproj) (plus `.sln`, `.database`, unpacked `.dtsx`, `.conmgr`, `Project.params`)
- Generator source of truth: [Build.cs](<bench>\r7-deepseek-mcp\Build.cs)

**Runs**
- Acceptance runs: **1** (passed; nothing failed).
- Manual pre-checks: build (validate both packages, 0 warnings), P1 once (267 loaded / 33 rejected, PackageRun row correct), P2 once (10 CSV rows, 112 unmatched, money/avg matched the expected SQL exactly).
- Only warning at runtime: harmless "Directory already exists" from the File System Task, and one "unused OrderDate column" perf warning.

## What was built
- Project `CustomerSales`, `DontSaveSensitive`, params `LoadDate` (2026-11-01) and `ExportFolder`; project conn mgrs `Source`/`Warehouse` (MSOLEDBSQL, Windows auth).
- **Stg_Customer**: truncate SQL task → DFT (OLE DB source join, Derived Column for `FullName`/`CustomerType`/`EmailDomain`/`LoadDate`, Conditional Split on `ISNULL(TerritoryID)`, Row Counts on both branches, OLE DB destinations) → PackageRun insert via `SqlStatementSource` property expression using `@[System::PackageName]`, `$Project::LoadDate`, `User::RowsLoaded`/`RowsRejected`.
- **Export_TerritorySales**: `User::ExportFile` expression (`ExportFolder\TerritorySales_yyyyMM.csv`), CreateFolder, month-filtered source from an expression variable, Lookup into `stg.Customer` with redirect→Row Count (dropped, non-failing), Aggregate (group TerritoryID/CustomerType, count + sum), Derived `AvgOrderValue`/`SalesBand`, Sort, Row Count, Flat File destination whose `ConnectionString` is a property expression → PackageRun log.

## Main obstacles
Few. The main design traps were: money/`DT_UI8` division for `AvgOrderValue` needed an explicit `(DT_CY)` cast (Aggregate `Avg` over money is imprecise per the guide), avoiding `?` parameter inference by driving the month query from an expression variable with a valid `WHERE 1 = 0` design-time value, and fixing exact destination types (`wstr(110)`, `str(10)`, `dbdate`) so the run doesn't fail on implicit conversions.

## MCP tooling feedback
- **Helped:** `ssis_guide` was complete enough to write the whole project blind; `Ssis.Str`/`Ssis.Cat`/`Ssis.PathJoin`/`Ssis.YyyyMm`/`Ssis.IsoDate` eliminated escaping bugs; `f.Split`, `Lookup(noMatch:"redirect")`, `Agg`, `RowCount` chaining and `FlatFileDest` + `Connections[...].Expr` all worked exactly as documented; `ssis_build` validation caught nothing because the output was right first time; `ssis_write_dtproj` reported `CONSISTENT`.
- **Missing/wrong:** tool signatures for `ssis_run`/`ssis_inspect`/`ssis_write_dtproj` aren't in the guide — I guessed `output_folder` for `ssis_write_dtproj` and got an "Invalid arguments … folder: Missing key" error before using `folder`. A one-line signature list for those three in the guide would remove the guesswork. Nothing else was wrong.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS-r2.md. Read that file first.

Your setup:
- Working folder: <bench>\r7-deepseek-mcp. It is empty.
- Your warehouse database: SsisCmp_R7_DeepseekMcp.
- Export folder: <bench>\r7-deepseek-mcp\out

Method: use the tools of the "ssis-kit" MCP server (ssis_guide, sql_query, ssis_build, ssis_run, ssis_inspect, ssis_write_dtproj). Call ssis_guide first and follow it.

Rules:
- Work only inside your working folder. You may read anything in <bench>\shared, but do not modify it.
- Do not read any other folders under <repos>.
- Do not use Visual Studio in any way.
- Do not change the database schemas. SsisCmp_Source is read-only. Do not deploy to SSISDB. Do not install software.
- If you believe the acceptance test itself is wrong, say why in your report. Do not edit it.

Definition of done: the acceptance test command in the requirements passes (ALL PASSED) and a .dtproj exists. Keep going until it passes or you are truly blocked.

Final report (concise): the acceptance result and the .ispac/.dtproj paths; how many acceptance runs and what failed on each; the main obstacles; and, briefly, what in the MCP tools helped or was missing/wrong.
```
