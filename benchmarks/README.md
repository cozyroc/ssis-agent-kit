# Benchmarks: building an SSIS project with and without SSIS Agent Kit

Agent runs from 2026-11-20 to 2026-11-23 that shaped the kit. Each run asked one coding agent to build the same SSIS project
from a written spec, without Visual Studio, until a shared acceptance test passed. Kept for future analysis: the task,
the prompts, metrics for every run, each agent's own final report, and the code each agent wrote.

**Main result (same task, low effort, one run per cell):** with the kit every model passed on its first acceptance run in
about 1-2 minutes. Without it, 3 of 5 passed, after 2-6 acceptance runs and 5-15 minutes each.

| Model (low effort) | No kit (r6) | Skill (r4) | MCP (r5) |
|---|---|---|---|
| Astra 6.2 | ✅ 5.4 min · 0.90M tok · 2nd run | ✅ 1.5 min · 0.17M · 1st | ✅ 1.9 min · 0.21M · 1st |
| Terra 6.1 | ❌ gave up after 0.4 min, nothing built | ✅ 1.3 min · 0.20M · 1st | ✅ 1.8 min · 0.38M · 1st |
| Sol 6.2 | ✅ 5.4 min · 1.30M · 5th run | ✅ 1.5 min · 0.28M · 1st | ✅ 1.6 min · 0.29M · 1st |
| Sonnet 5.5 | ✅ 13.3 min · 5.02M · 6th run | ✅ 0.8 min · 0.31M · 1st | ✅ 0.8 min · 0.36M · 1st |
| Haiku 5.5 | ❌ stopped by hand at 15.4 min · 12.3M · nothing built | ✅ 1.7 min · 0.51M · 1st | ✅ 1.5 min · 0.55M · 1st |
| **Total** | **3/5** · 40 min · 19.6M | **5/5** · 6.8 min · 1.47M | **5/5** · 7.6 min · 1.79M |

"tok" = input tokens (Claude: including cache reads). "1st/2nd run" = which acceptance run first printed ALL PASSED.
Every pass was re-checked independently with the same acceptance test.

## Folder

| Path | Content |
|---|---|
| `task/REQUIREMENTS-r2.md`, `task/acceptance.py`, `task/setup.sql` | The task used in rounds 2-6, its acceptance test (33 checks) and the database fixture. `REQUIREMENTS-r1.md`: the earlier spec of round 1. |
| `task-ingest/` | The Ingest task of round 13: `REQUIREMENTS.md`, `acceptance.py` (29 checks, runs `Main` twice), `setup.sql` (one warehouse). |
| `prompts/` | The prompt of each round and arm (`r4-kit.txt`, `r5-mcp.txt`, `r6-plain.txt`, ...). Only folder, database and model differ between runs. |
| `runs.json` | Every run folder with round, arm, model and reasoning effort. |
| `results.csv` | Metrics per run (from `tools/metrics.py`, see below). Round 3 Luna Low has two rows: the run and its retry. |
| `reports/` | One file per run: settings, the prompt, and the agent's final report in its own words (unverified claims). `review-r5-mcp-sol-high.md`: the code review of the MCP server. |
| `runs/<run>/` | Source files the agent wrote (Build.cs, scripts), without build output. |
| `tools/metrics.py` | Recomputes `results.csv` from Codex rollouts, Claude Code transcripts and OpenCode's session database (the logs are not in the repo). |

Local paths in copied files are rewritten to placeholders: `<bench>` is the benchmark folder, `<kit>` the kit's folder,
`<repos>` the folder that holds both.

## Setup

- Windows 11 with a non-English locale (decimal commas, which matters for CSV output), SQL Server 2025 + SSIS 17 on localhost.
- Each run: an empty working folder, its own empty warehouse database from `task/setup.sql`, read-only `SsisCmp_Source`.
- Each agent started fresh, with no history, through its own harness (OpenAI models through Codex, Anthropic models
  through Claude Code, free models through OpenCode). Runs of a round started in parallel.
