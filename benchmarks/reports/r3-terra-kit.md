# R3 Terra 6.1 Low + kit

- run folder: `r3-terra-kit`
- provider: codex, model: gpt-6.1-terra, options: {"reasoningEffort": "low"}
- status: completed

## Final report (agent's own words, unverified)

**Acceptance: ALL PASSED** on the first run. Both packages validated, and the generated project was reported consistent.

- [CustomerSales.ispac](<bench>/r3-terra-kit/CustomerSales.ispac)
- [CustomerSales.dtproj](<bench>/r3-terra-kit/CustomerSales.dtproj)
- [Build.cs](<bench>/r3-terra-kit/Build.cs)

The main obstacle was an initial generator exit of `-1` during project save, leaving an empty `.ispac`; the next build saved successfully. No acceptance runs failed.

The skill’s recipes for expressions, lookup rejection, aggregation, and project generation were useful. Its save workflow did not explain the initial `-1` exit, which produced no diagnostic.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS-r2.md. Read that file first.

Your setup:
- Working folder: <bench>\r3-terra-kit. It is empty.
- Your warehouse database: SsisCmp_R3_Terra.
- Export folder: <bench>\r3-terra-kit\out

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
