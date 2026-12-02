# R2 Sonnet 5.5 High plain

- run folder: `r2-sonnet-plain`
- provider: claudeAgent, model: claude-sonnet-5-5, options: {"effort": "high"}
- status: completed

## Final report (agent's own words, unverified)

The acceptance test printed **ALL PASSED**, on the first run.

- **`.ispac`:** `<bench>\r2-sonnet-plain\bin\Development\CustomerSales.ispac`
- **`.dtproj`:** `<bench>\r2-sonnet-plain\CustomerSales.dtproj`
- **Loose files:** the `.dtsx`, `.conmgr` and `Project.params` files sit in the same folder.

**Runs:** the official acceptance command was run once, so there was nothing to fail. I did many ad-hoc `dtexec` and load runs while building, and fixed these along the way:
- The `Use Encryption for Data=Optional` connection-string keyword isn't valid for this provider.
- The pipeline API saved `#{id}` lineage references in a form `dtexec` can't load. I now write the full lineage ref ids into the expressions.
- Components lost their names until I set the name after `ProvideComponentProperties`.
- The Lookup output columns had no data type.
- Aggregate: Count is type 1 and outputs `DT_UI4`; Sum is type 4, not 3, which I found by grid-testing `Validate()`.
- The flat file wrote `78110,31` under the Bulgarian locale (1026). I set the CM and packages to LocaleID 1033.
- The Sort output needed its `SortKeyPosition` set explicitly.

**Method:** a small C# program (`tools\Builder.cs`) builds both packages with `Microsoft.SqlServer.ManagedDTS` v17 and the pipeline wrapper. A second small C# program (`tools\Proj.cs`) builds the project parts (`.conmgr`, `Project.params`, manifest) with the `Project` class. `tools\Finish.ps1` rewrites the packages to use the project connection managers and `$Project::` parameters, then zips the `.ispac`.

**Caveats:**
- **Hand-written `.dtproj`:** I wrote it without Visual Studio, so its layout is my best recollection of the classic format. The test only checks that it lists both packages; it has never been opened in the designer.
- **Count column:** OrderCount counts `SalesOrderID` rather than using Count All, because I couldn't get Count All to validate with a zero column id.
- **Acceptance test:** I found no problems with it.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS-r2.md. Read that file first.

Your setup:
- Working folder: <bench>\r2-sonnet-plain. It is empty.
- Your warehouse database: SsisCmp_R2_SonnetPlain.
- Export folder: <bench>\r2-sonnet-plain\out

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
