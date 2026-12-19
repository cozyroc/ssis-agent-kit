# Benchmarks: building an SSIS project with and without SSIS Agent Kit

Agent runs from 2026-11-20 to 2026-12-12 that shaped the kit, and two held-out tests of it. Each run asked one coding agent to
build (or change) an SSIS project from a written spec, without Visual Studio, until the task's acceptance test passed. Kept for
future analysis: the tasks, the prompts, metrics for every run, each agent's own final report, and the code each agent wrote.

Sortable tables of the current results: [cozyroc.github.io/ssis-agent-kit/benchmark](https://cozyroc.github.io/ssis-agent-kit/benchmark)
(built from `costs-r20-r40.csv`, `opencode-*.csv`, `heldout-*.csv` and `gemini-*.csv` by `site/benchmark.html`).
All tasks are described on [the tasks page](https://cozyroc.github.io/ssis-agent-kit/tasks.html).

## Headline: held-out set 2 (rounds 59-76)

Regions, WideReport and Restart: three tasks not used to develop or tune the kit version they measured. Opus 5.5 and Sonnet 5.5
at low effort, 36 runs in all: 3 tasks × 2 models × 2 arms (with and without the kit) × 3 repeats. Details and the per-task
table: [Rounds 59-76](#rounds-59-76-held-out-set-2-2026-12-07).

- **All 36 runs passed, with and without the kit.** This measures an efficiency gain for two strong models, not a higher
  success rate: on these tasks they did not need the kit to pass. For the smaller Codex models the kit did change the success
  rate (rounds 81-98, below).
- **Time -43%, cost -27%** with the kit (Opus -45% and -33%, Sonnet -38% and -12%). These are **totals**: the sum over all 18
  runs of an arm (kit 1882 s and $8.77, no kit 3280 s and $12.08). The site's held-out table shows the **median** of the three
  runs per model, task and arm instead; the sums of those six medians per arm (kit 631 s and $2.89, no kit 1113 s and $3.94)
  happen to give the same 43% and 27%.
- Per model and task (medians) the kit saved 6-57% of the time and 2-41% of the cost. The smallest gains (Sonnet on Restart:
  6% time, 2% cost) are within the run-to-run spread; the three no-kit Opus runs on Regions took 196, 436 and 536 s.
- **Kit version measured:** the kit files (`SKILL.md`, `ref/`, `lib/`, `scripts/`, `examples/`, `mcp/`) as of commit
  `5e413d2`, unchanged through `a2a6f42`, the commit that recorded these results. The changes in release 1.1.0 after that
  (workflow routing in `SKILL.md` and the MCP guide, `ref/existing.md`, the inspector's `DTSID` line) were not benchmarked.
- Agent memory was not switched off for these runs (see Caveats).

## Earlier results, by category

| Category | Rounds | Runs | Result | Kit version |
|---|---|---|---|---|
| **Held-out set 1** (Dimension, Reconcile, Change): held out when run, then used to change the kit | 47-52 | 12: one per model, task and arm | All passed either way. Kit -36% time, -23% cost in total, but **slower and dearer on Change** (editing an existing project), which the kit did not support then | `v1.0.0` (`b65de66`) |
| **After the set-1 fixes**, not held out: all six tasks with the kit | 53-58 | 12: one per model and task | 12/12 passed; no regression on the development tasks | `5e413d2` |
| **Change after the fix**, not held out | 77-78 | 4: one per model and arm | Kit -25-29% time, -36-45% cost | `5e413d2` |
| **Held-out set 2, Luna 6 and Terra 6.1** | 81-98 | 36: three per model, task and arm | 14/18 passed with the kit, 8/18 without. Luna 6 5/9 against 0/9; Terra 6.1 9/9 against 8/9, with 52% less time and 49% lower cost in total ([details](#rounds-81-98-held-out-set-2-on-luna-6-and-terra-61-2026-12-11)) | `v1.1.0` (`35e86c5`) |
| **Astra 6.3**, all nine tasks + set 2 pass 3 | 99-116, 132-134 | 42: two per task on dev/set 1, three on set 2 | 42/42 passed. Set 2 (3 repeats): -36% time, -27% cost; nine tasks (2 repeats): -46% and -34% ([details](#rounds-99-116-132-134-astra-63-2026-12-12-to-2026-12-14)) | `v1.1.0` (`35e86c5`) / `6ba6fc0` |
| **Held-out set 2, Sol 6.2** | 117-122, 129-131 | 18: three per task and arm | 18/18 passed. Kit -44% time, -30% cost in total: 1175 s and $1.45 against 2103 s and $2.08 ([details](#rounds-117-122-129-131-sol-62-on-held-out-set-2-2026-12-13)) | `3897609` / `a0b38ed` / `9a18771` |
| **Held-out set 2, DeepSeek V4.1 Flash 1017** | 123-128, 135-143 | 15: three per task with kit, two without | 9/9 passed with kit (607 s, $0.056/task) vs 2/6 without (1428 s, $0.123/task; -58% time, -55% cost per task) ([details](#rounds-123-128-135-143-deepseek-v41-flash-1017-on-held-out-set-2-2026-12-13-to-2026-12-14)) | `b85aaac` / `6ba6fc0` / `fba64c5` |
| **Gemini 4 Neon and Hydrogen**, all nine tasks | g121001-g121009, g121121-g121129, g121131-g121139 | 108: three per model, task and arm | 54/54 passed with the kit, 53/54 without. On set 2 (sums of medians) the kit cut time by 11% (Neon) and 38% (Hydrogen) and cost by 23% and 47%; on set 1 time by 54% and 76%, on the development tasks by 71% and 74% ([details](#gemini-4-neon-and-hydrogen-on-all-nine-tasks-2026-12-10-to-2026-12-11)) | `v1.1.0` (`35e86c5`) |
| **Gemini Helium**, held-out set 2 | h121901-h121903, h121911-h121913, h121921-h121923 | 18: three per task and arm | 18/18 passed. With the kit 133 s and $0.24 per task against 134 s and $0.31 without: **no time saved**, 23% lower cost (sums of medians: 3% and 19%) ([details](#gemini-helium-on-held-out-set-2-2026-12-19)) | `v1.1.2` (`2d182e8`) |
| **Development tasks** (CustomerSales, Ingest, Delta): the kit was built on them, so these savings are **overstated** | 20-40 | Kit: 3 per cell (rounds 20-22); no kit, OpenCode, Luna: 1 per cell | Kit 48/48 vs no kit 13/18 for the GPT and Claude models; time -78%, cost -71% where both passed (table below) | earlier versions |

**The development-task result below, read with this in mind:** CustomerSales, Ingest and Delta are the kit's *development*
tasks. Most kit changes were made after a failure on one of them, so the savings below are overstated.

**Main result (current kit, three tasks, low effort, GPT and Claude models):** with the kit 48 of 48 runs passed; without it 13 of 18.
Where both passed, the kit saved **78% of the time (4.6× faster) and 86% of the input tokens**.

| Model (low) | CustomerSales: no kit → kit | Ingest: no kit → kit | Delta: no kit → kit |
|---|---|---|---|
| Astra 6.2 | 236 s · 0.76M → 100 s · 0.21M | 296 s · 0.66M → 105 s · 0.23M | 186 s · 0.46M → 75 s · 0.16M |
| Terra 6.1 | ❌ gave up at 141 s → ✅ 101 s · 0.22M | ❌ gave up at 166 s → ✅ 105 s · 0.31M | 361 s · 1.58M → 110 s · 0.35M |
| Sol 6.2 | 316 s · 1.00M → 100 s · 0.19M | 416 s · 1.81M → 106 s · 0.33M | 231 s · 0.87M → 100 s · 0.29M |
| Sonnet 5.5 | 331 s · 2.16M → 55 s · 0.38M | 852 s · 10.19M → 75 s · 0.31M | 762 s · 3.97M → 50 s · 0.37M |
| Opus 5.5 | 241 s · 0.79M → 55 s · 0.37M | 366 s · 2.25M → 65 s · 0.31M | 226 s · 1.23M → 60 s · 0.47M |
| **Passed** | **4/5 → 15/15** | **4/5 → 15/15** | **5/5 → 15/15** |
| **Both passed: saved** | **time 72% · tokens 76%** | **time 82% · tokens 92%** | **time 78% · tokens 80%** |

Times are the whole run, from the agent's start until it finished with a project that passed the acceptance test (ALL
PASSED): reading the spec, writing and building the project, running the packages, running the acceptance test and
writing its report. Kit: median of 3 runs (rounds 20-22, 2026-12-03); no kit: one run (rounds 23-25, 2026-12-04, and
round 31 for the Codex models' Delta, 2026-12-06). Tokens are input tokens (Claude: including cache reads).
Every pass was re-checked independently with the same acceptance test. Details below.

## Folder

| Path | Content |
|---|---|
| `task/REQUIREMENTS-r2.md`, `task/acceptance.py`, `task/setup.sql` | The CustomerSales task (every round but 13), its acceptance test (33 checks) and the database fixture. `REQUIREMENTS-r1.md`: the earlier spec of round 1. |
| `task-ingest/` | The Ingest task of round 13: `REQUIREMENTS.md`, `acceptance.py` (29 checks, runs `Main` twice), `setup.sql` (one warehouse). |
| `task-delta/` | The Delta task (20 checks). |
| `task-dimension/`, `task-reconcile/`, `task-change/` | The held-out tasks (19, 18 and 20 checks). `task-reconcile/samples/` has sample input files; `task-change/start/` is the existing project the agent changes. |
| `solutions/` | Reference solutions of every task (never shown to agents). `Change/Start.cs` builds `task-change/start`; `Change/Build.cs` changes it in place. |
| `prompts/` | The prompt of each round and arm (`r4-kit.txt`, `r5-mcp.txt`, `r6-plain.txt`, ...). Only folder, database and model differ between runs. |
| `runs.json` | Every run folder with round, arm, model and reasoning effort. |
| `results.csv` | Metrics per run (from `tools/metrics.py`, see below). Round 3 Luna Low has two rows: the run and its retry. |
| `nokit-r23-r40.csv`, `opencode-r26-r30.csv`, `luna-r35-r37.csv` | The no-kit runs of rounds 23-25, 31 and 38-40, the OpenCode Go kit runs of rounds 26-30 and the Luna 6 low kit runs of rounds 35-37. |
| `heldout-r47-r52.csv` | The held-out runs of rounds 47-52 (Opus 5.5 and Sonnet 5.5, with and without the kit), same columns as `costs-r20-r40.csv`. |
| `regress-r53-r58.csv` | Rounds 53-58: every task of the development set and held-out set 1 again with the kit after the set-1 kit changes (Opus 5.5 and Sonnet 5.5). |
| `task-regions`, `task-widereport`, `task-restart` | Held-out set 2, written after set 1 and not used to change the kit. |
| `heldout-change-r77-r78.csv` | Change again after the kit gained in-place editing (rounds 77-78, one run per model and arm). |
| `heldout-r59-r76.csv` | The held-out set 2 runs of rounds 59-76 (Opus 5.5 and Sonnet 5.5, three runs per task and arm). |
| `heldout-r81-r98.csv` | The held-out set 2 runs of rounds 81-98 (Luna 6 and Terra 6.1, three runs per task and arm). |
| `astra63-r99-r107.csv` | Astra 6.3 on all nine tasks, rounds 99-107 (first run per task and arm). |
| `astra63-r108-r116.csv` | Astra 6.3 on all nine tasks again, rounds 108-116 (second run, arm order reversed). |
| `heldout-r117-r122.csv`, `heldout-r129-r131.csv` | Sol 6.2 on held-out set 2, rounds 117-122 and 129-131 (three runs per task and arm). |
| `heldout-r132-r134.csv` | Astra 6.3 on held-out set 2, rounds 132-134 (third repeat per task and arm). |
| `heldout-r123-r128.csv`, `heldout-r135-r137.csv`, `heldout-r138-r143.csv` | DeepSeek V4.1 Flash 1017 through OpenCode Go on held-out set 2: three kit runs per task (`r123-r128`, `r135-r137`) and two no-kit runs per task (`r138-r143`). |
| `set2-chart-light.svg`, `set2-chart-dark.svg` | Held-out set 2 (with kit) time-vs-cost scatter diagrams embedded in the main README. |
| `gemini-g121001-g121139.csv` | Gemini 4 Neon and Hydrogen on all nine tasks, three repeats (108 runs): arm, task, round, repeat, seconds, input, cached and output tokens, model calls (`steps`), cost at Google list prices, acceptance runs counted from the transcript and as the agent reported. |
| `gemini-20261210/` | Repeat 1 of those runs: protocol, one result file per run (independent verification, timing, tokens, cost, audit note), the kit and no-kit prompts, and the scripts that recorded them (`record.py`, `tokens.py`, `aggregate.py`). |
| `gemini-20261211/` | Repeats 2 and 3: protocol, one result file per run, the voided launches (`VOID.md`) and run notes (`notes.md`), and the scripts that prepared, re-checked and recorded them (`prep.py`, `reset.py`, `verify.py`, `record.py`, `tokens.py`) and built the CSV from all three repeats (`aggregate.py`). |
| `gemini-helium-h121901-h121923.csv` | Gemini Helium on held-out set 2, three repeats (18 runs), in the columns of the Neon/Hydrogen file. |
| `gemini-helium-20261219/` | Those runs: the kit and no-kit prompts, T3 Code's request and completion times (`harness-times.tsv`), run notes (`notes.md`) and the scripts that re-checked and collected them (`verify.py`, `collect.py`). |
| `opencode-nokit-r41-r43.csv` | Qwen4 Max and Kimi K3.1 Pro without the kit (rounds 41-43; round 43 hit the OpenCode Go usage limit and does not count). |
| `costs-r20-r40.csv` | Every run in the main README's table (kit rounds 20-22 and 35-37, no-kit rounds 23-25, 31 and 38-40) with cached and output tokens and its cost at API list prices. |
| `split-r16-r17.csv` | The skill-split measurement (rounds 16-17): 60 skill-arm runs, both tasks, seconds, input tokens and steps. |
| `reports/` | One file per run: settings, the prompt, and the agent's final report in its own words (unverified claims). `review-r5-mcp-sol-high.md`: the code review of the MCP server. |
| `runs/<run>/` | Source files the agent wrote (Build.cs, scripts), without build output. |
| `tools/metrics.py` | Recomputes `results.csv` from Codex rollouts and Claude Code transcripts (the logs are not in the repo): times (in minutes), steps, tokens, cached tokens and cost (prices in its `PRICES` table). |

Local paths in copied files are rewritten to placeholders: `<bench>` is the benchmark folder, `<kit>` the kit's folder,
`<repos>` the folder that holds both.

## Setup

- Windows 11 with a non-English locale (decimal commas, which matters for CSV output), SQL Server 2025 + SSIS 17 on localhost.
- Each run: an empty working folder, its own empty warehouse database from `task/setup.sql`, read-only `SsisCmp_Source`.
- Each agent started fresh, with no conversation history (agent memory: see Caveats), through its own harness (OpenAI models through Codex, Anthropic models
  through Claude Code, other models through OpenCode with an OpenCode Go subscription). Runs of a round started in parallel.
- Arms:
  - **none** - no kit; "choose any approach with what is installed" (hand-written XML, the SSIS object model from C#/PowerShell, ...).
  - **skill** - prompt points to a kit snapshot folder; the agent reads SKILL.md and uses its scripts.
  - **mcp** - prompt names the kit's MCP server (then named `ssis-kit`)'s tools; the skill was hidden (junctions moved away) for these runs.
- The CustomerSales example (an answer key for this task) was hidden in every kit run from round 3 on: removed from the kit snapshot,
  or `--hide-example CustomerSales` on the MCP server. From round 20 on the examples are not task solutions (see rounds 19-22).
- Rules in every prompt: no Visual Studio, no schema changes, no SSISDB deployment, no installs; done = acceptance ALL PASSED + a .dtproj.

## Findings

- **The kit is what makes the difference, not reasoning effort.** Without it, agents hit the same traps again and again:
  pipeline COM calls failing from PowerShell, Aggregate output types (`DT_UI8` for counts), Lookup/Derived Column error
  dispositions, project connections not resolving, and the test machine's locale writing decimal commas into the CSV. With the kit, low effort was enough for all five models.
- **Minimal effort per model:** with the kit, low for Astra, Terra, Sol, Sonnet and Haiku; Luna 6 needed high
  with kit v1 (low and medium stopped early claiming they were blocked), but low passed every task with the current kit (rounds 35-37). Without the kit, low works for Astra/Sol/Sonnet (slowly) but not for Terra, Luna or Haiku.
- **Skill vs MCP:** same pass rate and, with the current kit (r15), about the same cost: the MCP took 2% more time and 3% fewer
  tokens. With the first MCP version (r4 vs r5) it took 12% more time and 22% more tokens; the one-call build, run and `.dtproj`
  (r10) closed the gap. Since r4 the skill arm got slower (410 -> 465 s) and costlier (1.47M -> 1.88M tokens, mostly Haiku
  and Astra); in the meantime SKILL.md grew from 24 KB to 31 KB with the newer components, and every skill run read all of it.
  Splitting it into a 9.6 KB core and `ref/` modules then cut the skill arm's tokens by 15-29% (rounds 16-17, below).
  The MCP removes shell quoting and script-location problems and works in clients without skills.
- **Fixed-pattern generators are not a shortcut.** [SSIS Copilot Toolkit](https://github.com/samueltauil/ssis-copilot-toolkit)
  generates four package patterns (staging, Type 1 and Type 2 dimensions, facts) from metadata. On CustomerSales, which needs
  more than those patterns, the agent first wrote about 540 lines extending the generator and took 1450 s and 234k tokens,
  against 980 s and 114k with no toolkit and 115 s with this kit (Opus 5.5, rounds 1-2).
- **Kit v1 -> v2 (r3 -> r4):** time -36%, tokens -53%, steps -43%, no more reads of `SsisKit.cs`, no build failures.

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
| Astra 6.2 | 115 s · 8 MCP calls · 0.21M tok | **90 s** · 5 MCP calls · 0.20M |
| Sonnet 5.5 | 50 s · 5 MCP calls · 0.36M | 50 s · 4 MCP calls · 0.50M (one wasted acceptance attempt through Bash) |

Astra used the one-call loop and saved three round trips; Sonnet had not run packages separately in r5, so there was nothing
to save. With the tools at a few seconds per run, the rest is model time.

## Round 13: the Ingest task (2026-12-02)

A second, harder task for the helpers added after kit v3: [Ingest](https://cozyroc.github.io/ssis-agent-kit/tasks.html#ingest)
(`task-ingest/`, 29 checks). Unattended runner (`run.ps1 -TaskName Ingest`), 180 s limit per run, low effort, the
`examples/Ingest` answer key hidden.

| Model (low) | No kit | Skill | MCP |
|---|---|---|---|
| Sol 6.2 | ❌ stopped at 180 s, nothing built | ✅ 95 s · 0.29M tok | ✅ 95 s · 0.27M |
| Astra 6.2 | ❌ stopped at 180 s, nothing built | ❌ stopped at 180 s before its first build; ✅ retry 155 s · 0.22M | ✅ 115 s · 0.22M |
| Terra 6.1 | ❌ gave up at 131 s: a project with none of the required components (18 failed checks) | ✅ 95 s · 0.27M | ✅ 100 s · 0.29M |
| Sonnet 5.5 | ❌ stopped at 180 s, probes only | ✅ 85 s · 0.86M (see the note on the acceptance test) | ✅ 65 s · 0.39M |
| **Total** | **0/4** | **3/4** (4/4 with the retry) | **4/4** |

Times are the runner's wall clock from start to the agent's exit, including the agent's own acceptance run (the runner
then re-checks every result); tokens are input tokens (Claude: including cache reads).

- **Without the kit no model got anywhere in 180 s**: three had no project yet (reference scripts,
  probes, a 20-line generator), Terra stopped with a skeleton. On the easier CustomerSales task the no-kit runs that passed needed 325-800 s.
- **With the kit** the passing runs took 65-155 s, close to the CustomerSales times (60-120 s) for a bigger project.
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
so reading the requirements set `first_pass_min` to 6-17 s in every r13 row, and a run that printed `build.ps1` was
counted as a build failure. The parser now only counts the output of commands that run `acceptance.py` and ignores the
build script's own source; the r13 rows of `results.csv` are recomputed (first passes 55-130 s). Older rounds'
requirements do not contain the phrase.

## Rounds 16-17: splitting the skill (2026-12-03)

Each agent turn re-sends the whole context, so every byte of SKILL.md is paid once per turn (Claude about 14K tokens per
turn for the 31.8 KB file, Codex about 8K). Round 16 measured the 31.8 KB SKILL.md; then the skill was split into a 9.6 KB core
(workflow, the common components' API, the rules that break builds and runs, and a list of modules) and six `ref/` modules
that an agent reads only when its task needs them, in the same turn as the schemas: `dataflow`, `file-sources`, `control-flow`,
`connections`, `transforms`, `troubleshooting` (2-6 KB each). Round 17 measured the split. Both rounds also had the two
changes made just before: give the build command 15-30 s instead of polling it, and do not read `README.md` or the library source.
Skill arm only, both tasks, 5 models at low effort, 3 runs per cell (60 runs, `split-r16-r17.csv`); the five models of a
round ran in parallel. Medians per model; totals over all 15 runs of a task.

| Model (low) | CustomerSales r16 | CustomerSales r17 | Ingest r16 | Ingest r17 |
|---|---|---|---|---|
| Astra 6.2 | 127 s · 0.23M · 6 steps | 111 s · 0.17M · 5 | 126 s · 0.30M · 8 | 126 s · 0.18M · 5 |
| Terra 6.1 | 100 s · 0.25M · 7 | 101 s · 0.21M · 6 | 116 s · 0.37M · 10 | 101 s · 0.27M · 8 |
| Sol 6.2 | 105 s · 0.33M · 8 | 96 s · 0.19M · 5 | 111 s · 0.41M · 10 | 101 s · 0.25M · 7 |
| Sonnet 5.5 | 65 s · 0.35M · 7 | 75 s · 0.31M · 7 | 70 s · 0.34M · 6 | 60 s · 0.31M · 7 |
| Haiku 5.5 | 121 s · 0.54M · 9 | 115 s · 0.61M · 12 | 140 s · 0.74M · 12 | 115 s · 0.53M · 15 |
| **Total (15 runs)** | **15/15** · 1637 s · 5.33M | **15/15** · 1496 s · 4.55M | **15/15** · 1633 s · 6.33M | **15/15** · 1501 s · 4.49M |

- **Tokens -15% (CustomerSales) and -29% (Ingest), time -9% and -8%, no failures.** The GPT models gained most (Sol
  0.33M -> 0.19M and 0.41M -> 0.25M) and also needed fewer steps; Sonnet changed little; Haiku took more steps.
- **The agents read what they needed.** Every CustomerSales run read only `dataflow` (Terra, Haiku and some Sol runs also
  `troubleshooting`, which they did not need); Ingest runs read `file-sources`, `control-flow` and `connections`, most also
  `dataflow`, some everything.
- Ingest gained more than CustomerSales although it reads more modules, mostly through fewer steps (the GPT models'
  medians went from 8-10 to 5-8).

## Rounds 19-22: removing what the skill knew about the tasks (2026-12-03)

A review (Sol 6.2 High, plus a third task the kit had never seen) found the skill partly tailored to the benchmark tasks: the
example to copy *was* the CustomerSales solution, the Ingest solution was shipped as an example (hidden only during its own
runs), and the docs used the tasks' parameter and table names (`LoadDate`, `ExportFolder`, `ImportFolder`, `ArchiveFolder`,
`etl.PackageRun`, `dbo.OrderErrors`, `stg.Customer`) and numbers taken from the fixture (an average of 548.1923, a total of
22360.2). The code was general; the teaching material was not. Changes:

- **New examples on their own data** (`examples/setup.sql`, a small retail chain): `Starter` (the one to copy), `Extras`,
  `Files`, `Incremental`. The task solutions moved to `benchmarks/solutions` and are never copied into a kit snapshot.
- **Neutral names and values** in `SKILL.md`, `ref/`, the script help, the library comments and the MCP descriptions.
- **The gaps the review ranked first:** Execute SQL result and parameter bindings (`ResultTo`, `ResultSetTo`, `SqlParams`),
  conditional, failure and completion precedence (`When`, `OnFailure`, `OnCompletion`), a `ref/incremental.md` module
  (watermark, staging + MERGE, advance), `inspect.py` printing bindings and constraint conditions, multi-line SQL errors kept whole.

The third task, **[Delta](https://cozyroc.github.io/ssis-agent-kit/tasks.html#delta)** (`task-delta`), needed reflection on the Execute SQL Task before the change. After it, the kit teaches exactly what
Delta tests, so Delta is no longer an unseen task: its gain mostly measures the new helpers. CustomerSales and Ingest measure
whether removing the leaked material cost anything.

Skill arm, 5 models at low effort, 3 runs per cell. **Before** = the kit at `b0fd2d9` (r17 for CustomerSales/Ingest, r19 for
Opus 5.5 and for Delta); **after** = r20, with the runs that hit the providers' usage limits (they ended in 5-50 s without
work) re-run as r21 (Claude) and r22 (Codex). Delta ran with a 300 s limit, the others 180 s. Haiku 5.5 is no longer
benchmarked; Opus 5.5 replaces it. Per-run data: `leakage-r17-r22.csv`. Medians: seconds · tokens · steps.

| Model (low) | CustomerSales before | after | Ingest before | after | Delta before | after |
|---|---|---|---|---|---|---|
| Astra 6.2 | 111 s · 0.17M · 5 | 100 s · 0.21M · 6 | 126 s · 0.18M · 5 | 105 s · 0.23M · 6 | 126 s · 0.25M · 7 | 75 s · 0.16M · 4 |
| Terra 6.1 | 101 s · 0.21M · 6 | 101 s · 0.22M · 6 | 101 s · 0.27M · 8 | 105 s · 0.31M · 9 | 156 s · 0.52M · 14 | 110 s · 0.35M · 10 |
| Sol 6.2 | 96 s · 0.19M · 5 | 100 s · 0.19M · 5 | 101 s · 0.25M · 7 | 106 s · 0.33M · 8 | 171 s · 0.44M · 11 | 100 s · 0.29M · 7 |
| Sonnet 5.5 | 75 s · 0.31M · 7 | 55 s · 0.38M · 8 | 60 s · 0.31M · 7 | 75 s · 0.31M · 6 | 130 s · 1.00M · 22 | 50 s · 0.37M · 9 |
| Opus 5.5 | 60 s · 0.36M · 6 | 55 s · 0.37M · 6 | 70 s · 0.31M · 5 | 65 s · 0.31M · 5 | 105 s · 0.64M · 11 | 60 s · 0.47M · 8 |
| **Total (15 runs)** | **15/15** · 1326 s · 3.91M | **15/15** · 1245 s · 4.03M | **15/15** · 1386 s · 3.86M | **15/15** · 1404 s · 4.42M | **15/15** · 2062 s · 9.11M | **15/15** · 1225 s · 5.24M |

- **No pass lost without the answer keys:** 45/45 after, as before. CustomerSales time -6%, tokens +3%; Ingest time +1%,
  tokens +15% (the GPT models read a little more: the examples are no longer the solution, so there is more to adapt).
- **Delta: time -41%, tokens -42%, steps down for every model** (Sonnet 22 -> 9). All 15 programs used `ResultTo`,
  `SqlParams`, `When` and `OnFailure`; none needed reflection (before, every run did).
- No CustomerSales or Ingest program carried over names or data from the demo examples.
- Not scored by the runner at first: one before-run (r19c2, Opus) saved its `.ispac` under `bin\`, which the runner skipped;
  scored by hand it passed every check, and the runner now falls back to `bin\` when there is no other `.ispac`.

## Rounds 23-25 and 31: the same tasks without the kit (2026-12-04 and 2026-12-06)

The no-kit arm ("choose any approach with what is installed", no MCP server, the installed skill moved aside) for the five
current models on all three tasks, one run each, 900 s limit (none needed it). Compared with the kit runs of rounds 20-22
(median of 3, 180 s limit, 300 s for Delta). The Codex models' Delta runs of round 25 hit the Codex usage limit after
about 150 s and were rerun as round 31. Luna 6 was added as rounds 38-40 (see below). Per-run data: `nokit-r23-r40.csv`. Seconds · input tokens · steps.

| Model (low) | CustomerSales | Ingest | Delta |
|---|---|---|---|
| Astra 6.2 | ✅ 236 s · 0.76M · 22 | ✅ 296 s · 0.66M · 18 | ✅ 186 s · 0.46M · 14 (r31) |
| Terra 6.1 | ❌ 141 s · 0.51M · 16: gave up, 18 of 33 checks failed | ❌ 166 s · 0.64M · 19: gave up, none of the required components | ✅ 361 s · 1.58M · 39 (r31) |
| Sol 6.2 | ✅ 316 s · 1.00M · 21 | ✅ 416 s · 1.81M · 35 | ✅ 231 s · 0.87M · 21 (r31) |
| Sonnet 5.5 | ✅ 331 s · 2.16M · 30 | ✅ 852 s · 10.19M · 92 | ✅ 762 s · 3.97M · 49 |
| Opus 5.5 | ✅ 241 s · 0.79M · 12 | ✅ 366 s · 2.25M · 31 | ✅ 226 s · 1.23M · 20 |

- **Pass rate: 13 of 15, against 45 of 45 with the kit.** Terra gave up on CustomerSales and Ingest (as in round 6),
  but passed Delta.
- **Where both passed** (13 pairs), the no-kit runs took 4820 s and 27.7M tokens, the kit runs 1056 s and 3.97M:
  **78% less time and 86% fewer tokens with the kit**, from 53% (Opus CustomerSales tokens) to 97% (Sonnet Ingest tokens).
  Per task: 72% of the time on CustomerSales, 82% on Ingest, 78% on Delta. The Claude models gained most (73-93% of the
  time); the GPT models 57-75%.
- These models do better without the kit than those of round 6 (3 of 5 passed CustomerSales, in 325-800 s), but every
  passing no-kit run still took 2.3-15× the time of the same model with the kit, and 12-92 steps against medians of 4-10.

## Rounds 26-30: other models through OpenCode (2026-12-04 and 2026-12-05)

The skill arm for five models outside the GPT and Claude families, run through OpenCode (`opencode run --pure`, OpenCode Go
subscription, each model's default effort, the ssis-agent-kit MCP server switched off), one run per task, 600 s limit.
Gemini 4 Argon and GLM 5.4 were chosen by request; Kimi K3.1 Pro, Qwen4 Max and Grok 4.7 as the strongest remaining coding
models on the plan (DeepSeek V4 Pro was blocked by the account's EU/US hosting setting). Per-run data: `opencode-r26-r30.csv`.
Seconds · input tokens (including cache reads) · steps · builds · cost at OpenCode's prices.

| Model | CustomerSales (r26) | Ingest (r27, r29) | Delta (r30) |
|---|---|---|---|
| Gemini 4 Argon | ✅ 198 s · 0.23M · 7 · 1 · $0.41 | ✅ 112 s · 0.20M · 6 · 1 · $0.32 | ✅ 132 s · 0.22M · 7 · 1 · $0.38 |
| Kimi K3.1 Pro | ✅ 127 s · 0.41M · 12 · 1 · $0.25 | ✅ 127 s · 0.49M · 16 · 1 · $0.24 | ✅ 152 s · 0.53M · 15 · 1 · $0.29 |
| Qwen4 Max | ✅ 217 s · 0.64M · 15 · 1 · $0.21 | ✅ 181 s · 0.46M · 12 · 1 · $0.17 | ✅ 226 s · 0.59M · 15 · 3 · $0.21 |
| Grok 4.7 | ✅ 301 s · 0.52M · 12 · 1 · $0.50 | ✅ 236 s · 0.45M · 12 · 1 · $0.43 | ✅ 220 s · 0.45M · 12 · 1 · $0.46 |
| GLM 5.4 | ✅ 523 s · 1.41M · 25 · 4 · $0.61 | ✅ 272 s · 0.45M · 12 · 2 · $0.24 | ✅ 262 s · 0.71M · 16 · 4 · $0.34 |
| **Total** | **5/5** · 1366 s · $1.98 | **5/5** · 928 s · $1.40 | **5/5** · 992 s · $1.67 |

- **15 of 15 passed**, 11 of them on the first build: the kit's workflow carries over to models it was not tuned on.
- **Slower than the GPT and Claude models with the kit**: 3286 s for the 15 runs against 1262 s for the medians of the
  five models of rounds 20-22, from about the same (Gemini on Ingest, 112 s) to about 10× (GLM on CustomerSales).
  Gemini 4 Argon and Kimi K3.1 Pro were the fastest; GLM 5.4 needed the most steps and builds.
- **Cost per run** $0.17-0.61, $5.04 for all 15; Claude Code reported $0.17-0.30 per kit run for Sonnet 5.5 and $0.36-0.46 for
  Opus 5.5 on the same tasks. The OpenCode Go plan is a flat fee with a 5-hour usage cap; that cap stopped Ingest for GLM, Qwen and
  Grok in round 27 after about 140-180 s (no output, no error). They were rerun in round 29; Grok's round-27 project already passed.

## Rounds 35-40: Luna 6 with and without the kit (2026-12-06 and 2026-12-07)

Luna 6 (`gpt-6-luna`, Codex) had stopped early at low effort with kit v1 (round 3). With the current kit, the skill arm at
low effort, one run per task, 600 s limit, it passed all three. Per-run data: `luna-r35-r37.csv`. Seconds · input tokens · steps.

| Task | Luna 6 low | Astra, Terra, Sol low (median, rounds 20-22) |
|---|---|---|
| CustomerSales (r35) | ✅ 190 s · 0.68M · 17 | 100-101 s · 0.19-0.22M |
| Ingest (r36) | ✅ 160 s · 0.72M · 18 | 105-106 s · 0.23-0.33M |
| Delta (r37) | ✅ 175 s · 0.66M · 16 | 75-110 s · 0.16-0.35M |

- Each run passed its first acceptance run, after one or two failed builds.
- Against Astra, Terra and Sol: about 1.5-2.3× the time and 2-4× the input tokens, and 16-18 steps against medians of 4-10.
- Extra-high effort (rounds 32-34, not in the CSV) also passed all three but was much slower: 291-326 s per task, with
  0.45-0.57M input tokens. Low is the better setting.

**Without the kit** (rounds 38-40, low effort, 900 s limit like rounds 23-25), Luna 6 failed all three, without producing a
project: on CustomerSales it gave up after 837 s and 144 steps (pipeline component calls failing), on Ingest it was stopped
at 900 s after 144 steps, on Delta it gave up after 331 s and 48 steps with the Data Flow unfinished. It read 8.8M, 7.3M
and 2.0M input tokens, against 0.66-0.72M for the passing kit runs.

## Rounds 41-43: OpenCode models without the kit (2026-12-07)

Qwen4 Max and Kimi K3.1 Pro, default effort, 15-minute limit. On CustomerSales and Ingest both worked the whole 15 minutes
(59-89 steps, 5-7M input tokens, $0.91-2.09 per run) and ended without a project. With the kit both had passed all three tasks
(rounds 26-30). Round 43 (Delta) does not count: OpenCode Go stopped answering after the first step (usage limit). Gemini 4 Argon
was queued but got no answer either and was stopped; it has not run without the kit.

## Rounds 47-52: held-out tasks (2026-12-07)

Three tasks written after the kit was frozen and not used to change it before these runs (they were afterwards, see rounds 53-58): **Dimension** (SCD history built for SQL Server 2019),
**Reconcile** (a semicolon/decimal-comma statement against the ledger, Unpivot, an OnError event handler) and **Change** (editing an
existing two-package project given only as `.dtproj`/`.dtsx`, keeping package IDs and names). Each has a reference solution in
`solutions/` that passes its test. Opus 5.5 and Sonnet 5.5 at low effort, one run per cell, 15-minute limit for both arms.

| Task | Model | With the kit | Without the kit |
|---|---|---|---|
| Dimension | Opus 5.5 | 50 s · $0.35 | 135 s · $0.66 |
| | Sonnet 5.5 | 50 s · $0.23 | 75 s · $0.25 |
| Reconcile | Opus 5.5 | 85 s · $0.54 | 236 s · $1.08 |
| | Sonnet 5.5 | 90 s · $0.33 | 145 s · $0.40 |
| Change | Opus 5.5 | 110 s · $0.67 | 100 s · $0.69 |
| | Sonnet 5.5 | 110 s · $0.61 | 85 s · $0.46 |
| **Total** | | **495 s · $2.73** | **776 s · $3.54** |

- **All 12 runs passed.** For these two models the kit is a speed and cost aid on new tasks, not what makes them pass: 36% less
  time and 23% lower cost in total, against 78% and 71% on the development tasks.
- **Change was slower with the kit.** The kit teaches "regenerate from `Build.cs`", which fits new projects; to keep package IDs
  the kit agents had to load and edit the existing packages, and both hit failed builds on the way (Opus first tried to set the ID of
  a new package, which is read-only). The agents without the kit edited the files directly.
- Writing the reference solutions found gaps any project can hit: no helper or recipe for the Unpivot component (its value
  column takes the type of the mapped inputs, pass-through columns need their own output column, empty cells arrive as NULL)
  or for event handlers; a package loaded from a file must have its runtime connections re-bound before its metadata can be
  refreshed; flat files with decimal commas and `dd.MM.yyyy` dates; Merge Join inputs sorted by SQL Server's `ORDER BY` are not
  in the order SSIS expects.
- The transcripts show no agent read anything outside its folder, the task copy and (with the kit) the kit snapshot.
  The round queue started 11 minutes early, next to OpenCode round 43; the installed kit skill was moved aside whenever a
  Claude session started.

## Rounds 53-58: regression check after the set-1 kit changes (2026-12-07)

After the kit gained `SsisProject.Open`, `Unpivot`, `OnEvent`, flat-file `localeId` and the Merge Join checks (all from gaps that
held-out set 1 exposed), Opus 5.5 and Sonnet 5.5 (low effort, one run each) ran all six tasks again with the kit.

| Tasks | Before | After |
|---|---|---|
| Development (CustomerSales, Ingest, Delta) | 36/36 passed (r20-r21, 3 runs each); Opus about $0.36-0.46 and Sonnet $0.17-0.30 a run | 6/6 passed; Opus $0.36-0.45, Sonnet $0.20-0.27 |
| Set 1 (Dimension, Reconcile, Change) | 6/6 passed (r47, r49, r51): 495 s, $2.73 in all | 6/6 passed: 335 s, $2.08 in all |

- No regression on the development tasks: pass rate, time and cost are within the earlier spread.
- Set 1 got cheaper, mostly on Change (Opus $0.67 -> $0.37, Sonnet $0.61 -> $0.35) where Sonnet read the new `ref/existing.md`.
  **This is not a held-out result any more**: the kit was changed because of these tasks. Held-out set 2 is the next fair test.
- The agents read only their run folder, the task and the kit snapshot (checked in the transcripts).

## Rounds 77-78: Change after the fix (2026-12-07)

On held-out set 1 the kit was slower and dearer than no kit on Change (r51 vs r52): it had no support for editing an existing
project, and its instructions said to regenerate, so the agents built their own packers and patched files by hand. After
`SsisProject.Open` and `ref/existing.md` were added, Change ran again, one run per model and arm (not a held-out result any more):

| Model | Kit | No kit | Time saved | Cost saved |
|---|---|---|---|---|
| Opus 5.5 | 60 s, $0.41 | 80 s, $0.64 | 25% | 36% |
| Sonnet 5.5 | 60 s, $0.25 | 85 s, $0.46 | 29% | 45% |

A second pair (r79-r80) that ran before the series was cut to one run each pointed the same way (kit 65 s / $0.43 and
55 s / $0.24, no kit 115 s / $0.78 and 70 s / $0.42); it is not in the CSV.

## Rounds 59-76: held-out set 2 (2026-12-07)

Three tasks written after set 1 and kept unrun until the kit changes from set 1 were done; nothing learned while writing them
went into the kit (`leakcheck.py` passes, and the kit has no helper for their Pivot, cache files, Foreach ADO loop or checkpoints).
Opus 5.5 and Sonnet 5.5, low effort, three runs per task and arm, kit and no-kit rounds alternating.

- **Regions** (SQL Server 2019): a Cache Transform writes a product cache file, a Foreach ADO loop runs a child package per
  active region, the child's Lookup reads the cache file.
- **WideReport** (2025): Aggregate and Pivot into a table and a byte-exact fixed-width file.
- **Restart** (2025): checkpoints, an Execute Process Task, a step that fails on a switch; the rerun continues from it.

| Task | Kit: passed, time, cost | No kit: passed, time, cost | Time saved | Cost saved |
|---|---|---|---|---|
| Regions | 6/6, 822 s, $4.09 | 6/6, 1776 s, $6.29 | 54% | 35% |
| WideReport | 6/6, 590 s, $2.65 | 6/6, 882 s, $3.33 | 33% | 20% |
| Restart | 6/6, 470 s, $2.03 | 6/6, 622 s, $2.46 | 24% | 17% |
| **All** | **18/18, 1882 s, $8.77** | **18/18, 3280 s, $12.08** | **43%** | **27%** |

- Opus saved 45% of the time and 33% of the cost; Sonnet 38% and 12%.
- Every run passed either way: on these tasks the strong models do not need the kit to succeed, it makes them faster and cheaper.
  Luna 6 and Terra 6.1 ran set 2 later ([rounds 81-98](#rounds-81-98-held-out-set-2-on-luna-6-and-terra-61-2026-12-11)).
- The first attempt at rounds 60-76 hit the Claude usage limit and failed after one turn; those attempts were discarded and the
  rounds rerun. The cost figures use each run's last transcript.
- **Integrity:** no agent read anything outside its run folder, the task copy and the kit snapshot. Two no-kit agents listed the
  server's databases and saw the names of the reference databases used to check the reference solutions, but queried none of
  them; those databases are now dropped.

## Rounds 81-98: held-out set 2 on Luna 6 and Terra 6.1 (2026-12-11)

The same three set 2 tasks for the two cheapest Codex models: Luna 6 and Terra 6.1 at low effort through the Codex CLI
(0.177.1), memory off, three runs per model, task and arm, kit and no-kit rounds alternating (r81-r86 Regions, r87-r92
WideReport, r93-r98 Restart; both models in parallel in each round). The kit snapshot was release 1.1.0 (`35e86c5`; the kit
files are unchanged since). Both arms had a 30-minute limit. Data: `heldout-r81-r98.csv`.

| Model, task | Kit: passed, time, cost | No kit: passed, time, cost | Time saved | Cost saved |
|---|---|---|---|---|
| Terra 6.1, Regions | 3/3, 672 s, $0.41 | 2/3, 1438 s, $0.89 | 53% | 54% |
| Terra 6.1, WideReport | 3/3, 350 s, $0.18 | 3/3, 656 s, $0.33 | 47% | 45% |
| Terra 6.1, Restart | 3/3, 225 s, $0.14 | 3/3, 530 s, $0.21 | 58% | 33% |
| **Terra 6.1, all** | **9/9, 1247 s, $0.74** | **8/9, 2624 s, $1.43** | **52%** | **49%** |
| Luna 6, Regions | 0/3, 1353 s, $0.16 | 0/3, 917 s, $0.08 | – | – |
| Luna 6, WideReport | 3/3, 2005 s, $0.25 | 0/3, 3640 s, $0.37 | – | – |
| Luna 6, Restart | 2/3, 1058 s, $0.12 | 0/3, 2039 s, $0.23 | – | – |
| **Luna 6, all** | **5/9, 4416 s, $0.52** | **0/9, 6596 s, $0.68** | – | – |

Times and costs are totals over the three runs, failed runs included (a failed run still spent its time and money).

- **Here the kit changes the success rate.** Luna 6 passed no set 2 run without the kit and 5 of 9 with it; Terra 6.1 failed
  one no-kit Regions run (it gave up after 150 s with a skeleton project) and none with the kit.
- **Regions defeated Luna either way.** With the kit it never produced a project: its Cache Transform failed validation
  (0xC02090F0) in all three runs, and the kit has no Cache Transform helper. Without the kit it gave up or left an incomplete
  project. One Luna kit run on Restart failed a single check (a checkpoint file was left behind after the rerun).
- **Terra saved about half the time and cost.** The sums of per-task medians give 58% and 53% (kit 411 s and $0.25, no kit
  972 s and $0.53); the totals above include the failed no-kit run.
- Luna without the kit used its whole 30 minutes on two WideReport runs (Pivot); a third gave up after 40 s.
- **r92 runner failure:** the runner process died while stopping Luna's r92 no-kit run at the 30-minute limit, before it
  wrote its status file. Terra's r92 run had finished (241 s, from its log times). The status file was written by hand
  (Luna `timeout` at 1800 s, Terra `finished` at 241 s) and `run.ps1 -Step verify` re-ran both acceptance tests: Luna 7
  checks failed, Terra ALL PASSED. No run was repeated.
- **Integrity:** one run (r86 Luna, no kit, failed) listed `C:\bench` and searched it for packages, so it saw other runs'
  folder and file names; it opened no file outside its run folder and task copy. `tools/metrics.py` now matches a Codex log
  to a run by the log's working folder first, because that listing put the other runs' tags in its log.

## Rounds 99-116, 132-134: Astra 6.3 (2026-12-12 to 2026-12-14)

GPT-6.3-Astra at low effort through the Codex CLI (`0.177.3` for rounds 99-116, `0.177.4` for rounds 132-134), memory off
(`--disable memories` and both memory switches, checked on the running agent's command line), kit release 1.1.0 (`35e86c5`
for 99-116; `6ba6fc0` for 132-134, with set-2 helpers unchanged since `v1.1.0`). **Two runs per task and arm** on all nine
tasks (rounds 99-116), plus a **third set-2 repeat** (rounds 132-134) so set 2 matches the three-repeat standard. Limits
15 minutes (development tasks and set 1) and 30 minutes (set 2) in both arms. Cost at $8, $0.40 and $40 per million input,
cached input and output tokens (third-party price lists; the same as Astra 6.2). Data: `astra63-r99-r107.csv`,
`astra63-r108-r116.csv` and `heldout-r132-r134.csv`.

Totals (two runs on dev and set 1; three runs on set 2):

| Task | Kind | Kit: time, cost | No kit: time, cost | Time saved | Cost saved |
|---|---|---|---|---|---|
| CustomerSales (2 runs) | dev | 165 s, $0.46 | 390 s, $1.09 | 58% | 57% |
| Ingest (2 runs) | dev | 170 s, $0.54 | 400 s, $0.90 | 57% | 40% |
| Delta (2 runs) | dev | 160 s, $0.62 | 355 s, $0.89 | 55% | 29% |
| Dimension (2 runs) | set 1 | 135 s, $0.41 | 305 s, $0.74 | 56% | 44% |
| Reconcile (2 runs) | set 1 | 170 s, $0.62 | 325 s, $0.80 | 48% | 23% |
| Change (2 runs) | set 1 | 180 s, $0.60 | 190 s, $0.62 | 5% | 4% |
| Regions (3 runs) | set 2 | 365 s, $1.18 | 570 s, $1.58 | 36% | 26% |
| WideReport (3 runs) | set 2 | 340 s, $0.84 | 395 s, $1.10 | 14% | 24% |
| Restart (3 runs) | set 2 | 185 s, $0.67 | 415 s, $1.00 | 55% | 33% |
| **Set 2 (3 runs)** | held out | **890 s, $2.68** | **1380 s, $3.68** | **36%** | **27%** |
| **All nine (2 runs)** | | **1585 s, $4.99** | **2910 s, $7.51** | **46%** | **34%** |

Each run on its own:

| Run | Rounds | Set 2: time, cost saved | All nine: time, cost saved |
|---|---|---|---|
| First | 99-107 | 36%, 30% | 44%, 29% |
| Second | 108-116 | 36%, 30% | 47%, 37% |
| Third (set 2 only) | 132-134 | 34%, 22% | – |

- **All 42 runs passed**, with and without the kit: like Opus, Sonnet and the Gemini models, Astra 6.3 does not need the kit
  to pass these tasks.
- **Set 2 stayed steady across three repeats**: 36% less time and 27% lower cost overall (averaging 99 s and $0.30/task with
  the kit against 153 s and $0.41 without). Pass 3 (`r132`–`r134`) tied on WideReport wall time (110 s vs 110 s, kit still
  cheaper at $0.30 vs $0.35).
- **Single tasks moved between runs; the totals did not.** Reconcile cost 18% more with the kit in the first run and 49% less in
  the second. Change was 21% faster with the kit in the first run and slower and dearer in the second (105 s and $0.31 against
  95 s and $0.28), the only one of the 18 pairs where the kit run was slower; it is the task where the kit saves least. WideReport without the kit took
  180 s, then 105 s.
- **Astra 6.3 is fast and frugal either way**: 60-205 s per run. Without the kit it read 0.2-0.45M input tokens per run,
  against 0.5-0.8M for Astra 6.2 without the kit on the development tasks. Kit runs took 4-11 tool steps, no-kit runs 9-21.
  Times are the runner's, measured in 5-second polls.

## Rounds 117-122, 129-131: Sol 6.2 on held-out set 2 (2026-12-13)

GPT-6.2-Sol at low effort through the Codex CLI (0.177.4), memory off (`--disable memories` and both memory switches,
checked on the running agent's command line), kit commits `3897609` (`r117`), `a0b38ed` (`r118`–`r122`) and `9a18771`
(`r129`–`r131`; set-2 helpers were unchanged since `v1.1.0`). **Three runs per task and arm**: one round per task and repeat,
both arms in each round one after the other; rounds 117-119 and 129-131 alternated which arm went first and rounds 120-122
reversed that order. Time limit 30 minutes (1800 s) in both arms. Cost at $2, $0.10 and $10 per million input, cached input
and output tokens (third-party price lists, same as the earlier Sol 6.2 rounds). Data: `heldout-r117-r122.csv` and
`heldout-r129-r131.csv`.

Totals over all three runs:

| Task | Kit: time, cost | No kit: time, cost | Time saved | Cost saved |
|---|---|---|---|---|
| Regions | 530 s, $0.63 | 1028 s, $1.00 | 48% | 37% |
| WideReport | 340 s, $0.48 | 615 s, $0.59 | 45% | 19% |
| Restart | 305 s, $0.34 | 460 s, $0.49 | 34% | 30% |
| **Set 2 total** | **1175 s, $1.45** | **2103 s, $2.08** | **44%** | **30%** |

Each run on its own:

| Run | Rounds | Kit: time, cost | No kit: time, cost | Time saved | Cost saved |
|---|---|---|---|---|---|
| First | 117-119 | 360 s, $0.51 | 696 s, $0.65 | 48% | 22% |
| Second | 120-122 | 405 s, $0.43 | 771 s, $0.77 | 47% | 45% |
| Third | 129-131 | 410 s, $0.51 | 636 s, $0.66 | 36% | 22% |

- **All 18 runs passed**, with and without the kit; the kit was faster on all 9 task pairs and cheaper on 8 of 9 (in `r130`
  WideReport, the kit was 37% faster at 120 s vs 190 s but cost $0.175 vs $0.169).
- **Strong value on held-out tasks:** averaging 131 s and $0.16 per task with the kit (6-16 tool steps per kit run against
  13-37 without). Every run matched exactly one Codex log in its own working folder with no references to other run tags.

## Rounds 123-128, 135-143: DeepSeek V4.1 Flash 1017 on held-out set 2 (2026-12-13 to 2026-12-14)

DeepSeek V4.1 Flash 1017 (`opencode-go/deepseek-v4.1-flash`) at default effort through OpenCode CLI (`1.14.33`), commits
`b85aaac` (`r123`–`r128`), `6ba6fc0` (`r135`–`r137`) and `fba64c5` (`r138`–`r143`; set-2 helpers unchanged since `v1.1.0`).
**Three runs per task with the kit** (`r123`–`r128`, `r135`–`r137`) and **two runs per task without the kit** (`r138`–`r143`),
30-minute (1800 s) limit per run in both arms. A third no-kit pass was skipped after both repeats timed out on `Regions`
and `WideReport` (taking over 2 hours for 6 runs). Cost is OpenCode's reported cost, matching OpenCode Go list prices
($0.15 input, $0.003 cached read, $0.60 output + reasoning per million tokens). Data: `heldout-r123-r128.csv`,
`heldout-r135-r137.csv` and `heldout-r138-r143.csv`.

Per-task averages (3 kit runs vs 2 no-kit runs; failed no-kit runs capped at 1800 s):

| Task | With the kit (3 runs) | Without the kit (2 runs) | Time saved | Cost saved |
|---|---|---|---|---|
| Regions | 3/3 · 721 s, $0.068 (671, 646, 847 s) | 0/2 · 1800 s, $0.141 (both timed out, no `.ispac`) | 60% | 52% |
| WideReport | 3/3 · 666 s, $0.063 (386, 316, 1297 s) | 0/2 · 1800 s, $0.159 (both timed out, 4 & 2 failed) | 63% | 61% |
| Restart | 3/3 · 433 s, $0.037 (296, 411, 591 s) | 2/2 · 684 s, $0.068 (862, 506 s) | 37% | 46% |
| **Set 2 avg / task** | **9/9 · 607 s, $0.056** | **2/6 · 1428 s, $0.123** | **58%** | **55%** |

- **The kit turned a 33% pass rate into 100%:** all 9 kit runs passed, including all three `Regions` and `WideReport` runs,
  whereas every no-kit run on `Regions` and `WideReport` hit the 30-minute limit (`r138`/`r141` produced no `.ispac`;
  `r139`/`r142` failed 4 and 2 acceptance checks). Only `Restart` passed without the kit (2/2), and the kit still cut its
  average time by 37% and cost by 46%.
- **Lowest cost of any 100%-passing model at the time of testing** at $0.056/task with the kit (since surpassed by DeepSeek V4.1 Flash 1214 below at $0.044/task and 385 s/task), driven by a 95-98% cache hit rate at $0.003/M, at the cost of slow turnaround and wide spread (33-109 tool steps with the kit; 52-169 without). Every log had zero references to other run tags.

## Rounds 146-163: DeepSeek V4.1 Flash 1214 on held-out set 2 (2026-12-14 to 2026-12-15)

DeepSeek V4.1 Flash 1214 (`opencode-go/deepseek-v4.1-flash`, refreshed OpenCode catalog) at default effort through OpenCode CLI
(`1.14.33`), commit `724b3ae` (set-2 helpers unchanged since `v1.1.0`). **Three runs per task in both arms**: with the kit
(`r146`–`r154`) and without the kit (`r155`–`r163`), 30-minute (1800 s) limit per run. Cost is OpenCode's reported cost at
OpenCode Go list prices ($0.15 input, $0.003 cached read, $0.60 output + reasoning per million tokens). Data:
`heldout-r146-r163.csv`.

Per-task averages (3 kit runs vs 3 no-kit runs; timed-out no-kit runs capped at 1800 s):

| Task | With the kit (3 runs) | Without the kit (3 runs) | Time saved | Cost saved |
|---|---|---|---|---|
| Regions | 3/3 · 428 s, $0.052 (376, 431, 476 s) | 1/3 · 1515 s, $0.175 (1800 timeout, 1067 fail, 1678 pass) | 72% | 71% |
| WideReport | 3/3 · 453 s, $0.052 (526, 396, 436 s) | 2/3 · 1514 s, $0.153 (1318 pass, 1423 pass, 1800 timeout) | 70% | 66% |
| Restart | 3/3 · 275 s, $0.030 (175, 200, 451 s) | 3/3 · 676 s, $0.069 (746, 511, 771 s) | 59% | 57% |
| **Set 2 avg / task** | **9/9 · 385 s, $0.044** | **6/9 · 1235 s, $0.132** | **69%** | **67%** |

- **Large jump over 1017 in both arms:** with the kit, 1214 stayed 9/9 while dropping average time by **37%** (385 s vs 607 s)
  and cost by **21%** ($0.044 vs $0.056), with much tighter run-to-run spread (175–526 s vs 296–1297 s). Without the kit it
  rose from 2/6 to **6/9** (passing WideReport 2/3 and Regions 1/3 where 1017 had timed out on every attempt).
- **Still gains hugely from the kit:** the kit took pass rate from 6/9 to 9/9 and cut average time by 69% and cost by 67%.
  Even on `Restart`, where both arms passed 3/3, the kit cut average time by 59% (275 s vs 676 s) and cost by 57% ($0.030 vs
  $0.069).
- **New lowest-cost 100%-passing model on the frontier** at $0.044/task and 385 s/task — faster and cheaper than both Luna 6
  (491 s, $0.058 at 5/9) and DeepSeek V4.1 Flash 1017 (607 s, $0.056 at 9/9), with 17–55 tool steps with the kit (54–159
  without) and a 92–99% cache hit rate. Every log had zero references to other run tags.

## Gemini 4 Neon and Hydrogen on all nine tasks (2026-12-10 to 2026-12-11)

Gemini 4 Neon and Gemini 4 Hydrogen at low effort, through Antigravity (a T3 Code delegated task per run, a fresh session each
time), on the three development tasks and both held-out sets, with and without the kit: **108 runs, three per model, task and
arm**, the same design as the Opus and Sonnet held-out rounds. Repeat 1 is rounds g121001-g121009 (`gemini-20261210/`), repeats 2
and 3 are rounds g121121-g121129 and g121131-g121139 (`gemini-20261211/`), run the next day with identical prompts (only the
folder and round changed), task copies, fixtures and kit snapshot. Kit: release 1.1.0 (`35e86c5`), a snapshot per round. Same task
specs, fixtures and acceptance tests as the other rounds (the prompt wording differs: `gemini-20261210/prompt-*-example.txt`),
and a 20-minute budget for both arms, given in the prompt and not enforced (the other rounds had 15 or 30 minutes without the
kit). Up to four runs shared the machine at a time; in repeat 1 Hydrogen's no-kit WideReport run ran alone after the others had
finished, in repeats 2 and 3 every run had company.

- **107 of 108 runs passed**: all 54 with the kit, 53 of 54 without. The failure: Hydrogen without the kit on Dimension
  (repeat 2) passed 7 of 19 checks after 658 s and 27 acceptance runs; `dtexec` crashed with an access violation
  (`0xC0000005`) in Pre-Execute. Every run was re-checked by running the acceptance test again (`verify.py`).
- **Eleven launches were voided** and rerun from a fresh folder and warehouse (`gemini-20261211/VOID.md`). Four (repeat 2,
  CustomerSales) because a setup error pointed their acceptance command at repeat 1's task folder; one of those, Hydrogen
  without the kit, had **failed** (28 of 33 checks after 17 minutes) and its rerun passed. Six because the Antigravity usage quota
  stopped four runs mid-task and refused two relaunches; one launched by mistake as a fifth concurrent run and cancelled within
  seconds.
- **Time** runs from the delegated task's request to its completion, as T3 Code recorded them (`record.py`). One exception:
  the no-kit Hydrogen run on Regions in repeat 1 left a background command running for 19 minutes after its final acceptance
  pass; its time ends at the agent's own reported end (445 s instead of 1611 s), and the one model call it made when that
  command finished is not counted in its tokens.
- **Tokens and cost** come from each run's Antigravity transcript (`brain/<conversation>/.system_generated/logs/transcript_full.jsonl`),
  which logs uncached input, cache-read and output tokens for every model call (`tokens.py`). Cost is at Google
  AI Studio list prices, standard tier, per 1M tokens: Neon $3 input, $0.15 cached input, $15 output; Hydrogen $1.50, $0.075
  and $7.50. These are **estimates**: the runs used an Antigravity plan, not per-token API billing. Google bills thinking tokens
  as output; whether Antigravity's logged output tokens include them is not documented, so the costs may be understated.

Median of the three runs per cell; totals are sums of those medians (as on the site). A failed run still counts.

| Task | Kind | Neon with the kit | Neon without | Neon saved (time, cost) | Hydrogen with the kit | Hydrogen without | Hydrogen saved (time, cost) |
|---|---|---|---|---|---|---|---|
| CustomerSales | development | 83 s · $0.22 | 286 s · $0.76 | 71%, 70% | 79 s · $0.12 | 290 s · $0.53 | 73%, 77% |
| Ingest | development | 94 s · $0.21 | 447 s · $1.02 | 79%, 79% | 81 s · $0.12 | 469 s · $0.67 | 83%, 82% |
| Delta | development | 108 s · $0.26 | 259 s · $0.62 | 58%, 58% | 101 s · $0.15 | 247 s · $0.43 | 59%, 64% |
| Dimension | set 1 | 114 s · $0.28 | 257 s · $0.63 | 56%, 55% | 83 s · $0.14 | 296 s · $0.60 (2/3 passed) | 72%, 76% |
| Reconcile | set 1 | 120 s · $0.27 | 365 s · $0.92 | 67%, 70% | 82 s · $0.16 | 537 s · $0.91 | 85%, 82% |
| Change | set 1 | 112 s · $0.26 | 134 s · $0.47 | 16%, 45% | 63 s · $0.13 | 127 s · $0.25 | 50%, 50% |
| Regions | set 2 | 304 s · $0.69 | 277 s · $0.68 | **-10%**, 0% | 298 s · $0.38 | 445 s · $0.74 | 33%, 49% |
| WideReport | set 2 | 175 s · $0.35 | 239 s · $0.61 | 27%, 42% | 133 s · $0.21 | 233 s · $0.40 | 43%, 47% |
| Restart | set 2 | 126 s · $0.25 | 164 s · $0.38 | 23%, 34% | 84 s · $0.14 | 151 s · $0.23 | 44%, 37% |
| **Set 2 total** | held out | **605 s · $1.29** | **680 s · $1.68** | **11%, 23%** | **515 s · $0.73** | **829 s · $1.36** | **38%, 47%** |
| Set 1 total | used to improve the kit | 346 s · $0.81 | 756 s · $2.02 | 54%, 60% | 228 s · $0.43 | 960 s · $1.76 | 76%, 75% |
| Development total | kit built on them | 285 s · $0.69 | 992 s · $2.40 | 71%, 71% | 261 s · $0.40 | 1006 s · $1.63 | 74%, 75% |

- **The fair comparison is set 2, and the gain there is modest for Neon:** 11% of the time and 23% of the cost (sums of
  medians; summed over all nine runs per arm, 15% and 25%). Hydrogen gained more: 38% and 47% (all runs: 33% and 45%). Set 1
  and the development tasks flatter the kit, as before.
- **Repeats matter.** Repeat 1 alone gave Neon 7% and 18% on set 2; repeat 2 gave 31% and 38%, repeat 3 7% and 18% again
  (a coincidence: 565 s against 605 s, after 676 s against 724 s). Hydrogen's set 2 time savings were 22%, 42% and 34%.
  Single repeats of a single task can point either way.
- **Neon was slower with the kit on Regions** in two of three repeats (kit 272, 304 and 307 s; without 231, 277 and 370 s),
  at about the same cost. Regions and WideReport use the Cache Transform, cache Lookup, Foreach ADO loop and Pivot, which the
  kit has no helpers for; the kit agents built those through the raw object model, and Regions was the slowest kit task for
  both models. The missing helpers are a likely reason, not a measured one.
- **Cost fell more than time.** The no-kit agents wrote much more output (the dearest tokens): on set 2 the kit runs wrote
  43% (Neon) and 55% (Hydrogen) fewer output tokens (sums of medians). Neon read about the same input with and without the kit
  on set 2 (1.82M against 1.80M); Hydrogen read 46% less with it.
- **Fewer retries.** Counted from the transcripts (each `run_command` that invoked `acceptance.py` and whose own output shows
  the test ran, `tokens.py`), 36 of 54 kit runs passed on the first try against 6 of 54 without; 72 acceptance runs in all
  against 248. The no-kit runs kept tripping over the same SSIS object-model details: `ProvideComponentProperties()`
  resetting component names, `.ispac` files that `dtexec` rejects (hand-zipped, or saved without disposing the project), the
  machine's decimal comma (bg-BG locale), Merge Join, Unpivot and Aggregate settings. The worst: Hydrogen without the kit
  needed a median of 14 acceptance runs on Dimension and 10 on Reconcile, against 1 with it on both. All six Delta kit runs
  needed a second acceptance run; in at least three of them the cause was the kit's own `Ssis.YyyyMm`, which
  gives `yyyyMM` where Delta wants `yyyy-MM`.
- **Memory:** T3 Code's Antigravity delegation exposes no switch for Antigravity's conversation history or knowledge features.
  Each run was a fresh session, told not to read or write memory. The visible transcripts show no memory or knowledge content in
  the prompts and no tool call into a memory or agent configuration folder (`.gemini`, `.claude`, `.codex`); Antigravity's own
  system prompt is not in the transcript, so injected context cannot be ruled out.

## Gemini Helium on held-out set 2 (2026-12-19)

Gemini Helium (`gemini-helium`, generally available since 2026-12-18) at low thought level through Antigravity, run the same
way as Gemini 4 Neon and Hydrogen above: a T3 Code delegated task per run, a fresh session each time, the same prompt wording
(`gemini-helium-20261219/prompt-*-example.txt`) and a 20-minute budget for both arms, stated in the prompt and not enforced.
**Three runs per task and arm** on held-out set 2 (18 runs): repeat 1 is rounds h121901-h121903, repeats 2 and 3 are
h121911-h121913 and h121921-h121923. Kit: release 1.1.2 (`2d182e8`), a snapshot per round made by `run.ps1 -Step setup`. Up to
four runs shared the machine. Per-run data: `gemini-helium-h121901-h121923.csv`.

- **Time** runs from the delegated task's request to its completion as T3 Code recorded them (`harness-times.tsv`), as for
  Neon and Hydrogen. **Tokens** come from each run's Antigravity transcript; **cost** is those tokens at Google's list price
  for Gemini Helium, the same as Gemini 4 Hydrogen ($1.50 input, $0.075 cached input, $7.50 output per 1M tokens): an
  estimate, since the runs used an Antigravity plan. Every run was re-checked by running its acceptance test again
  (`verify.py`); `collect.py` built the CSV.
- **One run worked in the wrong folder:** `h121921-geminiheliumlow-skill` (Regions, kit, repeat 3) wrote its whole project to
  `h121921-geminiheliumlow_skill` (underscore) instead of its empty working folder. It used its own warehouse and touched no
  other run's files; it counts, and was re-checked from that folder. No launch was voided.

| Task | With the kit (3 runs) | Without the kit (3 runs) | Saved (medians: time, cost) |
|---|---|---|---|
| Regions | 3/3 · 223 s · $0.39 (200, 223, 229 s) | 3/3 · 148 s · $0.35 (148, 161, 124 s) | **-51%, -12%** |
| WideReport | 3/3 · 110 s · $0.20 (173, 106, 110 s) | 3/3 · 166 s · $0.33 (114, 252, 166 s) | 34%, 41% |
| Restart | 3/3 · 49 s · $0.10 (49, 67, 41 s) | 3/3 · 78 s · $0.17 (78, 82, 78 s) | 37%, 41% |
| **Set 2, sums of medians** | **382 s · $0.69** | **392 s · $0.85** | **3%, 19%** |
| Set 2, average per task | 133 s · $0.24 | 134 s · $0.31 | 0%, 23% |

- **The fastest Gemini model in both arms.** With the kit Helium averaged 133 s and $0.24 per task against Hydrogen's 185 s
  and $0.27 and Neon's 197 s and $0.43; without the kit 134 s against 234 s (Neon) and 275 s (Hydrogen) (averages of all runs).
- **The kit cut cost, not time.** Without the kit Helium was already fast, so the kit's time gain on WideReport and Restart
  was cancelled by Regions, where every kit run was slower than every no-kit run. Regions needs the Cache connection manager,
  Cache Transform, cache-mode Lookup and a Foreach ADO loop, none of which the kit has helpers for; all three kit runs built
  them through the raw object model, and all three lost an acceptance run to the same detail: the Foreach ADO enumerator's
  `Type` left at 0 (`EnumerateTables`) instead of `EnumerateRowsInFirstTable`. The kit runs wrote 52% fewer
  output tokens (the dearest ones) and read 29% more input (sums of medians), so cost still fell.
- **Repeats point both ways:** the kit's set 2 time saving was -24%, 20% and -3% in repeats 1-3 (cost 8%, 36% and 21%).
- **Retries:** 3 of 9 kit runs and 2 of 9 no-kit runs passed the acceptance test on the first try; 19 acceptance runs in all
  against 26, counted from the transcripts (each `run_command` that invoked `acceptance.py`) and matching what the agents
  reported. Five of the nine no-kit runs first hand-wrote an `@Project.manifest` that `dtexec` rejected ("'Project' element
  for Project is missing"); all six WideReport runs, in both arms, first lost the leading zero of `0.00` in the fixed-width
  file.
- **Memory:** as for Neon and Hydrogen, the delegation has no switch for Antigravity's history or knowledge features. Each
  run was a fresh session told not to use memory; all 18 reported no injected memory or kit guidance.

## Cost (rounds 20-40)

The main README ranks the models by what the three tasks cost with the kit. Each run's cost comes from its own logs
(`tools/metrics.py`): uncached input, cached input and output tokens (and Claude's cache writes) at API list prices per 1M
tokens. Claude, from Anthropic: Opus 5.5 $4 / $0.20 cached / $20 output, Sonnet 5.5 $2 / $0.10 / $10. GPT, from third-party
price lists of December 2026 (OpenAI's page was not reachable): Astra 6.2 $8 / $0.40 / $40, Sol 6.2 $2 / $0.10 / $10,
Terra 6.1 $1 / $0.05 / $5, Luna 6 $0.10 / $0.01 / $0.50. The OpenCode models are at OpenCode's own prices. Per-run data:
`costs-r20-r40.csv`.

- 87-99% of the input tokens were cached reads, so cost falls less than tokens: for the 13 pairs where both arms passed,
  the kit cut tokens by 86% and cost by 71% ($10.59 -> $3.03).
- For Sonnet and Opus the computed kit-run medians ($0.19-0.21 and $0.36-0.41) fall within the costs Claude Code itself
  reported for these runs ($0.17-0.30 and $0.36-0.46).
- With the kit the cheapest way through all three tasks was Luna 6 ($0.05, 525 s), then Terra 6.1 ($0.15) and Sol 6.2
  ($0.29); the fastest were Sonnet 5.5 and Opus 5.5 (180 s each, $0.60 and $1.17). Without the kit Luna and Terra, the
  two cheapest, failed 4 of their 6 runs.

## Caveats

- Repeats differ by round. Three runs per cell (medians reported): kit rounds 20-22 and all held-out set 2 models (rounds 59-76, 81-98, 117-122, 129-131, 132-134, 123-128, 135-137 and 146-163, plus Astra 6.3's set 2 rows in 99-116; the Gemini runs, g121001-g121139 and h121901-h121923). One run
  per cell: the no-kit rounds 23-25, 31 and 38-40, OpenCode dev tasks, Luna dev tasks, held-out set 1 (47-52), rounds 53-58 and 77-78. Two runs per cell: Astra 6.3 dev and set 1 (rounds 99-116) and DeepSeek V4.1 Flash 1017 no-kit set 2 (rounds 138-143). With one run,
  differences of 10-20 s, and often more, are within run-to-run variation: three repeats of one cell in set 2 spread by up to 340 s.
- Totals and medians: the set 2 percentages are totals over all runs of an arm; the site's tables show per-cell medians
  (and, for the development tasks, sums of per-task medians). Both are stated where they are used.
- Times are wall-clock from the first to the last log record and include tool execution; runs shared one machine.
- Token counts are not comparable across providers (Claude counts cache reads; Codex reports its own totals).
- `buildfail` is a heuristic (failure text in the output of a build command) and has false positives when an agent prints
  the kit's docs or scripts in the same command (e.g. r4 Sol). `acc` counts outputs that contain ALL PASSED / n FAILED,
  so an agent's partial or repeated runs can be counted (r6 Sonnet: 8 by count, 6 by its own report).
- **Agent memory was not switched off for any run in this folder.** Codex memories were enabled on the test machine and may
  carry knowledge between runs; Claude Code's auto memory was on by default (it is kept per working folder, and each run had its
  own folder, but reruns reused theirs). Since release 1.1.0 (2026-12-08) `run.ps1` switches memory off for every Claude Code and
  Codex run (see Reproducing); no Claude or Codex round has run that way yet. The Gemini runs went through Antigravity, which has
  no memory switch through T3 Code: each was a fresh session told not to use memory, and the visible transcripts show no memory content or memory reads.

## Reproducing

**Unattended:** `benchmarks\run.ps1` sets up the source database, one warehouse and folder per run, a kit snapshot (examples on their
own demo data; the task solutions in `solutions/` are never copied), launches the agents through the `claude`, `codex` and
`opencode` CLIs (arms one after another, models in parallel; OpenCode models as `opencode:opencode-go/glm-5.4:default`),
stops runs at `-TimeLimit` seconds (default 180), re-checks every result with the acceptance test, and writes
`<round>-results.csv` and `<round>-runs.json` (for `tools/metrics.py`):

    powershell -NoProfile -ExecutionPolicy Bypass -File benchmarks\run.ps1 -Round r12 -Bench C:\bench `
      -Arms skill,mcp -Models codex:gpt-6.2-astra:low,claude:claude-sonnet-5-5:low

**Agent memory is off in every run** unless `-KeepAgentMemory` is given, and only for the agent's own process (no global
config file is edited, no memory is deleted): Claude Code gets `CLAUDE_CODE_DISABLE_AUTO_MEMORY=1` and
`CLAUDE_CODE_DISABLE_ORG_MEMORY=1` in its environment, `CLAUDE_MEMORY_STORES` removed, and `--settings <round>-claude-settings.json`
with `autoMemoryEnabled: false`; Codex gets `--disable memories -c memories.use_memories=false -c memories.generate_memories=false`.
`CLAUDE.md` / `AGENTS.md` instruction files still load. The results CSV and `runs.json` have a `memory` column (`off`,
`as configured`, `n/a` for OpenCode). Session logs are still written for `tools/metrics.py`. In Codex 0.174.0, the
[rollout recorder](https://github.com/openai/codex/blob/rust-v0.174.0/codex-rs/rollout/src/recorder.rs) marks new threads
memory-disabled when `generate_memories=false`, and the
[extraction filter](https://github.com/openai/codex/blob/rust-v0.174.0/codex-rs/state/src/runtime/memories.rs) selects enabled
threads only. This is source-verified for that version, not tested with a live model; recheck it on upgrades. It does not
change older experiments' eligibility. The switches were checked against Claude Code 2.1.337 and codex-cli
0.174.0; `tools/agent-launch.ps1` documents them, and `tests/agent-launch.tests.ps1` checks them without starting an agent
(fake CLIs record what they receive; the installed `codex` reports its effective feature flags):

    powershell -NoProfile -ExecutionPolicy Bypass -File benchmarks\tests\agent-launch.tests.ps1

All providers in the MCP arm use the same explicit executable path. Before launching, the runner records its path,
file version and SHA-256 in `<round>-mcp-build.json`, referenced by the results and run manifest. Build the intended kit
version first; the runner does not rebuild a server held open by another session.

By hand:

1. Run `task/setup.sql` (creates `SsisCmp_Source` and two warehouses; copy its last block for more warehouse names).
2. Start agents with a prompt from `prompts/`, changing the folder and database names.
3. Check: `python -I -X utf8 task/acceptance.py --ispac <.ispac> --dtproj <.dtproj> --warehouse <db> --export-folder <folder>`.
4. Metrics: add the runs to `runs.json`, then
   `python -I tools/metrics.py --runs runs.json --bench <folder with run folders> --claude-projects <~/.claude/projects/<project>> --exclude <orchestrator session id> > results.csv`
