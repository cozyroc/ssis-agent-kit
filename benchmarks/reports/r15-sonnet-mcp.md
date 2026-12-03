# r15-sonnet-mcp

- Task: CustomerSales (benchmarks/task), round 15 (rerun of the skill and MCP arms with the current kit), 2026-12-03
- Model: Sonnet 5.5 (claude-sonnet-5-5), low, Claude Code
- Arm: mcp (prompt: prompts/r15-mcp.txt)
- Runner: finished after 66 s (limit 180 s)
- Acceptance re-check: ALL PASSED

## Agent's final report (unverified)

The acceptance test passed (ALL PASSED) on the first run, so the work is finished and I'm only reporting.

- **Acceptance result:** ALL PASSED. Every check passed, including both packages running from the `.ispac`, the staging tables, the CSV content and the default-`LoadDate` run.
- **Acceptance runs:** 1, with nothing failing. Before that I ran `ssis_build` once with both packages and the dtproj write in the same call. Both packages validated and ran successfully with `LoadDate` 2026-10-15.
- **`.ispac`:** `<bench>\r15-sonnet55low-mcp\CustomerSales.ispac`
- **`.dtproj`:** `<bench>\r15-sonnet55low-mcp\proj\CustomerSales.dtproj`, which `ssis_write_dtproj` reported as CONSISTENT. The generator is `<bench>\r15-sonnet55low-mcp\Build.cs`.
- **Obstacles:** none. I did not run `ssis_review`, and I did not edit or dispute the acceptance test.

Choices in `Build.cs` that you might want to check:
- Package 2 builds its source query in an expression variable, so the month filter follows `LoadDate`.
- `AvgOrderValue` is computed through `DT_R8` and cast to `numeric(18,2)`.
- `TotalDue` is written to the CSV as the aggregate's `money` sum, without a numeric(18,2) conversion.
