# R6 Astra 6.2 Low plain

- run folder: `r6-astra-plain`
- provider: codex, model: gpt-6.2-astra, options: {"reasoningEffort": "low"}
- status: completed

## Final report (agent's own words, unverified)

**ALL PASSED** on the second acceptance run against `SsisCmp_R6_Astra`.

[CustomerSales.ispac](<bench>/r6-astra-plain/CustomerSales.ispac) · [CustomerSales.dtproj](<bench>/r6-astra-plain/CustomerSales.dtproj)

1. **Run 1** failed only the CSV content check. The aggregate counted distinct `TotalDue` values, and the decimal comma split numeric values across CSV fields.
2. **Run 2** passed every check after selecting `SUM` and setting the export locale to use a decimal point.

The other build obstacles were duplicate component names assigned during initialization and an incomplete `.ispac` until the project was explicitly disposed.

## Prompt

```text
Build a working SSIS project that meets the requirements in <bench>\shared\REQUIREMENTS-r2.md. Read that file first.

Your setup:
- Working folder: <bench>\r6-astra-plain. It is empty.
- Your warehouse database: SsisCmp_R6_Astra.
- Export folder: <bench>\r6-astra-plain\out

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
