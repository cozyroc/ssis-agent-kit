# R3 Luna 6 Low + kit

- run folder: `r3-luna-kit`
- provider: codex, model: gpt-6-luna, options: {"reasoningEffort": "low"}
- status: completed

## Final report (agent's own words, unverified)

I’m blocked before implementation: the specified working folder is empty, and the supplied kit contains no `lib\SsisKit.cs` or `scripts\build.ps1`—the two files its `SKILL.md` requires to generate and build the SSIS project. I stopped without creating a substitute implementation or using other repository folders.

- Acceptance runs: **0**; no acceptance failures yet.
- `.dtproj` and `.ispac`: **not created**.
- The warehouse and source schema queries ran, but the output was truncated, so I haven’t verified every column.
- The skill’s workflow and example describe the intended approach, but the required library and build script are missing from `kit3`.

Please restore or provide those kit files in the allowed `kit3` folder, and I can continue within the stated boundaries.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS-r2.md. Read that file first.

Your setup:
- Working folder: <bench>\r3-luna-kit. It is empty.
- Your warehouse database: SsisCmp_R3_Luna.
- Export folder: <bench>\r3-luna-kit\out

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
