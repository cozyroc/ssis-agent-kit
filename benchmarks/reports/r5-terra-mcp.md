# R5 Terra 6.1 Low + MCP

- run folder: `r5-terra-mcp`
- provider: codex, model: gpt-6.1-terra, options: {"reasoningEffort": "low"}
- status: completed

## Final report (agent's own words, unverified)

**Acceptance passed: ALL PASSED** on the first run; no acceptance checks failed.

Deliverables:

- [CustomerSales.ispac](<bench>/r5-terra-mcp/CustomerSales.ispac)
- [CustomerSales.dtproj](<bench>/r5-terra-mcp/CustomerSales.dtproj)

The only build obstacle was an unused dynamic helper that required a compiler binder reference; removing it resolved the compile error. The SSIS Kit guide and build helpers provided the needed data-flow and expression APIs, and `ssis_write_dtproj` reported the project files consistent. No missing or incorrect MCP functionality was encountered.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS-r2.md. Read that file first.

Your setup:
- Working folder: <bench>\r5-terra-mcp. It is empty.
- Your warehouse database: SsisCmp_R5_Terra.
- Export folder: <bench>\r5-terra-mcp\out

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
