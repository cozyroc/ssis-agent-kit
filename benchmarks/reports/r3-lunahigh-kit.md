# R3 Luna 6 High + kit

- run folder: `r3-lunahigh-kit`
- provider: codex, model: gpt-6-luna, options: {"reasoningEffort": "high"}
- status: completed

## Final report (agent's own words, unverified)

**Acceptance: ALL PASSED** in one run; none of the acceptance checks failed. That run executed P1 twice and P2 with both the override and default `LoadDate`.

- `.ispac`: [CustomerSales.ispac](/<bench>/r3-lunahigh-kit/CustomerSales.ispac)
- `.dtproj`: [CustomerSales.dtproj](/<bench>/r3-lunahigh-kit/CustomerSales.dtproj)

The main obstacles were two generator build errors—a C# string escaping mistake and a missing SSIS runtime namespace. Both were fixed before acceptance passed. The skill’s SsisKit recipes and build, inspect, and project-generation scripts were useful; I had to add the runtime namespace import for the generator’s method signatures.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS-r2.md. Read that file first.

Your setup:
- Working folder: <bench>\r3-lunahigh-kit. It is empty.
- Your warehouse database: SsisCmp_R3_LunaHigh.
- Export folder: <bench>\r3-lunahigh-kit\out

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
