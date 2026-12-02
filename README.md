# SSIS Agent Kit

A toolkit that lets AI coding agents build SSIS projects from code: thin C# helpers over the SSIS managed object model,
scripts that build, run, review and package the result, and the same workflow as an agent skill (`SKILL.md`) and as an
MCP server. No Visual Studio and no hand-written `.dtsx` XML. Targets SSIS 17 / SQL Server 2025 by default, 2016-2022 with
`-Target`.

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
- **Skill** (agents that load `SKILL.md` skills): put this folder, or a link to it, in the agent's skills folder as `ssis-authoring`.
- **Any other agent that can run shell commands:** tell it to read `SKILL.md` in this folder before SSIS work, for example in
  your `AGENTS.md` or project instructions.

`scripts\install.ps1` (which the installers above run) registers the skill and the server where it recognises the agent's
config (currently Claude Code, Codex and OpenCode), prints the entries for any other agent, and runs the doctor.
Running it again re-points the registrations at that copy; `-Uninstall` removes them.

| Path | What it is |
|---|---|
| `SKILL.md` | The skill: workflow, API cheat sheet, environment facts, and every gotcha seen in practice. Agents read this first. |
| `lib/SsisKit.cs` | Thin C# helpers over the SSIS managed object model: project params and connections, Execute SQL, File System and Foreach file loop, expression variables and property expressions, and data-flow components (OLE DB source/destination/command, Derived Column, Conditional Split, Row Count, Lookup, Aggregate, Sort, Multicast, Union All, Merge Join, Slowly Changing Dimension, Data Conversion, Flat File). |
| `scripts/build.ps1` | Compiles your `Build.cs` with the kit (Roslyn, x64, SSIS assemblies of `-Target`), runs it, validates every package and saves the `.ispac`; with `-Run * -Param ... -Dtproj` it also runs every package and writes the project in the same call. Compile errors on kit calls get a `HINT:` line. |
| `scripts/run.ps1` | Runs or validates a package from an `.ispac` with the matching dtexec, setting project parameters (`/Set` syntax), and prints only errors (known-harmless warnings are marked). |
| `scripts/inspect.py` | Readable outline of an `.ispac`/`.dtsx`: parameters, connections, variables, tasks, expressions, components, paths. |
| `scripts/review.py` | Read-only review of an `.ispac`: what validation misses (dropped rows, unmapped columns, locale, parallel tasks, ...) plus a checklist of the spec's lines. |
| `scripts/dtproj.py` | Writes a Visual Studio project folder (`.dtproj` in VS 2026 layout, `.database`, `.sln`, unpacked packages) from an `.ispac`. |
| `scripts/doctor.ps1` | Checks the machine: SSIS versions, compiler, Python, OLE DB driver, SQL Server and its memory limit. |
| `scripts/install.ps1` | Registers (or with `-Uninstall` removes) the skill and the MCP server for the agents it recognises and prints the settings for others; in a source checkout it builds the server first. |
| `scripts/web-install.ps1` | The one-line installer: downloads a release, checks its SHA-256, unpacks it per version and runs `install.ps1`. |
| `scripts/package.ps1` | Builds the release zip (skill + prebuilt server + notices), its `.sha256`, and smoke-tests the server. |
| `examples/CustomerSales` | Two-package reference project; passes the CustomerSales acceptance test (33/33). |
| `examples/Smoke` | Covers the remaining helpers; verified against SQL. |
| `examples/Extras` | Union All, Merge Join, Type 1 SCD with an OLE DB Command, Foreach file loop; verified against SQL by `mcp/tests/regression.py`. |
| `mcp/` | The same kit as an MCP server (C#, .NET Framework 4.8, official ModelContextProtocol SDK): `ssis_guide`, `ssis_build`, `ssis_run`, `ssis_inspect`, `ssis_review`, `ssis_write_dtproj`, `ssis_doctor`, `sql_query`. See `mcp/README.md`. |
| `benchmarks/` | Agent benchmark results, the task, and `run.ps1`, which runs a round unattended (launchers for the `claude` and `codex` CLIs). |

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
