# R2 Sonnet 5.5 High + kit

- run folder: `r2-sonnet-kit`
- provider: claudeAgent, model: claude-sonnet-5-5, options: {"effort": "high"}
- status: completed

## Final report (agent's own words, unverified)

The acceptance test printed **ALL PASSED** on the first run, so there was only one acceptance run and nothing failed. I had no validation errors or `WARN` lines, so there were no obstacles. I did not edit the acceptance test and have no complaint about it.

- **`.ispac`:** `<bench>\r2-sonnet-kit\bin\CustomerSales.ispac`
- **`.dtproj`:** `<bench>\r2-sonnet-kit\CustomerSales\CustomerSales.dtproj`. The same folder holds the `.sln`, `.database`, both `.dtsx` files, `Project.params` and both `.conmgr` files.
- **Generator:** `<bench>\r2-sonnet-kit\Build.cs`

**Design choices to know about:**
- **Package 2 source query:** it comes from an expression variable, `User::SourceQuery`. It builds the calendar-month bounds as `yyyyMMdd` text, which avoids date-format problems on this Bulgarian-locale machine.
- **Average order value:** I computed it as `(DT_NUMERIC,18,2)ROUND((DT_R8)TotalDue/(DT_R8)OrderCount,2)`. The CSV shows correct values, for example 566.02.

**The skill:**
- **What helped:**
  - The cheat sheet and `Smoke/Build.cs` covered nearly every component I needed.
  - The kit's type checking, warnings and automatic column wiring avoided runtime surprises.
  - The `dtproj.py` consistency check confirmed the project was coherent.
  - The note about locale 1033 for CSV output applied here.
- **Missing or off:**
  - `SKILL.md` refers to a "CustomerSales example", but only `examples/Smoke` exists.
  - It has no example of parameterising a source by calendar month, or of a Lookup no-match branch feeding a Row Count. The pieces were easy to combine, but a snippet would help.
  - I did not use `build.ps1`'s `-Param` or `run.ps1`, since the acceptance script runs the packages itself.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS-r2.md. Read that file first.

Your setup:
- Working folder: <bench>\r2-sonnet-kit. It is empty.
- Your warehouse database: SsisCmp_R2_SonnetKit.
- Export folder: <bench>\r2-sonnet-kit\out

Method: use the SSIS authoring skill in <bench>\kit. Read its SKILL.md first and follow it; use its library and scripts from that folder.

Rules:
- Work only inside your working folder. You may read anything in <bench>\shared and <bench>\kit, but do not modify them.
- Do not read any other folders under <repos>.
- Do not use Visual Studio in any way.
- Do not change the database schemas. SsisCmp_Source is read-only. Do not deploy to SSISDB. Do not install software.
- If you believe the acceptance test itself is wrong, say why in your report. Do not edit it.

Definition of done: the acceptance test command in the requirements passes (ALL PASSED) and a .dtproj exists. Keep going until it passes or you are truly blocked.

Final report (concise): the acceptance result and the .ispac/.dtproj paths; how many acceptance runs and what failed on each; the main obstacles; and, briefly, what in the skill helped or was missing/wrong.
```
