# Review of kit v3 (Sol 6.1 High)

- provider: codex, model: gpt-6.1-sol, options: {"reasoningEffort": "high"}
- scope: the nine kit v3 items (one-call build, self-explaining errors, harmless warnings, guide fixes, install/doctor,
  benchmark runner, older SQL Server targets, Union All / Merge Join / SCD / OLE DB Command / Foreach helpers, review tool)
- outcome: all 12 bugs and both suggestions were fixed in the same commit; `mcp/tests/regression.py` covers the testable ones
  (43 checks, all pass). The reviewer ran the regression suite, a fresh MCP build, and 2016/2019 target smoke runs; it reviewed
  install.ps1 and benchmarks/run.ps1 by reading only.

| Severity | Finding | Fix applied |
|---|---|---|
| High | `benchmarks/run.ps1` treated any failure to open `SsisCmp_Source` as "absent" and ran the setup that drops it | Existence is checked through `master`; an existing database that is not ONLINE stops the run with a message |
| High | Agent processes kept running when the runner failed or was interrupted | Every launched process tree is killed in `finally`, before the skill links are restored |
| High | Skill arm: the installed skill links point at the full repo, so automatic skill discovery could reach the CustomerSales answer key | Skill links are moved aside for every arm; the skill arm's prompt points at the sanitized snapshot |
| Medium | `build.ps1 -Run` without `-Param` failed (an empty argument vanishes through `powershell -File`) | `-Param` is passed to run.ps1 only when given |
| Medium | Generator stderr became a terminating PowerShell error (ErrorActionPreference Stop) and lost the exit code | Native stderr allowed around the compiler and the generator; the generator's own exit code is kept |
| Medium | install.ps1 read/wrote UTF-8 configs with PowerShell 5.1 defaults and corrupted non-ASCII text | Explicit UTF-8 byte read/write, keeping each file's BOM state |
| Medium | Codex uninstall left `[mcp_servers.ssis-kit.*]` subtables (a server without a command) | The whole subtree is removed |
| Medium | Same model at two efforts (or through two providers) shared folders, databases and logs | Tags and database names include the effort (and the provider when needed); duplicates are rejected |
| Medium | `-Server` set up a remote server but the task and acceptance test use localhost | Non-local servers are rejected with an explanation |
| Medium | Reviewers missed a flat file whose own LocaleID is non-English when the package is 1033 | The connection's own locale is checked first (both reviewers) |
| Medium | Reviewers exempted unconnected Union All outputs | Union All is treated like other transformations (WARN) |
| Medium | dtexec output was read fully before the 2 MB cap | At most 2 MB is read |
| Suggestion | Missing spec file: Python crashed, C# skipped silently | Both report `requirements file not found` as a WARN |
| Suggestion | A child could start processes before being assigned to the job | dtexec starts suspended, is assigned (result checked), then resumed |

Areas reported clean: helper COM snapshots, owner lookup, x64 struct layouts and handle cleanup, quoting probes, version selection.
