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
| **Control flow** | Execute SQL Task; File System Task (create folder, copy, move, rename, delete files and folders); Execute Package Task (project reference, child parameters bound to parent variables); Expression Task; Data Flow Task; Sequence Container; For Loop; Foreach Loop with the File Enumerator (folder, file mask, recursion, file-name variable); success precedence chains |
| **Data flow sources** | OLE DB Source from SQL text, from a variable, or with `?` parameters mapped to variables; ADO.NET Source; ODBC Source; Flat File Source (delimited, header, text qualifier, code page, path from a variable for file loops) |
| **Transformations** | Derived Column; Data Conversion; Conditional Split; Lookup (full cache, join and return columns, redirect / ignore / fail on no match); Aggregate (group by, count, count all, count distinct, sum, avg, min, max with the output types SSIS requires); Sort (with duplicate removal); Multicast; Union All; Merge Join (inner, left, full; sorted-input flags set for you); Row Count; OLE DB Command (parameterized SQL per row); Slowly Changing Dimension (business key, Type 1 changing, Type 2 historical and fixed attributes) |
| **Destinations** | OLE DB Destination (fast load, columns mapped by name, unmapped columns reported); Flat File Destination with its own connection manager (delimiter, header, column order, US locale for numbers); ADO.NET Destination (bulk insert); ODBC Destination (batch insert) |
| **Error handling** | Lookup no-match output (redirect, ignore or fail); data errors fail the component by default, so bad rows never vanish silently; one call redirects any component's bad rows to an error output (error code and column) for an error table |
| **Expressions** | Helpers that build SSIS expression strings (quoting, concatenation, paths, `yyyyMM` and ISO dates), so agents never hand-escape `\"` or `\\` |

**Outside the helpers**, an agent can still use the full object model in the same `Build.cs`: `Flow.Add(classId, name)` adds
any data-flow component, and `Executables.Add("STOCK:...")` any task. Those paths work but have no kit-specific guidance
yet: Script Task / Script Component, Send Mail, FTP, Excel / XML sources and destinations, CDC, fuzzy and term
components, and third-party components.

## Benchmarks

Each run gives one coding agent a written spec and an empty folder and lets it work, with no Visual Studio, until the task's
acceptance test passes. The test runs the packages and checks every value against the source data. Three tasks:

- **CustomerSales**: two packages with expressions, Conditional Split, Lookup, Aggregate, Sort, a dated CSV export and
  project parameters (33 checks).
- **Ingest**: a CSV file loop with bad rows to an error table, file moves, ADO.NET and ODBC, and a child package run from a
  For Loop (29 checks).
- **Delta**: an incremental load with a watermark, MERGE and branches on row count and failure.

All runs are at low reasoning effort, from 2026-12-03 to 2026-12-07. With the kit: the median of 3 runs per model and task
(rounds 20-22; Luna 6: 1 run, rounds 35-37). Without it: 1 run each (rounds 23-25, 31 and 38-40). Time is the whole run,
from start until the agent finished with a passing project; tokens are input tokens. Cost is what the run's tokens cost at
API list prices, cached input included (Claude: Anthropic's prices; GPT: third-party price lists, as OpenAI's page was not
reachable).

**Without the kit: 13 of 18 runs passed. With it: 48 of 48.**

**Cost to get the job done** (totals for all three tasks; every model passed 3/3 with the kit; sorted by kit cost, cheapest first):

| Model | Kit: cost ($) | Kit: time (s) | No kit: passed | No kit: time (s) | No kit: cost ($) |
|---|--:|--:|---|--:|--:|
| Luna 6 | **0.05** | 525 | ❌ 0/3 | — | 0.25 spent |
| Terra 6.1 | **0.15** | 316 | ❌ 1/3 | — | 0.32 spent |
| Sol 6.2 | **0.29** | 306 | ✅ 3/3 | 963 | 0.97 |
| Qwen4 Max¹ | **0.59** | 624 | not run |  |  |
| Sonnet 5.5 | **0.60** | 180 | ✅ 3/3 | 1945 | 4.21 |
| Kimi K3.1 Pro¹ | **0.78** | 406 | not run |  |  |
| Astra 6.2 | **0.92** | 280 | ✅ 3/3 | 718 | 1.90 |
| Gemini 4 Argon¹ | **1.11** | 442 | not run |  |  |
| Opus 5.5 | **1.17** | 180 | ✅ 3/3 | 833 | 3.34 |
| GLM 5.4¹ | **1.19** | 1057 | not run |  |  |
| Grok 4.7¹ | **1.39** | 757 | not run |  |  |

¹ Through OpenCode (OpenCode Go) at its prices, each model's default effort, 1 run per task (rounds 26-30).

With the kit, every model passed every task; the cheapest runs were the small GPT models and the fastest were Sonnet and Opus.
Without it, the two cheapest models could not do the job at all: Luna gave up or ran out of time on all three tasks, Terra on two.

Per task (seconds · input tokens · cost), in the same order:

