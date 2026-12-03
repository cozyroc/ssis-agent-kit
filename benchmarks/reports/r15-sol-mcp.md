# r15-sol-mcp

- Task: CustomerSales (benchmarks/task), round 15 (rerun of the skill and MCP arms with the current kit), 2026-12-03
- Model: Sol 6.2 (gpt-6.2-sol), low, Codex
- Arm: mcp (prompt: prompts/r15-mcp.txt)
- Runner: finished after 126 s (limit 180 s)
- Acceptance re-check: ALL PASSED

## Agent's final report (unverified)

**Acceptance: ALL PASSED.** One acceptance run, with zero failures. It verified the staging rerun, October export, and default November export.

- [CustomerSales.ispac](<bench>/r15-sol62low-mcp/CustomerSales.ispac)
- [CustomerSales.dtproj](<bench>/r15-sol62low-mcp/project/CustomerSales.dtproj)

The first build attempt failed because the row-count variables were declared twice. I removed the duplicate declarations, rebuilt successfully, and verified that the `.dtproj` manifest matches the `.ispac`.
