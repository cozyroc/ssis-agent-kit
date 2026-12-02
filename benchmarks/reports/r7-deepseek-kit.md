# R7 DeepSeek V4.1 Flash Free Low + kit

- run folder: `r7-deepseek-kit`
- provider: opencode, model: opencode/deepseek-v4.1-flash-free, options: {"variant": "low"}
- status: completed

## Final report (agent's own words, unverified)

**Acceptance result: ALL PASSED** (33/33 checks, first acceptance run).

**Deliverables**
- `.ispac`: `<bench>\r7-deepseek-kit\out\CustomerSales.ispac`
- `.dtproj`: `<bench>\r7-deepseek-kit\CustomerSales.dtproj` (plus `.sln`, `.database`, unpacked packages/conmgrs/params, `dtproj.py` reported CONSISTENT)
- Generator: `<bench>\r7-deepseek-kit\Build.cs`

**Runs**
- 1 acceptance run — everything passed; nothing failed.
- Pre-checks: package 1 and package 2 each run once manually with `LoadDate=2026-10-15`, both exit 0, data and CSV inspected before the acceptance run. Package 1 produced 267 loaded / 33 rejected; package 2 produced 10 grouped rows, 112 unmatched orders.

**Main obstacles**
- None blocking. The only runtime noise was `0xC002915A The Directory already exists` from the File System Task on re-runs (warning only, not an error).
- Design decisions that mattered: computing the month filter through an expression-built source query (avoids `?` metadata inference issues), casting `TotalDue`/`OrderCount` to `numeric(18,2)` before the average to avoid money/u64 division issues, and keeping the derived-column types aligned with the destination (nvarchar/varchar/date).

**Skill feedback**
- Helped: the `Build.cs` workflow was the whole solution — one build/validate cycle, no XML editing, no Visual Studio. `Ssis.Str`/`Ssis.Cat`/`Ssis.PathJoin`/`Ssis.YyyyMm`/`Ssis.IsoDate` removed all escaping risk; `Aggregate`/`Lookup`/`Split`/`RowCount`/`FlatFileDest` helpers mapped directly to the requirements; `build.ps1`, `run.ps1` and `dtproj.py` did validation, running with `/Set` parameters, and the project files without any issue. The facts section (LocaleID 1033, aggregate output types, `DT_CY` formatting, property expressions evaluated before the task runs) pre-empted the likely failures.
- Missing/nit: nothing significant. Useful additions would be an explicit note that a pre-existing export folder causes a package-execution *warning* from the FST (harmless for exit-code-based tests), and an example of a `Lookup` fed straight into `Aggregate` with a `noMatch` branch counted but dropped.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS-r2.md. Read that file first.

Your setup:
- Working folder: <bench>\r7-deepseek-kit. It is empty.
- Your warehouse database: SsisCmp_R7_DeepseekKit.
- Export folder: <bench>\r7-deepseek-kit\out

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