| Model | Task | No kit | With the kit | Saved |
|---|---|---|---|---|
| Luna 6 | CustomerSales | ❌ gave up at 837 s · 8.79M · $0.12 | ✅ 190 s · 0.68M · $0.017 | **fails without the kit** |
| | Ingest | ❌ out of time at 900 s · 7.28M · $0.10 | ✅ 160 s · 0.72M · $0.016 | **fails without the kit** |
| | Delta | ❌ gave up at 331 s · 1.96M · $0.03 | ✅ 175 s · 0.66M · $0.017 | **fails without the kit** |
| Terra 6.1 | CustomerSales | ❌ gave up at 141 s · 0.51M · $0.07 | ✅ 101 s · 0.22M · $0.045 | **fails without the kit** |
| | Ingest | ❌ gave up at 166 s · 0.64M · $0.08 | ✅ 105 s · 0.31M · $0.048 | **fails without the kit** |
| | Delta | 361 s · 1.58M · $0.17 | 110 s · 0.35M · $0.054 | **70% time · 78% tokens · 69% cost** |
| Sol 6.2 | CustomerSales | 316 s · 1.00M · $0.28 | 100 s · 0.19M · $0.082 | **68% · 81% · 71%** |
| | Ingest | 416 s · 1.81M · $0.39 | 106 s · 0.33M · $0.098 | **75% · 82% · 75%** |
| | Delta | 231 s · 0.87M · $0.30 | 100 s · 0.29M · $0.11 | **57% · 67% · 63%** |
| Sonnet 5.5 | CustomerSales | 331 s · 2.16M · $0.90 | 55 s · 0.38M · $0.21 | **83% · 82% · 76%** |
| | Ingest | 852 s · 10.19M · $2.23 | 75 s · 0.31M · $0.19 | **91% · 97% · 91%** |
| | Delta | 762 s · 3.97M · $1.08 | 50 s · 0.37M · $0.20 | **93% · 91% · 82%** |
| Astra 6.2 | CustomerSales | 236 s · 0.76M · $0.70 | 100 s · 0.21M · $0.31 | **58% · 72% · 56%** |
| | Ingest | 296 s · 0.66M · $0.72 | 105 s · 0.23M · $0.33 | **65% · 65% · 55%** |
| | Delta | 186 s · 0.46M · $0.48 | 75 s · 0.16M · $0.29 | **60% · 65% · 40%** |
| Opus 5.5 | CustomerSales | 241 s · 0.79M · $0.94 | 55 s · 0.37M · $0.40 | **77% · 53% · 58%** |
| | Ingest | 366 s · 2.25M · $1.39 | 65 s · 0.31M · $0.36 | **82% · 86% · 74%** |
| | Delta | 226 s · 1.23M · $1.01 | 60 s · 0.47M · $0.41 | **73% · 62% · 60%** |

**In total, for the 13 pairs where both passed: 4820 s, 27.7M tokens and $10.59 without the kit; 1056 s, 3.97M tokens and
$3.03 with it: 78% less time (4.6× faster), 86% fewer tokens and 71% lower cost.** Cost falls less than tokens because most
of a no-kit run's extra input is cached and cheap. The passing no-kit runs also took 12-92 steps (Luna's failed ones up to 144), against 4-18 with the kit.

**Effort:** Luna 6 at extra-high effort also passed all three tasks with the kit, but was much slower (291-326 s per task).

**Other models work too.** Through OpenCode (OpenCode Go), with the kit and the models' default effort, one run each
(rounds 26-30), **15 of 15 runs passed**, most on their first build:

| Model | CustomerSales | Ingest | Delta |
|---|---|---|---|
| Gemini 4 Argon | 198 s · 0.23M · $0.41 | 112 s · 0.20M · $0.32 | 132 s · 0.22M · $0.38 |
| Kimi K3.1 Pro | 127 s · 0.41M · $0.25 | 127 s · 0.49M · $0.24 | 152 s · 0.53M · $0.29 |
| Qwen4 Max | 217 s · 0.64M · $0.21 | 181 s · 0.46M · $0.17 | 226 s · 0.59M · $0.21 |
| Grok 4.7 | 301 s · 0.52M · $0.50 | 236 s · 0.45M · $0.43 | 220 s · 0.45M · $0.46 |
| GLM 5.4 | 523 s · 1.41M · $0.61 | 272 s · 0.45M · $0.24 | 262 s · 0.71M · $0.34 |

They took 1.1-10× as long as the GPT and Claude models with the kit (medians of 50-110 s per task), at $0.17-0.61 per
run at OpenCode's prices; the cost ranking above places them between Sol 6.2 and Opus 5.5.

