# SSIS Agent Kit MCP server

The same kit as the skill, served as MCP tools over stdio. C#, .NET Framework 4.8, x64 (the SSIS runtime is .NET Framework),
built on the official [`ModelContextProtocol`](https://www.nuget.org/packages/ModelContextProtocol) C# SDK.

| Tool | Replaces | What it does |
|---|---|---|
| `ssis_guide` | reading `SKILL.md` | Workflow, cheat sheet, API reference, recipes and gotchas (generated from `SKILL.md`), or an example `Build.cs` |
| `sql_query` | `sqlcmd -W -s "\|"` | T-SQL with Windows auth, compact pipe output; always rolled back |
| `ssis_build` | `build.ps1` | Compiles `Build.cs` + the embedded `SsisKit.cs` in-process with Roslyn, runs the generator (validate + save `.ispac`); optionally also runs packages (`run_packages`, `parameters`) and writes the `.dtproj` (`dtproj_folder`) in the same call |
| `ssis_run` | `run.ps1` | dtexec with `/Set` project parameters (given as an object), condensed errors |
| `ssis_inspect` | `inspect.py` | Outline of an `.ispac` / `.dtsx` |
| `ssis_review` | `review.py` | Read-only review: dropped rows, unmapped columns, locale, parallel tasks, ... plus a checklist of the spec's lines |
| `ssis_doctor` | `doctor.ps1` | Installed SSIS versions (build targets + dtexec), OLE DB driver, SQL Server and its memory limit |
| `ssis_write_dtproj` | `dtproj.py` | `.dtproj` / `.database` / `.sln` from an `.ispac`, with a consistency check |

`SsisKit.cs`, `SKILL.md`, `ref/*.md` and `examples/*/Build.cs` are embedded at build time, so the skill and the server never drift apart.
The server itself does not load SSIS: generators run as child processes (no stdin inherited), so a crash cannot take the server down.
At start-up it warms the compiler and SSIS in the background, so the agent's first `ssis_build` takes seconds instead of ~18 s.
Measurements and the design choices behind them: `benchmarks/README.md` (MCP v1.1).

## Build

    dotnet build mcp\SsisKit.Mcp -c Release

Output: `mcp\SsisKit.Mcp\bin\Release\net48\ssis-agent-kit-mcp.exe`. Release zips ship it prebuilt in `mcp\bin`
(see the main README). Building needs only the .NET SDK; running packages needs SSIS (assemblies in the GAC and dtexec).

`ssis_build` takes `target` ("2025", "2022", "2019", "2017", "2016"; default: the newest SSIS installed, which `ssis_doctor` marks) to build with that SSIS version; `ssis_run` uses the
dtexec of the version that built the `.ispac` (started with stdin from NUL: dtexec 15 rejects a piped stdin).

## Register

`scripts\install.ps1` builds the server, registers it with the agent tools it recognises (Claude Code, Codex, OpenCode) and
prints the entry for anything else. Any MCP client that can start a local stdio server works. Most clients take this shape
(the key is `mcpServers` in most clients, `servers` in VS Code):

    "ssis-agent-kit": { "type": "stdio", "command": "C:\path\to\ssis-agent-kit-mcp.exe" }

TOML-based clients (Codex `~/.codex/config.toml`):

    [mcp_servers.ssis-agent-kit]
    command = 'C:\path\to\ssis-agent-kit-mcp.exe'
    tool_timeout_sec = 600

Give the server a generous tool timeout (600 s or more): `ssis_build` with `run_packages` runs every package and can take minutes.

Clients keep the server running while their sessions live, which locks the exe: stop `ssis-agent-kit-mcp` processes before rebuilding
(`Get-Process ssis-agent-kit-mcp | Stop-Process`), or register a copied build instead of the `bin` folder.

`--hide-example <Name>` (repeatable) hides an embedded example; kept for testing; the shipped examples are not benchmark answers.
