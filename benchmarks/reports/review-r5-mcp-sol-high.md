# Review of the MCP server and kit changes (Sol 6.2 High)

- provider: codex, model: gpt-6.2-sol, options: {"reasoningEffort": "high"}
- scope: the new `mcp/` server plus the SKILL.md / build.ps1 / README changes after round 5
- outcome: all 8 bugs and 2 suggestions were fixed in the same commit; `mcp/tests/regression.py` checks each one.

## Findings (as reported)

| Severity | Finding | Fix applied |
|---|---|---|
| High | `sql_query` could persist changes: the batch can COMMIT the tool's transaction (CREATE DATABASE / BACKUP need autocommit), the rollback failure was swallowed; xp_cmdshell / linked servers act outside it | Refuse transaction-ending or out-of-transaction statements (COMMIT/ROLLBACK, BACKUP/RESTORE, CREATE/ALTER/DROP DATABASE, DBCC, xp_*, dynamic SQL, OPENQUERY/OPENROWSET, EXEC ... AT); check `@@TRANCOUNT` before rollback and warn; report rollback failures; description says it is a guard, not a security boundary |
| High | `.ispac` extraction used archive entry paths and the manifest project name directly (path traversal); same in `dtproj.py` | Validate every destination before writing anything; refuse rooted paths, `..`, colons, unsafe project names (C# and Python) |
| Medium | Timeout did not cover output draining; only the parent was killed, so a grandchild holding the pipes kept the call open | One deadline for exit + drain; child runs in a Windows job object with KILL_ON_JOB_CLOSE; `taskkill /T` as backup; output capped at 2 MB |
| Medium | Concurrent builds of the same Build.cs killed each other and shared the exe/pdb | Cross-process named mutex per output exe (works across Claude and Codex server instances); stale-process kill only while holding it |
| Medium | dtexec `/Set` values containing `;` failed with exit 6 and no diagnostic | Quote such values; show raw dtexec output when the condensed view has no error lines (also `run.ps1`) |
| Medium | `Make Folder.dtsx` is stored as `Make%20Folder.dtsx`: inspect could not find it, dtproj reported INCONSISTENT; a stale file on disk could hide a missing package | URI-unescape entry names; compare the manifest with the archive's entries, not the folder (C# and Python) |
| Low | Failures returned as successful tool results | `CallToolResult.IsError` for compile/generator failures, non-zero dtexec exits, INCONSISTENT projects, SQL errors |
| Low | Generator output garbled non-ASCII (`café София`) | A module initializer compiled into every generator sets `Console.OutputEncoding` to UTF-8 |
| Suggestion | `.sln` project GUID differed from `dtproj.py` | Same UUIDv5 (NAMESPACE_URL, "ssis-kit/<name>") |
| Suggestion | Example source served by `ssis_guide` still said "Run: build.ps1" | The comment is rewritten to name `ssis_build` |

Areas reported clean: MCP stdio framing, generator argument round-tripping, the added compiler references, the two SKILL.md edits.

## Verification

A 27-check regression script exercised each finding through the MCP protocol (UTF-8 output, grandchild timeout 3.6 s and killed,
compile error isError, two concurrent builds, a package named "Make Folder" through build/inspect/dtproj in C# and Python,
GUID parity, stale-file and traversal archives, `;` in a parameter via `ssis_run` and `run.ps1`, six refused SQL batches,
allowed reads, rolled-back DML, SQL error isError): all passed. The CustomerSales acceptance test then passed both through
the MCP and through the skill scripts.
