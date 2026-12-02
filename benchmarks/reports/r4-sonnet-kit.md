# R4 Sonnet 5.5 Low + kit

- run folder: `r4-sonnet-kit`
- provider: claudeAgent, model: claude-sonnet-5-5, options: {"effort": "low"}
- status: completed

## Final report (agent's own words, unverified)

**Result: ALL PASSED** on the first acceptance run. It was the only acceptance run.

- `.ispac`: `<bench>\r4-sonnet-kit\CustomerSales.ispac`
- `.dtproj`: `<bench>\r4-sonnet-kit\proj\CustomerSales.dtproj`. `dtproj.py` reported CONSISTENT.
- Source: `<bench>\r4-sonnet-kit\Build.cs`

**Runs and failures:** One build, no `WARN` lines, and both packages validated. I did not run the packages separately before the acceptance test, since the test runs them itself. Nothing failed on the single acceptance run.

**Obstacles:** None significant.

**Acceptance test:** I found nothing wrong with it.

**Skill feedback:**
- **Helped:**
  - The `Smoke` example and the cheat sheet were enough to write `Build.cs` in one pass.
  - The `Ssis.PathJoin`, `Ssis.YyyyMm` and `Ssis.IsoDate` helpers avoided escaping problems.
  - The expression-variable recipe worked as given for the month-filtered source, and the Lookup `NoMatch` plus Row Count recipe worked for the unmatched orders.
  - The notes on Aggregate counts being unsigned 64-bit and on Flat File locale pointed me to the right choices before I hit any problems.
- **Missing or unclear:**
  - The skill doesn't say how to set the design-time value of an `ExprVar` that a source reads. I assigned `q.Variables["SourceQuery"].Value` directly after creating it, and that worked.
  - The `Log` helper in my `Build.cs` has leftover unused parameters.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS-r2.md. Read that file first.

Your setup:
- Working folder: <bench>\r4-sonnet-kit. It is empty.
- Your warehouse database: SsisCmp_R4_Sonnet.
- Export folder: <bench>\r4-sonnet-kit\out

Method: use the SSIS authoring skill in <bench>\kit4. Read its SKILL.md first and follow it; use its library and scripts from that folder.

Rules:
- Work only inside your working folder. You may read anything in <bench>\shared and <bench>\kit4, but do not modify them.
- Do not read any other folders under <repos>.
- Do not use Visual Studio in any way.
- Do not change the database schemas. SsisCmp_Source is read-only. Do not deploy to SSISDB. Do not install software.
- If you believe the acceptance test itself is wrong, say why in your report. Do not edit it.

Definition of done: the acceptance test command in the requirements passes (ALL PASSED) and a .dtproj exists. Keep going until it passes or you are truly blocked.

Final report (concise): the acceptance result and the .ispac/.dtproj paths; how many acceptance runs and what failed on each; the main obstacles; and, briefly, what in the skill helped or was missing/wrong.
```
