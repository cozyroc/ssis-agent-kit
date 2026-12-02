# R4 Astra 6.2 Low + kit

- run folder: `r4-astra-kit`
- provider: codex, model: gpt-6.2-astra, options: {"reasoningEffort": "low"}
- status: completed

## Final report (agent's own words, unverified)

**ALL PASSED** on the first and only acceptance run. Both staging runs succeeded. The export passed the October CSV content and ordering checks and produced `TerritorySales_202611.csv` with the default `LoadDate`.

- [CustomerSales.ispac](<bench>/r4-astra-kit/CustomerSales.ispac)
- [CustomerSales.dtproj](<bench>/r4-astra-kit/CustomerSales.dtproj)

No build or runtime failures occurred. The kit’s date-expression helpers handled the monthly filter and filename, and its lookup recipe handled unmatched orders. `dtproj.py` confirmed that the project manifest matched the archive. I found no skill errors or gaps affecting this task.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS-r2.md. Read that file first.

Your setup:
- Working folder: <bench>\r4-astra-kit. It is empty.
- Your warehouse database: SsisCmp_R4_Astra.
- Export folder: <bench>\r4-astra-kit\out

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
