# SSIS Agent Kit

A toolkit that lets AI coding agents build SSIS projects from code: thin C# helpers over the SSIS managed object model,
scripts that build, run, review and package the result, and the same workflow as an agent skill (`SKILL.md`) and as an
MCP server. No Visual Studio and no hand-written `.dtsx` XML. Targets SSIS 17 / SQL Server 2025 by default, 2016-2022 with
`-Target`.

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

Coding agents built SSIS projects from a written spec, with no Visual Studio, with and without the kit
([the tasks](https://cozyroc.github.io/ssis-agent-kit/tasks.html)). The fairest test is **held-out set 2**: tasks that were never
used to develop or tune the kit.

Held-out set 2 (Regions, WideReport, Restart), three runs per model, task and arm:

| Model | Passed with the kit | Passed without | Time saved | Cost saved |
|---|---|---|---|---|
| Opus 5.5 | 9/9 | 9/9 | 45% | 33% |
| Sonnet 5.5 | 9/9 | 9/9 | 38% | 12% |
| Gemini 4 Hydrogen | 9/9 | 9/9 | 33% | 45% |
| Gemini 4 Neon | 9/9 | 9/9 | 16% | 25% |
| Terra 6.1 | 9/9 | 8/9 | 52% | 49% |
| Luna 6 | 5/9 | 0/9 | – (fails without) | – (fails without) |

Time and cost saved are totals over all runs of an arm, failed runs included. The site's Gemini section uses sums of
per-task medians instead (Hydrogen 38% time and 47% cost, Neon 11% and 23%).

- **Strong models pass without the kit; the kit makes them faster and cheaper.** Across all nine tasks the Gemini kit runs
  also retried less: 36 of 54 passed the acceptance test on the first try, against 6 of 54 without (one no-kit run failed).
- **The gain was smallest on the set 2 tasks that need components the kit has no helpers for**; Gemini 4 Neon was 10% slower
  with the kit on one of them (median of three). Neon's set 2 saving moved between 7% and 31% from one repeat to the next.
- Gemini costs are estimates from logged tokens at Google's API list prices; the runs used an Antigravity plan.
- **Smaller and cheaper models often fail without it.** On set 2, Luna 6 passed 5 of 9 runs with the kit and none of 9
  without; with the kit it still failed all three Regions runs. On the development tasks every kit run passed, against 59% without.
- Development-task savings are overstated, because the kit was built on those tasks.

Results by provider, model and task: **[cozyroc.github.io/ssis-agent-kit](https://cozyroc.github.io/ssis-agent-kit/)**.
Method, caveats, logs and history: [`benchmarks/`](benchmarks/README.md).

## Requirements

- Windows with SSIS (SQL Server Integration Services 2016-2025, with its assemblies in the GAC and `dtexec`) and .NET Framework 4.8.
- A SQL Server to run the packages against.
- For the skill's scripts: a C# compiler (Visual Studio Build Tools or the .NET SDK) and Python 3. The MCP server needs neither:
  it compiles in-process and has its own reviewer, inspector and project writer.

`scripts\doctor.ps1` (or the `ssis_doctor` tool) checks all of this.

## Install

**One line** (PowerShell; downloads the latest release, checks its SHA-256, unpacks it to `%LOCALAPPDATA%\ssis-agent-kit`,
registers the skill and the MCP server, and runs the doctor; run it again to upgrade):

    irm https://github.com/cozyroc/ssis-agent-kit/releases/latest/download/web-install.ps1 | iex

Prefer to read the script first, or need options (`-Version 1.0.0`, `-NoSkill`, `-NoMcp`, `-Uninstall`)? Download it and run it:

    irm https://github.com/cozyroc/ssis-agent-kit/releases/latest/download/web-install.ps1 -OutFile web-install.ps1
    powershell -NoProfile -ExecutionPolicy Bypass -File web-install.ps1

**Ask your agent:** "Install the SSIS Agent Kit from https://github.com/cozyroc/ssis-agent-kit (its README has a one-line
installer), then show me the doctor's output." Any agent that can run PowerShell can do this.

**By hand:** download `ssis-agent-kit-<version>-win-x64.zip` from [Releases](https://github.com/cozyroc/ssis-agent-kit/releases),
unpack it anywhere, and run `scripts\install.ps1` from it. The zip holds the skill and the prebuilt MCP server (`mcp\bin`).

**From source:** clone the repo and run `scripts\install.ps1`; it builds the MCP server first (needs the .NET SDK).

## Use it with your agent

The kit does not depend on a particular agent. Pick what your agent supports:

- **MCP server** (any MCP client that starts local stdio servers): register `ssis-agent-kit-mcp.exe`; see `mcp/README.md`.
  The agent calls `ssis_guide` first and follows it.
- **Skill** (agents that load `SKILL.md` skills): put this folder, or a link to it, in the agent's skills folder as `ssis-agent-kit`.
- **Any other agent that can run shell commands:** tell it to read `SKILL.md` in this folder before SSIS work, for example in
  your `AGENTS.md` or project instructions.

`scripts\install.ps1` (which the installers above run) registers the skill and the server where it recognises the agent's
config (currently Claude Code, Codex and OpenCode), prints the entries for any other agent, and runs the doctor.
Running it again re-points the registrations at that copy; `-Uninstall` removes them.

| Path | What it is |
|---|---|
| `SKILL.md` | The skill's core (~14 KB): which workflow fits (create, change, diagnose, deploy) and what to know first, the build workflow, how to check a run, API of the common components, the rules that break builds and runs, and which `ref/` module to read for what. Agents read this first. |
| `ref/*.md` | Skill modules an agent reads only when its task needs them: data-flow details and recipes, file sources and error rows, control flow (loops, File System, Execute Package, event handlers), incremental loads (Execute SQL results and parameters, conditional and failure paths), ADO.NET/ODBC, advanced transforms, changing an existing project in place, troubleshooting. Keeps the always-read part small. |
| `lib/SsisKit.cs` | Thin C# helpers over the SSIS managed object model: project params and connections, Execute SQL (with result and parameter bindings), conditional/failure/completion precedence, File System (all operations), Execute Package, Expression Task, For Loop and Foreach file loop, expression and package parameters and property expressions, and data-flow components (OLE DB, ADO.NET and ODBC sources and destinations, OLE DB Command, error-row redirect, Derived Column, Conditional Split, Row Count, Lookup, Aggregate, Sort, Multicast, Union All, Merge Join, Unpivot, Slowly Changing Dimension, Data Conversion, Flat File source and destination), event handlers, and `SsisProject.Open` to change an existing project in place (keeps package IDs and names). |
| `scripts/build.ps1` | Compiles your `Build.cs` with the kit (Roslyn, x64, SSIS assemblies of `-Target`), runs it, validates every package and saves the `.ispac`; with `-Run <packages> -Param ... -Dtproj` it also runs those packages (the entry points; `*` = every package) and writes the project in the same call. Compile errors on kit calls get a `HINT:` line. |
| `scripts/run.ps1` | Runs or validates a package from an `.ispac` with the matching dtexec, setting project parameters (`/Set` syntax), and prints only errors (known-harmless warnings are marked). |
| `scripts/inspect.py` | Readable outline of an `.ispac`/`.dtsx`: parameters, connections, variables, tasks, expressions, components, paths. |
| `scripts/review.py` | Read-only review of an `.ispac`: what validation misses (dropped rows, unmapped columns, locale, parallel tasks, ...) plus a checklist of the spec's lines. |
| `scripts/dtproj.py` | Writes a Visual Studio project folder (`.dtproj` in VS 2026 layout, `.database`, `.sln`, unpacked packages) from an `.ispac`. |
| `scripts/doctor.ps1` | Checks the machine: SSIS versions, compiler, Python, OLE DB driver, SQL Server and its memory limit. |
| `scripts/install.ps1` | Registers (or with `-Uninstall` removes) the skill and the MCP server for the agents it recognises and prints the settings for others; in a source checkout it builds the server first. |
| `scripts/web-install.ps1` | The one-line installer: downloads a release, checks its SHA-256, unpacks it per version and runs `install.ps1`. |
| `scripts/package.ps1` | Builds the release zip (skill + prebuilt server + notices), its `.sha256`, and smoke-tests the server. |
| `examples/setup.sql` | Creates the demo databases the examples run on: a small retail chain (`SsisKitDemo_Src`: stores, products, 6000 sales) and an empty `SsisKitDemo_DW`. |
| `examples/Starter` | The example to copy first: two packages with project parameters, Execute SQL with a property expression, Derived Column, Conditional Split, Row Count, Lookup with a no-match branch, Aggregate, Sort and a dated CSV export. |
| `examples/Extras` | Sequence, `?` source parameters, Multicast, Aggregate statistics, Data Conversion, Union All, Merge Join, Type 1 SCD with an OLE DB Command, Foreach file loop. |
| `examples/Files` | Flat File Source in a file loop with bad lines to an error table, File System move (copy + delete), ADO.NET and ODBC, For Loop + Expression Task, Execute Package with a parameter binding. |
| `examples/Incremental` | Watermark read with an Execute SQL single-row result, `?` parameters bound to variables, staging + MERGE, advancing the watermark, conditional and failure paths. |
| `mcp/` | The same kit as an MCP server (C#, .NET Framework 4.8, official ModelContextProtocol SDK): `ssis_guide`, `ssis_build`, `ssis_run`, `ssis_inspect`, `ssis_review`, `ssis_write_dtproj`, `ssis_doctor`, `sql_query`. See `mcp/README.md`. |
| `benchmarks/` | Agent benchmark results, the tasks, their reference solutions (`benchmarks/solutions`, never shown to agents), and `run.ps1`, which runs a round unattended (launchers for the `claude`, `codex` and `opencode` CLIs). |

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
