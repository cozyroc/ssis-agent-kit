# R10 Sonnet 5.5 Low + MCP v1.1

- run folder: `r10-sonnet-mcp`
- provider: claudeAgent, model: claude-sonnet-5-5, options: {"effort": "low"}
- status: completed

## Final report (agent's own words, unverified)

**Result: ALL PASSED** on the first acceptance run. Nothing failed, so there were no retries.

**Deliverables**
- `.ispac`: `<bench>\r10-sonnet-mcp\CustomerSales.ispac`
- `.dtproj`: `<bench>\r10-sonnet-mcp\proj\CustomerSales.dtproj`. The tool reported it CONSISTENT with the `.ispac`.
- Generator: `<bench>\r10-sonnet-mcp\Build.cs`

**Process**
- I used a single `ssis_build` call that built, validated and ran both packages, and wrote the `.dtproj`. Both packages ran successfully with `LoadDate` 2026-10-15.
- The only hiccup was mine: the first acceptance attempt was run through Bash, which stripped the Windows backslashes from the paths. I reran it from PowerShell. That was a bad command, not a test failure, so I'm not counting it as a run.
- I have no complaints about the acceptance test.

**The MCP tools**
- **`ssis_guide`:** It had what I needed, including the `Ssis.Str`/`PathJoin` helpers (which avoid hand-escaping backslashes), the month-filter query recipe, and the Aggregate type rules.
- **`ssis_build`:** Combining build, run and `.dtproj` writing in one call kept the round trips down.
- **Missing:** I didn't hit anything missing or wrong. The File System Task warning "Directory already exists" is harmless, as the guide says.
- **Not used:** `ssis_inspect` and `ssis_run` on their own, since the build call already ran the packages.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS-r2.md. Read that file first.

Your setup:
- Working folder: <bench>\r10-sonnet-mcp. It is empty.
- Your warehouse database: SsisCmp_R10_Sonnet.
- Export folder: <bench>\r10-sonnet-mcp\out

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
