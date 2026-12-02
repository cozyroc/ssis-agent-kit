# R3 Haiku 5.5 Low + kit

- run folder: `r3-haiku-kit`
- provider: claudeAgent, model: claude-haiku-5-5, options: {"effort": "low"}
- status: completed

## Final report (agent's own words, unverified)

**Acceptance: ALL PASSED** on the first run (1 acceptance run, 0 failures). The `.dtproj` exists and lists both packages.

**Deliverables**
- `.ispac`: `<bench>\r3-haiku-kit\CustomerSales\CustomerSales.ispac`
- `.dtproj`: `<bench>\r3-haiku-kit\CustomerSales\CustomerSales.dtproj` (written by `dtproj.py`, reported CONSISTENT)
- Generator: `<bench>\r3-haiku-kit\Build.cs`
- Export folder: `<bench>\r3-haiku-kit\out` (holds `TerritorySales_202610.csv` and `TerritorySales_202611.csv`)

**Checks beyond the acceptance run.** The warehouse has 267 rows in `stg.Customer` and 33 in `stg.CustomerReject`. The CSV has the expected header and 10 data rows, and `etl.PackageRun` has the expected rows.

**Obstacles:** None blocked the run. I made one choice without testing it: Package 2 converts the order count to `i8` with a Data Conversion before the flat file. I did this to avoid a possible `DT_UI8` flat-file problem. I did not check whether that problem exists, so the conversion may be unnecessary. The output is correct either way.

**On the skill**
- Helped: the cheat sheet and the Smoke example covered almost everything. The `ExprVar` + `SourceFromVariable` recipe for the month filter, the `Expr` property expressions, and the `build.ps1` validation made the work quick.
- Helped: the gotchas section (locale 1033, Lookup types, `Ssis.YyyyMm`/`IsoDate`) was accurate for this task.
- Missing: nothing in the skill was wrong. It would help to say whether flat files accept `DT_UI8` and whether `DT_CY` is written with four decimals.

**On the acceptance test:** I found nothing wrong with it and did not modify it. It is strict about the `.dtproj` and `.ispac` contents, but those checks passed.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS-r2.md. Read that file first.

Your setup:
- Working folder: <bench>\r3-haiku-kit. It is empty.
- Your warehouse database: SsisCmp_R3_Haiku.
- Export folder: <bench>\r3-haiku-kit\out

Method: use the SSIS authoring skill in <bench>\kit3. Read its SKILL.md first and follow it; use its library and scripts from that folder.

Rules:
- Work only inside your working folder. You may read anything in <bench>\shared and <bench>\kit3, but do not modify them.
- Do not read any other folders under <repos>.
- Do not use Visual Studio in any way.
- Do not change the database schemas. SsisCmp_Source is read-only. Do not deploy to SSISDB. Do not install software.
- If you believe the acceptance test itself is wrong, say why in your report. Do not edit it.

Definition of done: the acceptance test command in the requirements passes (ALL PASSED) and a .dtproj exists. Keep going until it passes or you are truly blocked.

Final report (concise): the acceptance result and the .ispac/.dtproj paths; how many acceptance runs and what failed on each; the main obstacles; and, briefly, what in the skill helped or was missing/wrong.
```
