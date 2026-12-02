# R3 Astra 6.2 Low + kit

- run folder: `r3-astra-kit`
- provider: codex, model: gpt-6.2-astra, options: {"reasoningEffort": "low"}
- status: completed

## Final report (agent's own words, unverified)

**ALL PASSED** on acceptance run 1. No checks failed. The test verified repeatable staging, audit rows, October CSV contents and ordering, and the November export with the default `LoadDate`.

[CustomerSales.ispac](<bench>/r3-astra-kit/CustomerSales.ispac) · [CustomerSales.dtproj](<bench>/r3-astra-kit/CustomerSales.dtproj) · [Build.cs](<bench>/r3-astra-kit/Build.cs)

The kit’s lookup, aggregation, and property-expression recipes covered both packages. The only obstacle was that the first generator process exited with `-1` after validating staging. Running the same compiled generator under a unique executable name validated both packages and saved the `.ispac`. The cause of the interruption was unconfirmed, but the kit’s build script stops processes by executable name, which can interfere with concurrent builds.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS-r2.md. Read that file first.

Your setup:
- Working folder: <bench>\r3-astra-kit. It is empty.
- Your warehouse database: SsisCmp_R3_Astra.
- Export folder: <bench>\r3-astra-kit\out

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
