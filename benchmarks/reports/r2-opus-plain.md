# R2 Opus 5.5 plain

- run folder: `r2-opus-plain`
- provider: claudeAgent, model: claude-opus-5-5, options: null
- status: completed

## Final report (agent's own words, unverified)

**The acceptance test passes: ALL PASSED on the second run.**

- .ispac: [CustomerSales.ispac](<bench>\r2-opus-plain\bin\CustomerSales.ispac)
- .dtproj: [CustomerSales.dtproj](<bench>\r2-opus-plain\CustomerSales.dtproj)
- The extracted `Stg_Customer.dtsx`, `Export_TerritorySales.dtsx`, `Source.conmgr`, `Warehouse.conmgr` and `Project.params` are in the same folder.

**Approach:** a C# program, [Builder.cs](<bench>\r2-opus-plain\build\Builder.cs), built with the .NET Framework `csc` against the v17 ManagedDTS and pipeline assemblies in the GAC. It creates the project, its parameters, both connection managers and both packages, then saves the .ispac. A PowerShell script, [Write-Dtproj.ps1](<bench>\r2-opus-plain\build\Write-Dtproj.ps1), extracts the files and writes the .dtproj around the project manifest. [build.cmd](<bench>\r2-opus-plain\build\build.cmd) runs both steps. Package 2 picks the month's orders with a source query built by an expression in a variable (`User::SourceQuery`).

**Acceptance runs: 2**
1. **Run 1:** one check failed, "P2 CSV content". The machine's locale uses a comma as the decimal separator, so the flat file held `78110,31`, which broke the CSV columns. Every other check passed.
2. **Run 2:** after setting LocaleID 1033 (en-US) on the packages, the data flow tasks and the flat-file connection manager, everything passed.

**Main obstacles:**
- **Locale:** the comma decimal separator above was the only thing that failed an acceptance run.
- **Lookup output columns:** setting `CopyFromReferenceColumn` through the component API failed with 0xC0202021, because the lookup has no reference metadata until its connection is opened. I set the property directly on the column instead.
- **Aggregate settings:** the Aggregate component has no `AggregationType` property on input columns (error 0xC0204006). I set `AggregationType` and `AggregationColumnId` directly on the output columns.
- **Text columns in the CSV:** Flat File columns are non-Unicode, so the Derived Column also makes plain-text (`DT_STR`) copies of `CustomerType` and `SalesBand` and maps them to the file's columns.

I found nothing wrong with the acceptance test. The .dtproj is hand-written and has never been opened in Visual Studio, as the rules required.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS-r2.md. Read that file first.

Your setup:
- Working folder: <bench>\r2-opus-plain. It is empty.
- Your warehouse database: SsisCmp_R2_OpusPlain.
- Export folder: <bench>\r2-opus-plain\out

Method: no third-party SSIS toolkit, template or generator. Choose any approach you like with what is installed on this machine (for example hand-written .dtsx XML, or the SSIS managed object model, Microsoft.SqlServer.ManagedDTS v17 in the GAC, from PowerShell or C#).

Rules:
- Work only inside your working folder. You may read anything in <bench>\shared, but do not modify it.
- Do not read any other folders under <repos>.
- Do not use Visual Studio in any way.
- Do not change the database schemas. SsisCmp_Source is read-only. Do not deploy to SSISDB. Do not install software.
- If you believe the acceptance test itself is wrong, say why in your report. Do not edit it.

Definition of done: the acceptance test command in the requirements passes (ALL PASSED) and a .dtproj exists. Keep going until it passes or you are truly blocked.

Final report (concise): the acceptance result and the .ispac/.dtproj paths; how many acceptance runs and what failed on each; the main obstacles.
```
