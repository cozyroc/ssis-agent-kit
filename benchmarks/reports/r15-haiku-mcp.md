# r15-haiku-mcp

- Task: CustomerSales (benchmarks/task), round 15 (rerun of the skill and MCP arms with the current kit), 2026-12-03
- Model: Haiku 5.5 (claude-haiku-5-5), low, Claude Code
- Arm: mcp (prompt: prompts/r15-mcp.txt)
- Runner: finished after 106 s (limit 180 s)
- Acceptance re-check: ALL PASSED

## Agent's final report (unverified)

The acceptance test passes: **ALL PASSED**, on the first run.

**Artifacts**
- Ispac: `<bench>\r15-haiku55low-mcp\CustomerSales.ispac`
- Project file: `<bench>\r15-haiku55low-mcp\project\CustomerSales.dtproj` (written by `ssis_write_dtproj`, reported CONSISTENT)
- Generator: `<bench>\r15-haiku55low-mcp\Build.cs`
- Export folder: `<bench>\r15-haiku55low-mcp\out` (contains the `TerritorySales_202610.csv` and `TerritorySales_202611.csv` files from the test runs)

**Acceptance runs**
- One acceptance run, which passed all checks. Package 1 ran twice inside it, and the second run also passed, so re-runnability is covered.
- No failures on any check, so there was nothing to fix.
- `ssis_build` exited 0 with no WARN lines. `ssis_review` reported 0 warnings.

**Obstacles**
- Only one minor one: my first call to the acceptance test went through the Bash tool, which stripped the backslashes from the Windows paths. Rerunning it with forward-slash paths fixed it. This did not affect the result.
- I did not find anything wrong with the acceptance test, so I did not change it.
