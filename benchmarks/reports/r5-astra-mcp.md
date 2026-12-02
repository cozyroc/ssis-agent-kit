# R5 Astra 6.2 Low + MCP

- run folder: `r5-astra-mcp`
- provider: codex, model: gpt-6.2-astra, options: {"reasoningEffort": "low"}
- status: completed

## Final report (agent's own words, unverified)

**ALL PASSED on the first acceptance run.** Both packages ran successfully against `SsisCmp_R5_Astra`. The test verified staging reruns, rejected customers, audit counts, October CSV contents and sort order, and the default November export filename.

- [CustomerSales.ispac](<bench>/r5-astra-mcp/CustomerSales.ispac)
- [CustomerSales.dtproj](<bench>/r5-astra-mcp/CustomerSales.dtproj)

There were no blocking issues. The export emitted one harmless warning because its output folder already existed. The SSIS Kit guide supplied the date-expression and aggregate-type details, and `ssis_write_dtproj` confirmed that the project manifest matched the generated files. No tool workaround was needed.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS-r2.md. Read that file first.

Your setup:
- Working folder: <bench>\r5-astra-mcp. It is empty.
- Your warehouse database: SsisCmp_R5_Astra.
- Export folder: <bench>\r5-astra-mcp\out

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