**Fixed-pattern generators are not a shortcut.** [SSIS Copilot Toolkit](https://github.com/samueltauil/ssis-copilot-toolkit)
generates four package patterns (staging, Type 1 and Type 2 dimensions, facts) from metadata. On CustomerSales, which needs
more than those patterns, the agent first wrote about 540 lines extending the generator and took 1450 s and 234k tokens,
against 980 s and 114k with no toolkit and 115 s with this kit (Opus 5.5, rounds 1-2).

Details, per-run data, logs and caveats are in [`benchmarks/`](benchmarks/README.md).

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
| `SKILL.md` | The skill's core (~10 KB): workflow, API of the common components, the rules that break builds and runs, and which `ref/` module to read for what. Agents read this first. |
| `ref/*.md` | Skill modules an agent reads only when its task needs them: data-flow details and recipes, file sources and error rows, control flow (loops, File System, Execute Package), incremental loads (Execute SQL results and parameters, conditional and failure paths), ADO.NET/ODBC, advanced transforms, troubleshooting. Keeps the always-read part small. |
| `lib/SsisKit.cs` | Thin C# helpers over the SSIS managed object model: project params and connections, Execute SQL (with result and parameter bindings), conditional/failure/completion precedence, File System (all operations), Execute Package, Expression Task, For Loop and Foreach file loop, expression and package parameters and property expressions, and data-flow components (OLE DB, ADO.NET and ODBC sources and destinations, OLE DB Command, error-row redirect, Derived Column, Conditional Split, Row Count, Lookup, Aggregate, Sort, Multicast, Union All, Merge Join, Slowly Changing Dimension, Data Conversion, Flat File source and destination). |
| `scripts/build.ps1` | Compiles your `Build.cs` with the kit (Roslyn, x64, SSIS assemblies of `-Target`), runs it, validates every package and saves the `.ispac`; with `-Run * -Param ... -Dtproj` it also runs every package and writes the project in the same call. Compile errors on kit calls get a `HINT:` line. |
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
- **Fast feedback.** Build plus validate takes seconds, and a real run takes seconds more. Validation does not catch parameter-mapping or conversion errors, so the workflow always runs every package.
- **No Visual Studio.** `devenv /build` hangs, and checking the designer cost the agents 3–10 minutes per run. `dtproj.py` writes the project file in the layout VS saves.
- **Known traps are built in.** These include locale 1033, Aggregate output types, Lookup types taken from the reference query, the `/Set` syntax, and resetting component names after `ProvideComponentProperties`.

## Changes

After the low-effort benchmark round (2026-11-21):

- **Parallel builds are safe.** `build.ps1` no longer stops every process named `Build`, so builds in different folders don't kill each other's generators.
- **The compiler can come from the .NET SDK.** If there is no Visual Studio Roslyn compiler, `build.ps1` uses the .NET SDK's `csc.dll`, and `-Csc` accepts either. Standard library references are passed explicitly, so both compilers behave the same.
- **Saves don't leave broken files.** `Save` writes to a temp file and then renames it. A failed save prints `SAVE FAILED <reason>` and leaves the previous `.ispac` intact, instead of exiting with -1 and an empty file.
- **No hand-written escapes.** `Ssis.Str`, `Ssis.Cat` and `Ssis.PathJoin` build SSIS string expressions, so nobody writes `\"` or `\\\\` by hand. Hand escaping was the most common build break.
- **Kit v3 (after rounds 7-11, 2026-11-23):** one-call build + run + `.dtproj` in `build.ps1`; errors that say what to do (wiring one
  output twice, unknown types and reference columns, tables missing at build time, `HINT:` lines on compile errors); harmless warnings
  marked; SQL Server 2016-2022 targets with the matching dtexec (stdin from a file - dtexec 15 rejects a piped stdin); Union All,
  Merge Join, SCD, OLE DB Command and Foreach file helpers; `review.py` / `ssis_review`; `doctor.ps1` / `ssis_doctor`; `install.ps1`;
  `benchmarks/run.ps1`.
- **More built-in components (2026-12-02):** Flat File Source, error-row redirect, File System copy/move/rename/delete, Execute Package
  (project reference with parameter bindings), Expression Task, For Loop, ADO.NET and ODBC connections, sources and destinations.
- **After benchmark round 13 (2026-12-03):** `Ssis.FileName(pathExpr)` (the file name of a loop's full path) and
  `proj.Odbc(name, server, database)` (newest installed SQL Server ODBC driver, `Encrypt=Yes`, a clear error when none is
  installed), which every kit run had written by hand;
  SKILL.md warns that `sqlcmd` can garble accented text and no longer suggests that `-Csc` is needed.
- **SKILL.md has a complete API reference.** Every model had been opening the 34 KB `SsisKit.cs` to find signatures. SKILL.md also has an opening that says what the kit contains and to keep going, compact `sqlcmd -W` schema output, the using directives for SSIS types, and flat-file facts (`DT_UI8` goes straight in; `DT_CY` drops trailing zeros).

## Releasing

Push a tag such as `v1.0.0`. `.github/workflows/release.yml` runs `scripts/package.ps1` on a Windows runner (no SSIS needed:
the server only loads SSIS when an agent's program runs) and publishes a GitHub release with
`ssis-agent-kit-<version>-win-x64.zip`, its `.sha256` and `web-install.ps1`. The tag sets the version the server reports.
To try the packaging without publishing: Actions > release > Run workflow, or run `scripts\package.ps1 -Version 0.0.0-dev`
locally (output in `out\release`).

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
