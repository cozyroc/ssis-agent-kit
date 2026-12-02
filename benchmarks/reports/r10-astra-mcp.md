# R10 Astra 6.2 Low + MCP v1.1

- run folder: `r10-astra-mcp`
- provider: codex, model: gpt-6.2-astra, options: {"reasoningEffort": "low"}
- status: completed

## Final report (agent's own words, unverified)

**ALL PASSED** on the first and only acceptance run against `SsisCmp_R10_Astra`. Both staging runs succeeded. The test verified the staging and reject rows, audit counts, October CSV contents and sort order, and November export filename with the default `LoadDate`.

- [CustomerSales.ispac](<bench>/r10-astra-mcp/CustomerSales.ispac)
- [CustomerSales.dtproj](<bench>/r10-astra-mcp/CustomerSales.dtproj)
- [Build.cs](<bench>/r10-astra-mcp/Build.cs)

There were no blockers. The only runtime warning reported that the export folder already existed. The ssis-kit expression helpers and combined build, execution, and project-generation command worked on the first attempt. No tooling gaps surfaced.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS-r2.md. Read that file first.

Your setup:
- Working folder: <bench>\r10-astra-mcp. It is empty.
- Your warehouse database: SsisCmp_R10_Astra.
- Export folder: <bench>\r10-astra-mcp\out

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
