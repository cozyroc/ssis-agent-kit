# R6 Sonnet 5.5 Low plain

- run folder: `r6-sonnet-plain`
- provider: claudeAgent, model: claude-sonnet-5-5, options: {"effort": "low"}
- status: completed

## Final report (agent's own words, unverified)

**Acceptance result: ALL PASSED.**

- `.ispac`: `<bench>\r6-sonnet-plain\CustomerSales.ispac`
- `.dtproj`: `<bench>\r6-sonnet-plain\CustomerSales.dtproj`
- I wrote the `.dtproj` by hand because I couldn't use Visual Studio, so it has not been opened in VS or SSDT.

**Method:** `Build.cs` is a C# program that uses the SSIS object model (`Microsoft.SqlServer.ManagedDTS` v17). It builds the project, both packages and the `.ispac`. `build.cmd` compiles it with the .NET Framework `csc.exe` and runs it. `run.ps1` rebuilds and then runs the acceptance test. I did not use CozyRoc, even though its components are installed on this machine.

**Acceptance runs:** 6 full runs (some of the first runs were back-to-back builds of the same fixes).

1. 10 failed. Package 1 hit an invalid error/truncation disposition on the Derived Column output. Package 2's Aggregate had an invalid `AggregationColumnId` (not flagged as a lineage reference).
2. 10 failed. Unused READONLY input columns on the Derived Column and Lookup, and an invalid disposition on the Lookup match output.
3. 5 failed. The conditional-split output needed an error/truncation disposition. Package 2 passed validation.
4. 4 failed. Package 1 now passed. Package 2's Aggregate failed at runtime with `0x80070057`.
5. 1 failed. The CSV had comma decimal separators from the machine locale, which broke the CSV columns.
6. ALL PASSED, after setting the flat file connection `LocaleID` to 1033.

I did a few extra dtexec-only probes on the Aggregate between runs 4 and 5.

**Main obstacles:**
- **PowerShell:** its COM adapter couldn't call the pipeline wrapper interfaces, so I switched to C#.
- **Connection string:** `Application Name=` is not valid in an OLE DB init string.
- **Pipeline calls:** `AcquireConnections` has to be called before `ReinitializeMetaData`. Component names can't contain dots.
- **Aggregate:** `CountAll` (type 2) must output `DT_UI8` with `IsBig=1`, otherwise it fails at runtime with an opaque `0x80070057`.

The acceptance test itself looks correct. One side effect: `OrderCount` is typed as a 64-bit integer in the CSV, which the test accepts.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS-r2.md. Read that file first.

Your setup:
- Working folder: <bench>\r6-sonnet-plain. It is empty.
- Your warehouse database: SsisCmp_R6_Sonnet.
- Export folder: <bench>\r6-sonnet-plain\out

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