- Arms:
  - **none** - no kit; "choose any approach with what is installed" (hand-written XML, the SSIS object model from C#/PowerShell, ...).
  - **skill** - prompt points to a kit snapshot folder; the agent reads SKILL.md and uses its scripts.
  - **mcp** - prompt names the kit's MCP server (then named `ssis-kit`)'s tools; the skill was hidden (junctions moved away) for these runs.
- The CustomerSales example (an answer key for this task) was hidden in rounds 3-5: removed from the kit snapshot,
  or `--hide-example CustomerSales` on the MCP server.
- Rules in every prompt: no Visual Studio, no schema changes, no SSISDB deployment, no installs; done = acceptance ALL PASSED + a .dtproj.

## Rounds

| Round | Date | What | Runs |
|---|---|---|---|
| r1 | 11-20 | First spec, Visual Studio designer checks allowed; plain runs plus a third-party generator (SSIS Copilot Toolkit, not kept here) | reports only |
| r2 | 11-20 | Kit v1 vs none at the effort each model was first tried with | Astra low, Sol medium, Sonnet high, Opus default |
| r3 | 11-21 | Kit v1, all low effort; Luna at low/medium/high | 6 models + 3 Luna retries |
| r4 | 11-21 | Kit v2 (fixes from r3: helpers for SSIS string escaping, full API reference in SKILL.md, safe parallel builds) | 5 models, low |
| r5 | 11-23 | Same kit as an MCP server (`mcp/`) | 5 models, low |
| r6 | 11-23 | No kit, low effort (fills the "none" column at the same effort) | 5 models, low |
| r7 | 11-23 | Skill and MCP with DeepSeek V4.1 Flash through OpenCode (Azure deployment failed, see below; the free route ran) | DeepSeek, low |
| r8 | 11-23 | Skill and MCP with Qwen4 Max Free (OpenCode) | Qwen, low |
| r9 | 11-23 | Skill with Nemotron 3.5 Lightning Free (OpenCode); stopped under a 3-minute limit | Nemotron, default |
| r10 | 11-23 | MCP v1.1: background warm-up + one-call build, run and `.dtproj` | Sonnet, Astra, low |
| r11 | 11-23 | EzAPI (Microsoft's SSIS wrapper library, built for SSIS 17) instead of the kit; both stopped at the 3-minute limit without a passing project | Sonnet, Astra, low |
| r12 | 11-23 | Kit v3 through the new unattended `benchmarks/run.ps1`: skill and MCP arms all passed the acceptance test (run time 90-95 s per pair) | Sonnet, Astra, low |
| r13 | 12-02 | New Ingest task (flat files, error rows, File System, ADO.NET, ODBC, For Loop, Execute Package): no kit 0/4, skill 3/4 (+1 retry), MCP 4/4 | Sol, Astra, Terra, Sonnet, low |

Round 2 (no kit vs kit v1, minutes): Astra low 4.5 vs 1.7, Sol medium 5.3 vs 2.3, Sonnet high 13.9 vs 1.5, Opus 4.9 vs 1.9.
Higher effort did not help without the kit: Sonnet took 13.9 min at high (r2) and 13.3 min at low (r6).

## Findings

- **The kit is what makes the difference, not reasoning effort.** Without it, agents hit the same traps again and again:
  pipeline COM calls failing from PowerShell, Aggregate output types (`DT_UI8` for counts), Lookup/Derived Column error
  dispositions, project connections not resolving, and the test machine's locale writing decimal commas into the CSV. With the kit, low effort was enough for all five models.
- **Minimal effort per model:** with the kit, low for Astra, Terra, Sol, Sonnet and Haiku; Luna 6 needed high
  (low and medium stopped early claiming they were blocked). Without the kit, low works for Astra/Sol/Sonnet (slowly) but not for Terra or Haiku.
- **Skill vs MCP:** same pass rate; the MCP took about 12% more time and 22% more tokens (tool definitions in every request; Claude
  loads MCP tools on demand, which costs steps). One Terra compile error (`dynamic` needed `Microsoft.CSharp`) accounts for most of
  its difference; that was a kit gap, fixed since. The MCP removes shell quoting and script-location problems and works in clients without skills.
- **Kit v1 -> v2 (r3 -> r4):** time -36%, tokens -53%, steps -43%, no more reads of `SsisKit.cs`, no build failures.

## Other models through OpenCode (r7-r9)

Same task and prompts as r4 (skill) and r5 (MCP); the skill was hidden for the MCP runs and the MCP disabled for the skill runs.

| Model | Effort | Skill | MCP |
|---|---|---|---|
| DeepSeek V4.1 Flash Free | low | ✅ 1.9 min · 0.39M tok · 1st run | ✅ 2.3 min · 0.50M · 1st |
| Qwen4 Max Free | low | ✅ 5.5 min · 0.41M · 1st | ✅ 2.6 min · 0.26M · 1st |
| Nemotron 3.5 Lightning Free | default | ❌ stopped at 12.4 min: 6 failed builds, no package run | not run |

- **DeepSeek and Qwen** did clean work (one build, no failed package runs). Qwen's skill run did the same work as its MCP run
  in twice the time: free endpoints answer at varying speed, so their times say little about the models.
- **Nemotron** guessed at the API instead of using the reference (methods that do not exist, one output wired to two inputs,
  an expression quoting bug); each fix introduced a new error. With the kit, capable coding models pass; a lightweight one does not.
- **Azure DeepSeek-V4.1-Flash-1017** could not be measured: the deployment rejects any reasoning-effort setting, and at its
  default effort two attempts ended with `no_capacity` (per-request token limit at peak load) after about 3 minutes of reading.
- DeepSeek found one guide gap: the MCP guide did not list the tools' argument names (it guessed `output_folder` for `folder`).
  The guide now lists them.

## MCP v1.1 (r10)

Where an MCP run's time went (r5, from tool timings in the logs): 80-90% in model turns, 8-19% inside MCP tools, most of that
one `ssis_build` of about 9 s. Measured inside `ssis_build`: the first call in a fresh server paid about 13 s of compiler
warm-up; a warm build took 4.5 s, of which SSIS serializing each new package costs about 1.2 s per package even in a warm
process (validation takes 25-70 ms, writing the `.ispac` 40 ms).

| Change | Effect |
|---|---|
| Background warm-up at server start (compiler, references, a tiny generator) | first build 18.1 s -> 4.5 s |
| `ssis_build` with `run_packages`, `parameters`, `dtproj_folder` | build + run every package + `.dtproj` in one call (about 7 s) instead of up to four round trips |
| A warm generator host (tried, removed) | under 0.5 s per build: the per-package serialization cost stays; AppDomain isolation also broke SSIS (stale references after unload) |

| Model (low) | MCP v1.0 (r5) | MCP v1.1 (r10) |
|---|---|---|
| Astra 6.2 | 1.9 min · 8 MCP calls · 0.21M tok | **1.5 min** · 5 MCP calls · 0.20M |
| Sonnet 5.5 | 0.8 min · 5 MCP calls · 0.36M | 0.9 min · 4 MCP calls · 0.50M (one wasted acceptance attempt through Bash) |

Astra used the one-call loop and saved three round trips; Sonnet had not run packages separately in r5, so there was nothing
to save. With the tools at a few seconds per run, the rest is model time.

## Round 13: the Ingest task (2026-12-02)

A second, harder task for the helpers added after kit v3 (`task-ingest/`): an `OrderIngest` project whose `Main` package loads
every `*.csv` of a folder with a Flat File Source (quoted commas, accented names into `nvarchar`, file name as a column), sends
bad rows to an error table with the raw line, moves each file to an archive folder, copies customers through ADO.NET and ODBC
sources and destinations, and runs a child package three times from a For Loop (Execute Package with a parameter binding,
Expression Task total). The acceptance test (29 checks) checks the components used, runs `Main` twice with its own files and
checks tables and folders. Same runner and rules as r12 (`run.ps1 -TaskName Ingest`), 3-minute limit, low effort, the
`examples/Ingest` answer key hidden.

| Model (low) | No kit | Skill | MCP |
|---|---|---|---|
| Sol 6.2 | ❌ stopped at 3 min, nothing built | ✅ 95 s · 0.29M tok | ✅ 95 s · 0.27M |
| Astra 6.2 | ❌ stopped at 3 min, nothing built | ❌ stopped at 3 min before its first build; ✅ retry 155 s · 0.22M | ✅ 115 s · 0.22M |
| Terra 6.1 | ❌ gave up at 131 s: a project with none of the required components (18 failed checks) | ✅ 95 s · 0.27M | ✅ 100 s · 0.29M |
| Sonnet 5.5 | ❌ stopped at 3 min, probes only | ✅ 85 s · 0.86M (see the note on the acceptance test) | ✅ 65 s · 0.39M |
| **Total** | **0/4** | **3/4** (4/4 with the retry) | **4/4** |

Times are the runner's wall clock to the agent's exit; tokens are input tokens (Claude: including cache reads).

- **Without the kit no model got anywhere in 3 minutes**: three had no project yet (reference scripts,
  probes, a 20-line generator), Terra stopped with a skeleton. On the easier CustomerSales task the no-kit runs that passed needed 5-15 minutes.
- **With the kit** the passing runs took 65-155 s, close to the CustomerSales times (r4/r5: 0.8-1.9 min) for a bigger project.
  Astra's skill run read SKILL.md, copied the CustomerSales example unchanged (the 75-line `Build.cs` left behind) and read the
  schemas; its log ends about 28 s in, and the runner stopped it at 180 s without an Ingest build. The log does not show what it
  did in between. The retry passed; no failed build in either.
- **MCP vs skill**: 4/4 vs 3/4. Sonnet used less than half the tokens through the MCP (one `ssis_build` call built the
  project and wrote the `.dtproj`; the acceptance test ran the packages), but part of the gap is its skill run's turns spent
  on the `sqlcmd` accents problem below, so this one pair does not measure the MCP's effect.
- Kit fix found while writing the reference solution: the error for a `wstr` column in a non-Unicode file suggested a
  converted column name that a destination does not map by name; it now shows reading `NameRaw:str(n)` and deriving `Name`.
- **Acceptance test bug (fixed after the round)**: the test read results through `sqlcmd -f 65001`, which garbles accents on
  some calls. Sonnet's skill run built a correct project, but its own test run hit a bad call and failed the accents check, so it
  reported "not passed"; the runner's re-check got a good call and passed it. Both acceptance tests now read results
  as UTF-16 (`sqlcmd -u -o`). Earlier rounds compared no accented text, so their results stand.

### Changes from this round's analysis

Every kit run that built passed on its first build, so the changes target boilerplate. All 8 kit runs hand-wrote the
file-name-from-path expression (in two forms) and the full ODBC Driver 18 connection string: the kit now has
`Ssis.FileName(pathExpr)` and `proj.Odbc(name, server, database)` (newest installed SQL Server ODBC driver). SKILL.md says
`build.ps1` finds the compiler itself (one run read the script and passed `-Csc` needlessly) and warns that `sqlcmd` can
garble accents.

An independent review (Sol 6.2, high) then found that the first `Ssis.FileName` returned "" for a bare name or forward
slashes and failed validation on an empty variable (SSIS evaluates both branches of `? :`), and that `Odbc` fell back to
Driver 18 when none was installed and did not set `Encrypt`. Both are fixed and covered by the regression test. It also
found that `tools/metrics.py` counted any "ALL PASSED" text as an acceptance pass: the Ingest REQUIREMENTS.md quotes it,
so reading the requirements set `first_pass_min` to 0.1-0.3 min in every r13 row, and a run that printed `build.ps1` was
counted as a build failure. The parser now only counts the output of commands that run `acceptance.py` and ignores the
build script's own source; the r13 rows of `results.csv` are recomputed (first passes 0.9-2.2 min). Older rounds'
requirements do not contain the phrase.

## Caveats

- One run per cell: differences of a few tenths of a minute are within run-to-run variation.
- Times are wall-clock from the first to the last log record and include tool execution; runs shared one machine.
- Token counts are not comparable across providers (Claude counts cache reads; Codex reports its own totals).
- `buildfail` is a heuristic (failure text in the output of a build command) and has false positives when an agent prints
  the kit's docs or scripts in the same command (e.g. r4 Sol). `acc` counts outputs that contain ALL PASSED / n FAILED,
  so an agent's partial or repeated runs can be counted (r6 Sonnet: 8 by count, 6 by its own report).
- Codex memories were enabled on the test machine; they may carry knowledge between runs.

## Reproducing

**Unattended:** `benchmarks\run.ps1` sets up the source database, one warehouse and folder per run, a kit snapshot without the
CustomerSales answer key, launches the agents through the `claude` and `codex` CLIs (arms one after another, models in parallel),
stops runs at `-TimeLimit` seconds (default 180), re-checks every result with the acceptance test, and writes
`<round>-results.csv` and `<round>-runs.json` (for `tools/metrics.py`):

    powershell -NoProfile -ExecutionPolicy Bypass -File benchmarks\run.ps1 -Round r12 -Bench C:\bench `
      -Arms skill,mcp -Models codex:gpt-6.2-astra:low,claude:claude-sonnet-5-5:low

By hand:

1. Run `task/setup.sql` (creates `SsisCmp_Source` and two warehouses; copy its last block for more warehouse names).
2. Start agents with a prompt from `prompts/`, changing the folder and database names.
3. Check: `python -I -X utf8 task/acceptance.py --ispac <.ispac> --dtproj <.dtproj> --warehouse <db> --export-folder <folder>`.
4. Metrics: add the runs to `runs.json` (OpenCode runs also need `"provider": "opencode"` and `"model_id"`), then
   `python -I tools/metrics.py --runs runs.json --bench <folder with run folders> --claude-projects <~/.claude/projects/<project>> --exclude <orchestrator session id> > results.csv`
   (`--opencode-db` defaults to `~/.local/share/opencode/opencode.db`).
