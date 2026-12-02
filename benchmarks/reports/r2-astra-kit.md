# R2 Astra 6.2 Low + kit

- run folder: `r2-astra-kit`
- provider: codex, model: gpt-6.2-astra, options: {"reasoningEffort": "low"}
- status: completed

## Final report (agent's own words, unverified)

**ALL PASSED on the first acceptance run.** No acceptance checks failed. The test verified repeatable staging, reject handling, audit counts, October CSV contents and ordering, and the default November export.

- [CustomerSales.ispac](<bench>/r2-astra-kit/CustomerSales.ispac)
- [CustomerSales.dtproj](<bench>/r2-astra-kit/CustomerSales.dtproj)

The only obstacle occurred before acceptance. The OLE DB source could not discover metadata for the initial parameterized month query. I switched to the skill’s expression-backed SQL variable, and both packages validated. The skill’s date-formatting helpers and project-generation script worked as documented. Its troubleshooting notes did not cover this metadata error.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS-r2.md. Read that file first.

Your setup:
- Working folder: <bench>\r2-astra-kit. It is empty.
- Your warehouse database: SsisCmp_R2_AstraKit.
- Export folder: <bench>\r2-astra-kit\out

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
