# SSIS plain build: Sonnet 5.5 High

- run folder: `r1-sonnet-high-plain`
- provider: claudeAgent, model: claude-sonnet-5-5, options: {"effort": "high"}
- status: completed

## Final report (agent's own words, unverified)

The acceptance test passes (ALL PASSED). The `.dtproj` is not verified in the designer, though, because no SSIS Visual Studio extension is installed here.

## 1. Result
- Acceptance output: all checks `PASS`, ending with `ALL PASSED`.
- Built `.ispac`: `<bench>\plain-sonnet\bin\CustomerSales.ispac`
- Project file: `<bench>\plain-sonnet\CustomerSales.dtproj`. The package, `.conmgr` and `.params` files it lists sit next to it.
- **Designer check:** I hand-wrote the `.dtproj` in the SSDT format from memory and checked only that it is well-formed XML. Its embedded manifest is the one SSIS generated for the `.ispac`. It has no designer layout section, so components will auto-arrange when you open it.
- **Acceptance test:** I found nothing wrong with it.

## 2. Acceptance runs: 6
1. **Run 1:** `dtproj exists` failed because I had not written the `.dtproj` yet. This run only reached the static checks.
2. **Run 2:** P2 CSV content failed, with TotalDue as `55,40` and a blank AvgOrderValue. My Aggregate used type `3`, which is Count Distinct, not Sum. Real values are Count All = 1, Count = 2, Count Distinct = 3, Sum = 4.
3. **Run 3:** P2 failed validation with "Invalid output data type for aggregate type". I was setting an output type the component rejects for that aggregate type.
4. **Run 4:** a compile error in my own edit meant this run used the old `.ispac`, and P2 failed with the same Aggregate validation error. I fixed the stray line afterwards.
5. **Run 5:** the CSV values were right but written with a decimal comma (`78110,31`), because this machine's locale is Bulgarian. I fixed it by setting the Flat File connection's `LocaleID` to 1033.
6. **Run 6:** ALL PASSED.

## 3. How I built each package
- **Method:** a C# program, `Builder.cs`, uses the SSIS managed object model (`Microsoft.SqlServer.ManagedDTS` v17, plus `DTSPipelineWrap`, `DTSRuntimeWrap` and `PipelineHost`). I compiled it with the Visual Studio Roslyn `csc.exe`. It creates the project, parameters, connection managers and both packages in memory, then calls `Project.SaveTo`, which writes the `.ispac` directly. No hand-written XML and no toolkit.
- **Package 1, `Stg_Customer`:** truncate task, then a data flow, then a log task.
  - The data flow is OLE DB Source, Derived Column with the four expressions, and Conditional Split.
  - The split sends rows to two branches: Row Count into `stg.Customer`, and Derived Column (RejectReason) then Row Count into `stg.CustomerReject`.
  - The log task's `SqlStatementSource` comes from a property expression.
- **Package 2, `Export_TerritorySales`:** a data flow, then a log task.
  - The OLE DB Source reads its query from a variable, `User::SourceQuery`, built by an expression from the month of `LoadDate`.
  - Lookup on `stg.Customer` redirects unmatched rows to no-match output, a Row Count into `RowsRejected`.
  - Matched rows go to Aggregate, Derived Column, Sort, Row Count into `RowsLoaded`, then Flat File Destination.
  - The Flat File connection's `ConnectionString` has a property expression `@[User::ExportFile]`.
- **Project files:** `make-dtproj.ps1` extracts the `.ispac` and writes the `.dtproj`. `build-all.ps1` runs everything.

## 4. Obstacles and time sinks
- **PowerShell COM adapter:** my first attempt in PowerShell 5.1 failed with `TYPE_E_ELEMENTNOTFOUND` on `Instantiate()` and `ProvideComponentProperties()`, so I rewrote everything in C#. This was the biggest sink.
- **Lineage IDs in expressions:** the saved XML kept numeric ids like `#{26}`, and `dtexec` refused to load it ("references ID but no object has this ID"). I fixed it by writing full ref paths such as `#{Package\Data Flow\Source.Outputs[...].Columns[X]}` into the Expression properties.
- **Smaller things:**
  - Component names can't contain `.`.
  - Names set before `ProvideComponentProperties` were overwritten.
  - The Lookup exposes its reference columns only through `ReferenceMetadataXml`, not through external metadata columns.
  - Aggregate's undocumented type codes and output type validation cost several experiments.
  - The decimal-comma locale issue was the last fix.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS.md. Read that file first.

Your setup:
- Working folder: <bench>\plain-sonnet. It is empty.
- Your warehouse database: SsisCmp_WH_Sonnet.
- Export folder: <bench>\plain-sonnet\out

Method: no third-party SSIS toolkit, template or generator. Choose any approach you like with what is installed on this machine. For example:
- hand-written .dtsx XML
- the SSIS managed object model (Microsoft.SqlServer.ManagedDTS v17, in the GAC) from PowerShell or C#
- Visual Studio command-line builds

Rules:
- Work only inside your working folder. You may read anything in <bench>\shared, but do not modify it.
- Do not read other folders under <repos>. In particular, stay out of <bench>\with-toolkit, <bench>\without-toolkit, <bench>\plain-sol, ssis-eval, ssis-copilot-toolkit, pydtsx-parser and gossisMCP.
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
