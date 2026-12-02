# R8 Qwen4 Max Free Low + MCP

- run folder: `r8-qwen-mcp`
- provider: opencode, model: opencode/qwen4-max-free, options: {"variant": "low"}
- status: completed

## Final report (agent's own words, unverified)

**ALL PASSED** — on the first acceptance run.

## Deliverables
- `.ispac`: [CustomerSales.ispac](<bench>/r8-qwen-mcp/CustomerSales.ispac)
- `.dtproj`: [CustomerSales.dtproj](<bench>/r8-qwen-mcp/CustomerSales.dtproj) (written by `ssis_write_dtproj`, reported CONSISTENT)
- Generator source: [Build.cs](<bench>/r8-qwen-mcp/Build.cs)

## Runs
- **Acceptance runs: 1** — all 33 checks passed, nothing failed.
- Pre-acceptance smoke runs via `ssis_run`: P1 and P2 with `LoadDate=2026-10-15` (both SUCCESS), plus P2 with the default `LoadDate` (SUCCESS; only the harmless "Directory already exists" File System Task warning). Data verified with `sql_query`: 267 loaded / 33 rejected, correct audit rows, CSV values/order/decimals correct.

## Obstacles
Essentially none — one build, zero compile errors, zero validation warnings, zero failed runs. The guide's recipes covered every tricky requirement directly: expression-built month filter via `SourceFromVariable`, Lookup no-match redirect + Row Count, Sum+Count instead of Avg-over-money, `Ssis.Str`/`PathJoin`/`YyyyMm`/`IsoDate` for escaping, and LocaleID 1033 for decimal points in the CSV.

## MCP tool feedback
- **Helped:** `ssis_guide` was accurate and complete — the cheat sheet + recipes + gotchas mapped 1:1 to the requirements; `ssis_build`'s validate-then-save and `ssis_run`'s correct `/Set "\Package.Variables[$Project::...]"` syntax made the loop trivial; `ssis_write_dtproj` produced a consistent project without Visual Studio.
- **Missing/wrong:** nothing encountered. Minor nit: `ssis_run` doesn't surface the harmless FST warning as clearly distinguished from real issues, but it did label it WARNING and still report SUCCESS.

No issues found with the acceptance test itself.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS-r2.md. Read that file first.

Your setup:
- Working folder: <bench>\r8-qwen-mcp. It is empty.
- Your warehouse database: SsisCmp_R8_QwenMcp.
- Export folder: <bench>\r8-qwen-mcp\out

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
