# r15-haiku-skill

- Task: CustomerSales (benchmarks/task), round 15 (rerun of the skill and MCP arms with the current kit), 2026-12-03
- Model: Haiku 5.5 (claude-haiku-5-5), low, Claude Code
- Arm: skill (prompt: prompts/r15-skill.txt)
- Runner: finished after 125 s (limit 180 s)
- Acceptance re-check: ALL PASSED

## Agent's final report (unverified)

**Acceptance: ALL PASSED** on the first run. 1 acceptance run, no failures.

**Deliverables**
- Project: `<bench>\r15-haiku55low-skill\CustomerSales\CustomerSales.ispac`
- Project file: `<bench>\r15-haiku55low-skill\CustomerSales\CustomerSales.dtproj`
- Generator: `<bench>\r15-haiku55low-skill\Build.cs`
- Export output: `<bench>\r15-haiku55low-skill\out\` (`TerritorySales_202610.csv` and `TerritorySales_202611.csv`)

**How it was built**
- The SSIS kit's build script validated both packages, ran them, and wrote the `.dtproj`. Both packages validated and ran with exit 0.
- The kit's `review.py` reported 0 warnings.
- The only runtime message was a harmless "unused output column" notice (`SalesOrderID`) in Package 2.
- The warehouse was `SsisCmp_r15_haiku55low_skill`, which already had the required `stg` and `etl` tables. I did not change any schema or touch SSISDB or Visual Studio.

**Main obstacles**
- None. Nothing failed.

**Caveat on the acceptance test (not triggered)**
- The test's expected `AvgOrderValue` uses Python's `round()`, which rounds half to even. SSIS `ROUND` rounds half away from zero. If an order-group average lands exactly on a half-cent, the two would differ by 0.01, and the test's 0.006 tolerance would fail. This dataset did not hit that case, so the test passed. I did not edit the test.
