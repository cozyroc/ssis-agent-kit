# SSIS plain build: Astra 6.2 Low

- run folder: `r1-astra-low-plain`
- provider: codex, model: gpt-6.2-astra, options: {"reasoningEffort": "low"}
- status: completed

## Final report (agent's own words, unverified)

**Acceptance passed all 33 checks.** Visual Studio 2022 reported an expired license before it could load the project, so designer compatibility remains unverified. [Acceptance log](<bench>/plain-astra/acceptance.log)

**Deliverables:** [CustomerSales.ispac](<bench>/plain-astra/CustomerSales.ispac) · [CustomerSales.dtproj](<bench>/plain-astra/CustomerSales.dtproj)

I ran the acceptance test **three times**. Run 1 failed only the CSV content check because decimal commas split currency values into extra fields. After I set the locale explicitly, run 2 produced correctly formatted CSV, but I did not capture its final summary. Run 3 reported `ALL PASSED`.

I built both packages in C# with the installed SSIS 17 managed object model. `Stg_Customer` uses Derived Column, Conditional Split, and Row Count components to transform, route, and count customers. `Export_TerritorySales` uses a warehouse Lookup, Aggregate, Derived Column, Sort, and Row Count before writing the CSV. Both log their counts with expression-built Execute SQL tasks. [Build source](<bench>/plain-astra/Build.cs)

The main implementation time went into resolving project connection references, configuring pipeline metadata, and diagnosing the CSV locale issue.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS.md. Read that file first.

Your setup:
- Working folder: <bench>\plain-astra. It is empty.
- Your warehouse database: SsisCmp_WH_Astra.
- Export folder: <bench>\plain-astra\out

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
