# R5 Sonnet 5.5 Low + MCP

- run folder: `r5-sonnet-mcp`
- provider: claudeAgent, model: claude-sonnet-5-5, options: {"effort": "low"}
- status: completed

## Final report (agent's own words, unverified)

**Acceptance: ALL PASSED** (all 32 checks) on the first run.

- `.ispac`: `<bench>\r5-sonnet-mcp\CustomerSales.ispac`
- `.dtproj`: `<bench>\r5-sonnet-mcp\proj\CustomerSales.dtproj`. `ssis_write_dtproj` reported CONSISTENT.
- Generator source: `<bench>\r5-sonnet-mcp\Build.cs`

**Acceptance runs:** 1, with nothing failing. The first `ssis_build` compiled and validated both packages with no WARN lines. I did not run the packages through `ssis_run` myself. Acceptance was the first real execution.

**Obstacles:** none significant.
- Package 1's reject path needs a `RejectReason` column. I added it in the Derived Column before the split. The extra column is ignored on the Customer branch.
- The Row Count components sit between the split and the destinations.

**MCP tools:** `ssis_guide` carried the build. Its recipes for the month-filter query variable, the Lookup no-match count and the log-row property expression fit this task almost as written. The pitfalls it lists (locale 1033, Aggregate type rules, avoiding hand-written escaping) and `Ssis.PathJoin`/`Ssis.YyyyMm` mattered most. `ssis_write_dtproj` worked as described. I found nothing missing or wrong.

**Acceptance test:** I found nothing wrong with it.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS-r2.md. Read that file first.

Your setup:
- Working folder: <bench>\r5-sonnet-mcp. It is empty.
- Your warehouse database: SsisCmp_R5_Sonnet.
- Export folder: <bench>\r5-sonnet-mcp\out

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
