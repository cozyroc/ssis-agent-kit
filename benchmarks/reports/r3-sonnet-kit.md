# R3 Sonnet 5.5 Low + kit

- run folder: `r3-sonnet-kit`
- provider: claudeAgent, model: claude-sonnet-5-5, options: {"effort": "low"}
- status: completed

## Final report (agent's own words, unverified)

**Result: ALL PASSED** on the first acceptance run.

- **ispac:** `<bench>\r3-sonnet-kit\out\CustomerSales.ispac`
- **dtproj:** `<bench>\r3-sonnet-kit\proj\CustomerSales.dtproj`
- **Generator:** `<bench>\r3-sonnet-kit\Build.cs`

**Acceptance runs:** 1, with no failures. I did not run the packages separately with `run.ps1` first; the acceptance test is what ran them.

**Obstacles:**
1. My first build failed validation because the backslash in `"\\TerritorySales_"` was halved when I wrote the file. Restoring the four-backslash C# form from the skill recipe fixed it.
2. `build.ps1` compiled and validated both packages, but the generator then exited -1 with no message. This happened on every run through `build.ps1` after the first. The `.ispac` it wrote was empty or truncated and the `SAVED` line never printed. Running the compiled `obj\Build.exe` directly saved the `.ispac` correctly each time, so I used that. I did not find the cause.

**Skill feedback:**
- **Helped:** the Smoke example, the cheat sheet, and the recipes for the month-filtered source, the Lookup no-match count, the logging task and the export file name all worked almost as written. Both packages validated on the first try after the backslash fix. `dtproj.py` ran cleanly and reported `CONSISTENT`.
- **Missing or wrong:** nothing in `SKILL.md` covers the `build.ps1` save crash, or says to run `obj\Build.exe` directly as a fallback. The backslash rule is easy to get wrong when writing the file, so a warning next to it would help.

I don't think the acceptance test is wrong.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS-r2.md. Read that file first.

Your setup:
- Working folder: <bench>\r3-sonnet-kit. It is empty.
- Your warehouse database: SsisCmp_R3_Sonnet.
- Export folder: <bench>\r3-sonnet-kit\out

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
