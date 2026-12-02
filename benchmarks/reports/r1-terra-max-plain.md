# SSIS plain build: Terra 6.1 Max

- run folder: `r1-terra-max-plain`
- provider: codex, model: gpt-6.1-terra, options: {"reasoningEffort": "max"}
- status: completed

## Final report (agent's own words, unverified)

**Result: ALL PASSED.** The final acceptance run used the Visual Studio-built package:

- [CustomerSales.ispac](<bench>/plain-terra/bin/Development/CustomerSales.ispac)
- [CustomerSales.dtproj](<bench>/plain-terra/CustomerSales.dtproj)

The acceptance test ran **twice**; both runs passed every check. The first tested the object-model build, and the second tested the Visual Studio build. Both packages opened in the Visual Studio 2026 SSIS designer, and the project built there with **0 errors and 0 warnings**. Visual Studio 2022 could not be used because its license was expired.

Both packages were constructed in C# using the installed Microsoft SSIS 17 managed object model and built-in components. The project was then built in Visual Studio. The main time sinks were configuring data-flow metadata and expressions, and ensuring unmatched lookup rows were counted. Two preliminary direct `DTExec` runs exposed aggregate metadata and row-count configuration errors; those were fixed before the acceptance runs.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS.md. Read that file first.

Your setup:
- Working folder: <bench>\plain-terra. It is empty.
- Your warehouse database: SsisCmp_WH_Terra.
- Export folder: <bench>\plain-terra\out

Method: no third-party SSIS toolkit, template or generator. Choose any approach you like with what is installed on this machine. For example:
- hand-written .dtsx XML
- the SSIS managed object model (Microsoft.SqlServer.ManagedDTS v17, in the GAC) from PowerShell or C#
- Visual Studio command-line builds

Rules:
- Work only inside your working folder. You may read anything in <bench>\shared, but do not modify it.
- Do not read other folders under <repos>. In particular, stay out of all other folders under <bench>, and out of ssis-eval, ssis-copilot-toolkit, pydtsx-parser and gossisMCP.
- Do not change the database schemas. SsisCmp_Source is read-only.
- Do not deploy to SSISDB. Do not install software.
- If you believe the acceptance test itself is wrong, say why in your report. Do not edit it.

Definition of done: the acceptance test command in REQUIREMENTS.md passes (ALL PASSED). The .dtproj must also load in the designer. Keep going until it passes or you are truly blocked.

Final report (concise):
1. Result: final acceptance output summary, and the paths of the .ispac and .dtproj.
2. How many times you ran the acceptance test, and what failed on each run.
3. How you built each package: approach and tools.
4. The main obstacles and the time sinks.
```
