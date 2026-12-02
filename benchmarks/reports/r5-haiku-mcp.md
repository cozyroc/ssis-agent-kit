# R5 Haiku 5.5 Low + MCP

- run folder: `r5-haiku-mcp`
- provider: claudeAgent, model: claude-haiku-5-5, options: {"effort": "low"}
- status: completed

## Final report (agent's own words, unverified)

**ALL PASSED** on the first acceptance run. Both packages build, validate and run cleanly.

- **Acceptance:** `ALL PASSED`. The test was run once, so the count is 1 run and 0 failures.
- **ispac:** `<bench>\r5-haiku-mcp\CustomerSales.ispac`
- **dtproj:** `<bench>\r5-haiku-mcp\CustomerSales\CustomerSales.dtproj` (written by `ssis_write_dtproj`, reported CONSISTENT)
- **Generator:** `<bench>\r5-haiku-mcp\Build.cs`. Both packages were built from this one file.
- **Warehouse:** `SsisCmp_R5_Haiku`. The schemas were not changed, and nothing was deployed to SSISDB.

**Obstacles:** None blocking. The only warning was a dtexec note that `PersonID` is selected but not used in Package 1's data flow. It is harmless and I left it in place. Dropping that column from the source SELECT would remove it.

**MCP tools:** `ssis_guide` covered almost everything needed. The expression helpers (`Ssis.Str`, `Ssis.PathJoin`, `Ssis.YyyyMm`) avoided escaping bugs, and the recipes for the month-filtered source and the audit row worked as written. `ssis_build` gave a clear SAVED/EXIT line. `ssis_run` made the parameterised runs easy. One gap: the guide does not say the default name of an unnamed Aggregate output, so I used `Agg.Sum("TotalDue")` and relied on the build and run to confirm the column name.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS-r2.md. Read that file first.

Your setup:
- Working folder: <bench>\r5-haiku-mcp. It is empty.
- Your warehouse database: SsisCmp_R5_Haiku.
- Export folder: <bench>\r5-haiku-mcp\out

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
