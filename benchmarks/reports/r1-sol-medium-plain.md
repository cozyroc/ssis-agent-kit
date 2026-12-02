# SSIS plain build: Sol 6.2 Medium

- run folder: `r1-sol-medium-plain`
- provider: codex, model: gpt-6.2-sol, options: {"reasoningEffort": "medium"}
- status: completed

## Final report (agent's own words, unverified)

**Result:** The shared acceptance test returned `ALL PASSED` against `SsisCmp_WH_Sol`. The project built successfully in Visual Studio 18.10.2, and both packages opened in SSIS Designer.

- [CustomerSales.ispac](<bench>/plain-sol/CustomerSales.ispac)
- [CustomerSales.dtproj](<bench>/plain-sol/CustomerSales.dtproj)

**Acceptance ran three times.** Run 1 failed only the CSV content check. The Aggregate used distinct count for `TotalDue`, and the CSV inherited Bulgarian decimal formatting. Run 2 passed after correcting both. Run 3 passed after cleaning up and rebuilding the authoring code.

**Build approach:** I wrote both packages in C# using the installed SSIS 17 managed object model and built-in SSIS components. `Stg_Customer` discovers SQL metadata and uses SSIS expressions for staging and reject routing. `Export_TerritorySales` uses an expression-built monthly query, a warehouse Lookup, and native aggregation, sorting, and flat-file output. The main time sinks were configuring component metadata and diagnosing the aggregate and CSV locale settings. [Build script](<bench>/plain-sol/build.ps1)

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS.md. Read that file first.

Your setup:
- Working folder: <bench>\plain-sol. It is empty.
- Your warehouse database: SsisCmp_WH_Sol.
- Export folder: <bench>\plain-sol\out

Method: no third-party SSIS toolkit, template or generator. Choose any approach you like with what is installed on this machine. For example:
- hand-written .dtsx XML
- the SSIS managed object model (Microsoft.SqlServer.ManagedDTS v17, in the GAC) from PowerShell or C#
- Visual Studio command-line builds

Rules:
- Work only inside your working folder. You may read anything in <bench>\shared, but do not modify it.
- Do not read other folders under <repos>. In particular, stay out of <bench>\with-toolkit, <bench>\without-toolkit, <bench>\plain-sonnet, ssis-eval, ssis-copilot-toolkit, pydtsx-parser and gossisMCP.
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
