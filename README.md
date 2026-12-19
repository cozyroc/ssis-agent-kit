# SSIS Agent Kit

## What it does

SSIS Agent Kit lets a coding agent create or change SQL Server Integration Services projects in C# without opening Visual Studio.
The agent uses Microsoft's managed object model through a small helper library, validates the packages and runs them with `dtexec`.
It can also inspect a failing package or prepare a project for SSISDB.
See [Benchmarks](#benchmarks) for pass rates, time and cost, or [the site](https://cozyroc.github.io/ssis-agent-kit/) for an overview and detailed results.

## Quickstart

Use Windows with .NET Framework 4.8 and the SSIS feature for SQL Server 2016, 2017, 2019, 2022 or 2025
(assemblies in the GAC and `dtexec`). Install the drivers your packages use and have a test SQL Server available for database work.
Builds use the **newest SSIS installed** (the doctor marks it as the default). For another version, pass `-Target 2019`
(or another year) to `build.ps1`, or set the year in `ssis_build`'s `target`.

The following command executes downloaded code immediately, so inspect the bootstrap script first unless you trust it
(the SHA-256 check covers only the release zip).

```powershell
irm https://github.com/cozyroc/ssis-agent-kit/releases/latest/download/web-install.ps1 | iex
```

To inspect first, download the script and read it before running the last command.

```powershell
irm https://github.com/cozyroc/ssis-agent-kit/releases/latest/download/web-install.ps1 -OutFile web-install.ps1
Get-Content .\web-install.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\web-install.ps1
```

The installer unpacks the release under `%LOCALAPPDATA%\ssis-agent-kit\<version>`, registers both interfaces for
recognized clients (Claude Code, Codex and OpenCode), prints settings for others and runs the doctor. Run it again to upgrade.
Use `-Version 1.1.2` to pin a release or `-Uninstall` to remove it. You can also unpack a [release](https://github.com/cozyroc/ssis-agent-kit/releases)
yourself and run `scripts\install.ps1`. From a source checkout this requires the .NET SDK to build the MCP server.

Check the doctor's output for your target version and drivers. To repeat the check, call `ssis_doctor` or run this from the kit folder.

```powershell
.\scripts\doctor.ps1
```

Start a new agent session and try this on a test machine.

> Create a package called CollectNotes that copies the three .txt files in C:\Lab\Notes to a new C:\Lab\Review folder.
> Leave the originals in place. Run it, compare file hashes and give me the .ispac and Visual Studio project.

## What the agent writes

For a new project the agent writes a C# console program, `Build.cs`. This excerpt from
[Starter](examples/Starter/Build.cs) sets up a project, builds a data flow and saves the `.ispac`:

```csharp
var proj = new SsisProject("ShopSales");
proj.Param("RunDate", TypeCode.DateTime, new DateTime(2025, 6, 1));
var src = proj.OleDb("Source", "localhost", "SsisKitDemo_Src");
var dw = proj.OleDb("Warehouse", "localhost", wh);
var p1 = proj.Package("Load_Products");
var f1 = p1.DataFlow("DFT Load products");
var s1 = f1.Source("SRC Products", src, "SELECT ProductID, Sku, Name, Category, ListPrice, Discontinued FROM shop.Product");
var d1 = f1.Derived("DER Clean", s1.Out(),
    new Col("Name", "replace", "TRIM(Name)"),
    new Col("PriceBand", "wstr(10)", "ListPrice >= 100 ? \"Premium\" : \"Standard\""));
f1.OleDbDest("DST Product", d1.Out(), dw, "[dw].[Product]");
return proj.Save(Path.Combine(outDir, "ShopSales.ispac")) == 0 ? 0 : 2;
```

The full example adds control-flow tasks, Conditional Split, Row Count, Lookup, Aggregate and a dated CSV export.
Have the agent run the entry points with `dtexec` and verify the resulting rows and files. A successful build alone
cannot establish that the data is correct. Request a `.dtproj` to get the unpacked packages, connections, `.database`
and `.sln` for Visual Studio as well.

## MCP server vs skill

Both use the same C# helpers. With both installed, an agent can read the skill and call the MCP tools for execution.
Choose one interface at installation if your client only supports one or you want to limit dependencies.

| Interface | How it works | Installer option |
|---|---|---|
| [MCP server](mcp/README.md) | A local stdio server compiles in process and accepts structured arguments, avoiding shell quoting. The release needs no external compiler or Python. Allow at least 600 seconds for long tool calls. Start with `ssis_guide`. | `-NoSkill` for MCP only |
| [Skill](SKILL.md) | The agent reads the instructions and runs PowerShell and Python scripts. Install a C# compiler (Build Tools or .NET SDK) and Python 3. Quote paths and parameter strings in PowerShell and allow time for package runs. | `-NoMcp` for skill only |

For a shell-only agent, point it at `SKILL.md` in your project instructions. Try these requests for an existing project.

- **Edit** - "Open Notes.dtproj, change the input folder to a project parameter and verify the package IDs stayed the same."
- **Diagnose** - "Reproduce CollectNotes with the failing input path, explain the first error and rerun after fixing it."
- **Deploy** - "Deploy Notes.ispac to /SSISDB/Lab/Notes on DEVSQL, run CollectNotes and check the catalog messages."

## What it can build

Everything is regular SSIS built with Microsoft's managed object model, so packages open in the Visual Studio designer and run
with `dtexec` or in SSISDB. The kit generates **project deployment model** projects (`.ispac`, plus a `.dtproj` on request) with:

| Area | Supported with one helper call each |
|---|---|
| **Project** | Project parameters (typed, required or not); project-level OLE DB (MSOLEDBSQL), ADO.NET (SqlClient) and ODBC connection managers; several packages per project; `DontSaveSensitive` protection; target SQL Server 2016, 2017, 2019, 2022 or 2025 |
| **Package** | Variables; expression variables; package parameters; property expressions on any task, container or connection (file names, connection strings, SQL text) |
| **Control flow** | Execute SQL Task; File System Task (create folder, copy, move, rename, delete files and folders); Execute Package Task (project reference, child parameters bound to parent variables); Expression Task; Data Flow Task; Sequence Container; For Loop; Foreach Loop with the File Enumerator (folder, file mask, recursion, file-name variable); success, failure, completion and expression precedence; event handlers (e.g. OnError logging) |
| **Data flow sources** | OLE DB Source from SQL text, from a variable, or with `?` parameters mapped to variables; ADO.NET Source; ODBC Source; Flat File Source (delimited, header, text qualifier, code page, locale such as decimal commas, path from a variable for file loops) |
| **Transformations** | Derived Column; Data Conversion; Conditional Split; Lookup (full cache, join and return columns, redirect / ignore / fail on no match); Aggregate (group by, count, count all, count distinct, sum, avg, min, max with the output types SSIS requires); Sort (with duplicate removal); Multicast; Union All; Merge Join (inner, left, full; sorted-input flags set for you); Row Count; Unpivot; OLE DB Command (parameterized SQL per row); Slowly Changing Dimension (business key, Type 1 changing, Type 2 historical and fixed attributes) |
| **Destinations** | OLE DB Destination (fast load, columns mapped by name, unmapped columns reported); Flat File Destination with its own connection manager (delimiter, header, column order, US locale for numbers by default); ADO.NET Destination (bulk insert); ODBC Destination (batch insert) |
| **Error handling** | Lookup no-match output (redirect, ignore or fail); data errors fail the component by default, so bad rows never vanish silently; one call redirects any component's bad rows to an error output (error code and column) for an error table |
| **Existing projects** | Open an `.ispac`, `.dtproj` or project folder made elsewhere and change it in place: package and connection IDs, names and parameters stay; find tasks and components by name, insert steps into a data flow, map new columns |
| **Expressions** | Helpers that build SSIS expression strings (quoting, concatenation, paths, `yyyyMM` and ISO dates), so agents never hand-escape `\"` or `\\` |

**Outside the helpers**, an agent can still use the full object model in the same `Build.cs`: `Flow.Add(classId, name)` adds
any data-flow component, and `Executables.Add("STOCK:...")` any task. Those paths work but have no kit-specific guidance
yet: Script Task / Script Component, Send Mail, FTP, Excel / XML sources and destinations, CDC, fuzzy and term
components, and third-party components.

## Benchmarks

Agents built projects from [written specs](https://cozyroc.github.io/ssis-agent-kit/tasks.html) without Visual Studio.
**Held-out set 2** compares the **skill** against **no kit** at **low effort**. The MCP server was outside this comparison.
These tasks were held back from kit development and tuning. Every model ran each task three times per arm (DeepSeek V4.1
Flash 1214 and 1017 ran at default effort; 1017 had two no-kit repeats because Regions and WideReport timed out without the kit).

- Regions (a shared cache and a child package per active region)
- WideReport (aggregation, Pivot and byte-exact fixed-width output)
- Restart (checkpoint recovery after a deliberate failure)

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="benchmarks/set2-chart-dark.svg">
  <source media="(prefers-color-scheme: light)" srcset="benchmarks/set2-chart-light.svg">
  <img alt="Held-out set 2 (with kit): average time vs average cost per task across all tested models" src="benchmarks/set2-chart-light.svg">
</picture>

| Model | Harness | Passed (no kit → kit) | Avg time / task (kit) | Avg cost / task (kit) | Time saved | Cost saved |
|---|---|---:|---:|---:|---:|---:|
| Sonnet 5.5 | Claude Code | 9/9 → 9/9 | 86 s | $0.31 | 38% | 12% |
| Astra 6.3 | Codex | 9/9 → 9/9 | 99 s | $0.30 | 36% | 27% |
| Opus 5.5 | Claude Code | 9/9 → 9/9 | 123 s | $0.66 | 45% | 33% |
| Sol 6.2 | Codex | 9/9 → 9/9 | 131 s | $0.16 | 44% | 30% |
| Gemini Helium | Antigravity | 9/9 → 9/9 | 133 s | $0.24 | 0% | 23% |
| Terra 6.1 | Codex | 8/9 → **9/9** | 139 s | $0.08 | 52% | 49% |
| Gemini 4 Hydrogen | Antigravity | 9/9 → 9/9 | 185 s | $0.27 | 33% | 45% |
| Gemini 4 Neon | Antigravity | 9/9 → 9/9 | 197 s | $0.43 | 16% | 25% |
| DeepSeek V4.1 Flash 1214 | OpenCode Go | 6/9 → **9/9** | 385 s | $0.044 | 69% | 67% |
| DeepSeek V4.1 Flash 1017 | OpenCode Go | 2/6 → **9/9** | 607 s | $0.056 | 58% | 55% |
| Luna 6 | Codex | 0/9 → **5/9** | 491 s | $0.06 | – (fails without) | – (fails without) |

Averages and savings are computed from per-task averages over all runs of an arm, failed runs included (for DeepSeek V4.1
Flash 1214, 2 of 9 no-kit runs timed out and 1 failed validation; on Restart, where both arms passed 3/3, the kit saved 59%
time and 57% cost; for 1017, 4 of 6 no-kit runs timed out, saving 37% time and 46% cost on Restart). Each provider ran in its own harness (and Opus/Sonnet ran earlier with agent memory on), so small speed differences
across providers reflect the harness as well as the model. The site's Gemini section uses sums of per-task medians instead
(Hydrogen 38% time and 47% cost, Neon 11% and 23%, Helium 3% and 19%).

**Which model to pick (with the kit):**

- **Fastest:** **Sonnet 5.5** (86 s, $0.31/task) and **Astra 6.3** (99 s, $0.30/task) — both passed every run and were faster
  and less than half the cost of **Opus 5.5** (123 s, $0.66/task).
- **Best balance of speed and cost:** **Terra 6.1** passed every run at **$0.08/task** (139 s/task), and **Sol 6.2** at
  **$0.16/task** (131 s/task, 9/9 passed — about half the cost of Sonnet 5.5 and Astra 6.3, and 4× cheaper than Opus 5.5).
- **Lowest cost (when speed does not matter):** **DeepSeek V4.1 Flash 1214** passed 9/9 at **$0.044/task** and **385 s/task**
  (6/9 without the kit — 37% faster and 21% cheaper than the earlier **1017** release at 607 s and $0.056/task).
- **On Google's stack:** **Gemini Helium** was the fastest and cheapest Gemini model (133 s / $0.24, 9/9), ahead of
  **Gemini 4 Hydrogen** (185 s / $0.27) and **Gemini 4 Neon** (197 s / $0.43); Helium has the same list price as Hydrogen.
- **Not reliable enough unattended:** **Luna 6** passed 5 of 9 runs with the kit (0/3 on Regions) and 0 of 9 without, at
  491 s/task.

**What the kit changes:**

- **Strong models pass without the kit; the kit makes them cheaper and, for most, faster.** Across all nine tasks the Gemini kit runs
  also retried less: 36 of 54 passed the acceptance test on the first try, against 6 of 54 without (one no-kit run failed).
- **The gain was smallest on set 2 tasks that need components the kit has no helpers for**; Gemini 4 Neon was 10% slower
  with the kit on one of them (median of three), and its set 2 saving moved between 7% and 31% across repeats. Gemini Helium,
  already the fastest Gemini model without the kit, gained no time on set 2: slower with it on Regions (217 s vs 144 s on
  average), faster on WideReport and Restart. It still cost 23% less, writing half the output tokens.
- **Smaller and cheaper models often fail without it.** On set 2, DeepSeek V4.1 Flash 1214 went from 6/9 without the kit to
  9/9 with it (cutting average time by 69% and cost by 67%), DeepSeek V4.1 Flash 1017 went from 2/6 to 9/9, and Luna 6 went
  from 0/9 to 5/9. On the development tasks every kit run passed, against 68% without.

Results by provider, model and task: **[cozyroc.github.io/ssis-agent-kit/benchmark](https://cozyroc.github.io/ssis-agent-kit/benchmark)**.
Method, caveats, logs and history: [`benchmarks/`](benchmarks/README.md).

## Examples and repository layout

[examples/setup.sql](examples/setup.sql) creates the demo source and warehouse databases. Start with
[Starter](examples/Starter/Build.cs) for a two-package project. See [Extras](examples/Extras/Build.cs) for joins and transformations,
[Files](examples/Files/Build.cs) for file loops and error rows, and [Incremental](examples/Incremental/Build.cs) for watermark-based loads.

| Path | Purpose |
|---|---|
| [SKILL.md](SKILL.md), [ref/](ref/) | Agent workflow, API reference, recipes and troubleshooting. |
| [lib/SsisKit.cs](lib/SsisKit.cs) | C# helpers for creating and editing projects through the SSIS managed object model. |
| [scripts/](scripts/) | Build and run packages, inspect and review them, write Visual Studio projects, check prerequisites, install and package releases. |
| [mcp/](mcp/) | Local MCP server, [offline tests](mcp/tests/offline.py) and [SSIS regression tests](mcp/tests/regression.py). |
| [benchmarks/](benchmarks/) | Task specs, acceptance tests, reference solutions, agent launchers and results. |

## Design choices

From comparing agent runs on the same SSIS task:

- **Helpers, not patterns.** A fixed-pattern generator (SSIS Copilot Toolkit) made the agent extend the generator before doing the work. Here the agent writes the package logic, and each component is one call.
- **Fast feedback.** Build plus validate takes seconds, and a real run takes seconds more. Validation does not catch parameter-mapping or conversion errors, so the workflow runs the entry-point packages for real after a build and checks the data.
- **No Visual Studio.** `devenv /build` hangs, and checking the designer cost the agents 3–10 minutes per run. `dtproj.py` writes the project file in the layout VS saves.
- **Known traps are built in.** These include locale 1033, Aggregate output types, Lookup types taken from the reference query, the `/Set` syntax, and resetting component names after `ProvideComponentProperties`.

## Security

The kit runs code on your machine with your permissions, so use it where you would let the agent run code anyway:

- `build.ps1` / `ssis_build` compile and run the C# program (`Build.cs`) the agent wrote, and `run.ps1` / `ssis_run` run its
  packages with `dtexec`. Packages can read and write files and databases the Windows account can reach.
- `sql_query` connects with Windows authentication. It runs each query in a transaction that is always rolled back and refuses
  statements that cannot be rolled back (such as `COMMIT`, `CREATE DATABASE` or `xp_cmdshell`). Treat it as a convenience
  guard, not as a security boundary: give the agent a login with only the rights it needs.
- Point the agent at development or test servers, not production.

Report security problems privately through GitHub's "Report a vulnerability" (Security tab) rather than in a public issue.

## License

MIT - see [LICENSE](LICENSE). SSIS, SQL Server and Visual Studio are trademarks of Microsoft; this project is not affiliated
with or endorsed by Microsoft. The MCP server uses NuGet packages under MIT and Apache-2.0 (ModelContextProtocol) licenses.
