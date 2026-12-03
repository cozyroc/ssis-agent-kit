# r15-sonnet-skill

- Task: CustomerSales (benchmarks/task), round 15 (rerun of the skill and MCP arms with the current kit), 2026-12-03
- Model: Sonnet 5.5 (claude-sonnet-5-5), low, Claude Code
- Arm: skill (prompt: prompts/r15-skill.txt)
- Runner: finished after 60 s (limit 180 s)
- Acceptance re-check: ALL PASSED

## Agent's final report (unverified)

The acceptance test printed ALL PASSED. I did not find anything wrong with the test.

- **Deliverables:** `<bench>\r15-sonnet55low-skill\CustomerSales.ispac` and `<bench>\r15-sonnet55low-skill\CustomerSales.dtproj`. The generator is `Build.cs` in the same folder, and `dtproj.py` reported the project as CONSISTENT.
- **Acceptance runs:** one run, and nothing failed in it.
- **Before that run:** I built the `.ispac` and ran both packages once through the kit's build command with `LoadDate=2026-10-15`. Both succeeded on the first try.
- **Obstacle:** Git Bash stripped the backslashes from the `-Dtproj` path, so the first `.dtproj` landed in a wrongly named subfolder. I deleted that folder and regenerated the `.dtproj` from PowerShell, which put it in the right place.
