# SSIS plain build: Astra 6.2 Medium

- run folder: `r1-astra-medium-plain`
- provider: codex, model: gpt-6.2-astra, options: {"reasoningEffort": "medium"}
- status: completed

## Final report (agent's own words, unverified)

**ALL PASSED — 33 of 33 checks** on the Visual Studio-built [CustomerSales.ispac](<bench>/plain-astra-med/bin/Development/CustomerSales.ispac). Visual Studio built [CustomerSales.dtproj](<bench>/plain-astra-med/CustomerSales.dtproj) with zero failures. I reopened each package individually in Design view and verified that the Error List was empty. [Final acceptance log](<bench>/plain-astra-med/acceptance-3.log)

**Acceptance history.** Three invocations, two completed runs. The first passed all 33 checks against the managed-object-model build. The second stopped before any checks because I supplied the wrong build-output path. The third used `bin\Development\CustomerSales.ispac` and passed all 33 checks.

**Implementation.** I authored both packages in C# using Microsoft’s SSIS 17 managed object model and built-in components. `Stg_Customer` uses an OLE DB source, Derived Column expressions, a Conditional Split, and separate counted destinations for accepted and rejected rows. `Export_TerritorySales` uses a month-filtered source, a warehouse Lookup with a counted no-match output, Aggregate, Derived Column, Sort, and a counted flat-file output. Both packages log their results through expression-driven Execute SQL tasks. [Builder source](<bench>/plain-astra-med/Builder.cs)

**Main time sinks.** SSIS component initialization reset component names, causing duplicate-name validation errors. The machine locale also produced decimal commas in the CSV, which I fixed by setting the export locale explicitly. Designer verification took the longest because Visual Studio automation initially rejected calls and reported a startup package-load error before the successful individual reopens.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS.md. Read that file first.

Your setup:
- Working folder: <bench>\plain-astra-med. It is empty.
- Your warehouse database: SsisCmp_WH_AstraMed.
- Export folder: <bench>\plain-astra-med\out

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
