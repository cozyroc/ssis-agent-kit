# Changes

## 1.1.2 (2026-12-17)

Install and first-run fixes from a test on a machine with only SQL Server 2016's SSIS and no local SQL Server.

**Changed default**
- **Builds use the newest SSIS installed** when no target is given (`build.ps1 -Target`, `ssis_build` `target`), instead of
  always 2025. The newest version with both assemblies and `dtexec` wins, else the newest with assemblies, else 2025, as before.
  `build.ps1` and `ssis_build` print the target they chose; the doctor marks it `(default)` and no longer warns that 2025 is
  missing. Pass a target to build for another version, as before.
- Writing the Visual Studio project (`dtproj.py`, `ssis_write_dtproj`) without a target takes the version that built the
  `.ispac` (before, `SQLServer2025`). `ssis_build` with `dtproj_folder` and no target writes the version it chose.
  `run.ps1` and `ssis_run` still use the `dtexec` of the version that built the `.ispac`.

**Installer**
- Claude Code: the installer finds the `claude` command on PATH or where its installers put it (`~\.local\bin`, npm,
  `~\.claude\local`). When it cannot, it prints the exact `claude mcp add --scope user ssis-agent-kit -- "<exe>"` command
  instead of skipping Claude Code without a word.

**Doctor** (`doctor.ps1` and `ssis_doctor`)
- SQL Server on the default `localhost`: when the connection fails, the doctor says whether no local instance is installed, only
  named instances are (and which), or the service is stopped, and reports a WARN instead of a FAIL: builds need no server, and
  the databases can be elsewhere (`-Server`). A server you name still FAILs when it cannot connect.
- Python: the Microsoft Store shortcut no longer passes as Python. The doctor runs Python and needs Python 3; otherwise it
  WARNs (the MCP server needs no Python), naming the Store shortcut when that is what it found.

**Benchmarks** (not part of the release zip)
- No benchmark ran on 1.1.2. The benchmark machine has SSIS 2025 installed, so its default target is unchanged.

## 1.1.1 (2026-12-17)

Fixes since 1.1.0 (`35e86c5`). No change to the helpers' API or the workflow.

**Kit**
- `SsisProject.Open` on a `.dtproj` reads the project manifest with its namespace: it takes only the packages and connection
  managers the manifest lists and keeps their `SSIS:EntryPoint` flags (1.1.0 dropped them). A folder without a `.dtproj` still
  takes every `.dtsx` and `.conmgr` file. `ref/existing.md` updated to match.
- `inspect.py` and `ssis_inspect` redact credentials (passwords, keys, tokens, shared access signatures) in connection strings
  and property expressions, and values marked sensitive.
- `dtproj.py` and `ssis_write_dtproj` check the `.ispac` manifest against its files before writing anything (missing, extra or
  duplicate members, unsafe names) and escape names written into the project XML.

**Installer**
- `web-install.ps1` no longer deletes the version it has just installed when the install folder is given as an 8.3 short path,
  and has more checks (tests in `scripts/tests/web-install.tests.ps1`). The release zip no longer ships `scripts/tests`.

**Benchmarks** (not part of the release zip)
- Rounds 117 onward (Sol 6.2 and both DeepSeek V4.1 Flash models on held-out set 2, the third Astra 6.3 set 2 repeat) ran on
  the kit files of this release (kit unchanged since `a0b38ed`). Earlier rounds measured 1.1.0 or earlier, among them held-out
  set 2 on Luna 6 and Terra 6.1 (rounds 81-98), Astra 6.3 on all nine tasks (99-116) and the Gemini 4 runs.

## 1.1.0 (2026-12-08)

Everything since 1.0.0 (`b65de66`, 2026-12-03).

**Kit**
- **Change existing projects in place** (from held-out set 1, commit `5e413d2`): `SsisProject.Open` on an `.ispac`, `.dtproj` or
  project folder keeps package and connection IDs, names and parameters; `p.Find`, `p.OpenFlow`, `f.Get`, `f.Unlink`,
  `f.MapColumn`; new module `ref/existing.md`. Also `f.Unpivot`, `container.OnEvent("OnError")` event handlers, `localeId` on
  flat-file sources and destinations, and Merge Join checks for database-sorted text keys and mismatched key types.
- **Workflow by task** (`SKILL.md` and the MCP guide): create, change, diagnose and deploy, and what to know before starting
  (entry points, parent/child packages, side effects, parameters, IDs to keep). The one-call build now runs the entry points
  (`-Run Main`, `run_packages: ["Main"]`) where the docs used to suggest every package; `*` is for projects whose packages are
  independent.
  New "Checking a run" section: data checks, resetting what a run changed, reruns of incremental loads, and triggering the
  failure behavior a task describes. Diagnosing starts by reproducing the failure, not by rebuilding.
- **Reading the kit's code is allowed when the docs do not answer**: `SKILL.md` no longer forbids it; the MCP server serves one
  helper's source with `ssis_guide` section `source <Name>`.
- `ref/existing.md` no longer says every hand edit of `.dtsx` XML loses IDs: it prefers the object model, allows a minimal XML edit
  where the API cannot reach a property, and adds a preservation check. `inspect.py` and `ssis_inspect` print each package's
  `DTSID` for that check.
- The MCP server's instructions and tool descriptions follow the same workflow.

**Benchmarks** (not part of the release zip)
- Held-out set 2 (rounds 59-76) and the Change rerun (77-78) recorded. These runs measured the kit as of `5e413d2`; the workflow
  and documentation changes above were not benchmarked.
- Claims narrowed: "not used to develop or tune this kit version" instead of "not trained on"; set 2 is an efficiency result for
  two strong models (every run passed with and without the kit), with totals and per-cell medians explained; run counts per round
  corrected; raw results unchanged.
- `benchmarks/run.ps1` switches Claude Code and Codex memory off for every run, per process (`-KeepAgentMemory` to keep it), and
  records it in a `memory` column; `benchmarks/tests/agent-launch.tests.ps1` checks this without starting an agent. Earlier runs
  had memory on.

## Development log before 1.1.0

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
- **From held-out set 1 (2026-12-07):** general gaps the held-out tasks exposed, fixed without anything task-specific
  (`benchmarks/leakcheck.py` checks that no task's tables, packages or projects appear in the kit):
  `SsisProject.Open` changes an existing project in place (keeps package and connection IDs, names and parameters), with
  `p.Find`, `p.OpenFlow`, `f.Get`, `f.Unlink`, `f.MapColumn` (new module `ref/existing.md`); `f.Unpivot`; `container.OnEvent("OnError")`
  event handlers; `localeId` on flat-file sources and destinations (decimal commas, `dd.MM.yyyy`); `MergeJoin` warns when text keys
  are sorted by the database and rejects join keys of different types. Also removed a Delta table name from a doc comment.
- **SKILL.md has a complete API reference.** Every model had been opening the 34 KB `SsisKit.cs` to find signatures. SKILL.md also has an opening that says what the kit contains and to keep going, compact `sqlcmd -W` schema output, the using directives for SSIS types, and flat-file facts (`DT_UI8` goes straight in; `DT_CY` drops trailing zeros).
