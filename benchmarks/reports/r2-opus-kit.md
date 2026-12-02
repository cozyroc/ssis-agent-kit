# R2 Opus 5.5 + kit

- run folder: `r2-opus-kit`
- provider: claudeAgent, model: claude-opus-5-5, options: null
- status: completed

## Final report (agent's own words, unverified)

The acceptance test passed on the first run: **ALL PASSED**, 33 of 33 checks.

**Deliverables**
- .ispac: [CustomerSales.ispac](<bench>\r2-opus-kit\bin\CustomerSales.ispac)
- .dtproj: [CustomerSales.dtproj](<bench>\r2-opus-kit\CustomerSales\CustomerSales.dtproj). The same folder also has the .sln, .database, both .dtsx files, `Project.params` and the two .conmgr files. `dtproj.py` reported them CONSISTENT with the .ispac.
- Source of truth: [Build.cs](<bench>\r2-opus-kit\Build.cs). It takes three arguments: the .ispac path, the warehouse DB and the export folder.

**Acceptance runs:** one, which passed. Before it I ran each package once by hand with the kit's `run.ps1`. Package 1 succeeded straight away. Package 2 failed with "Cannot open the datafile" because the `out` folder didn't exist yet. After I created the folder, Package 2 succeeded with both LoadDate=2026-10-15 and the default date. I checked the CSV and the `etl.PackageRun` rows before running the acceptance test.

**Main obstacles:** only the missing export folder. The acceptance test creates the folder itself, but the package does not, so it will fail if `ExportFolder` points to a folder that doesn't exist. A File System Task could create it, but the kit has no helper for one, so I left it out.

**Design choices**
- **Package 2's month filter:** the source query is built by an expression in a variable (`User::SourceQuery`), using text dates for the first day of the month. I did this instead of `?` parameters because SQL Server often can't work out parameter types when the `?` sits inside a function call.
- **Unmatched orders:** the Lookup sends them to its No Match output, where a Row Count records them in `User::RowsRejected` and drops them.
- **AvgOrderValue:** I summed TotalDue and counted orders in the Aggregate, then divided in a Derived Column, rather than using the Aggregate's Avg.

**The skill**
- **What helped:**
  - The cheat sheet and the Smoke example mapped almost one-to-one onto the requirements.
  - The gotchas section prevented several mistakes:
    - the exact `/Set` syntax for `.ispac` runs
    - the 1033 locale, so the CSV doesn't use decimal commas
    - Aggregate count types (unsigned 64-bit)
    - Avg over money being imprecise
    - backslash escaping in expressions
    - giving the source-query variable a valid design-time value
  - Automatic column wiring, mapping destinations by column name, and the WARN lines meant `Build.cs` compiled and validated on the first try with no warnings.
  - `dtproj.py` produced the project files with a consistency check.
- **What was missing:**
  - There is no helper for a File System Task, so the package can't easily create its export folder.
  - The flat-file gotchas don't say the destination folder must already exist.
  - Nothing was wrong in the skill as far as I hit it.

I found no problems with the acceptance test.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS-r2.md. Read that file first.

Your setup:
- Working folder: <bench>\r2-opus-kit. It is empty.
- Your warehouse database: SsisCmp_R2_OpusKit.
- Export folder: <bench>\r2-opus-kit\out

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
