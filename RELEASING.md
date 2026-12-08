# Releasing

Push a tag such as `v1.1.0`. `.github/workflows/release.yml` runs `scripts/package.ps1` on a Windows runner (no SSIS needed:
the server only loads SSIS when an agent's program runs) and publishes a GitHub release with
`ssis-agent-kit-<version>-win-x64.zip`, its `.sha256` and `web-install.ps1`. The tag sets the version the server reports.
The release notes are the `## <version>` section of `CHANGELOG.md` (GitHub's generated notes if there is none).
The one-line installer downloads the *latest* release, so a tag publishes to every new install at once.
To try the packaging without publishing: Actions > release > Run workflow, or run `scripts\package.ps1 -Version 0.0.0-dev`
locally (output in `out\release`).

Before tagging, on a machine with SSIS 17 and SQL Server (see `mcp/tests/regression.py` for the databases):

1. `CHANGELOG.md` has a `## <version>` section and `mcp/SsisKit.Mcp/SsisKit.Mcp.csproj` has the same `<Version>`. When the
   release cites benchmark results, name the kit commit they measured and say which later changes were not measured.
2. `scripts\package.ps1 -Version <version> -OutDir <folder>` (builds the server, smoke-tests it, writes the zip).
3. `python -I -X utf8 mcp\tests\regression.py` with `SSIS_AGENT_KIT_MCP_EXE` set to the `mcp\bin\ssis-agent-kit-mcp.exe`
   unpacked from that zip: prints `ALL OK`.
4. `powershell -NoProfile -ExecutionPolicy Bypass -File benchmarks\tests\agent-launch.tests.ps1`: prints `ALL OK`.
5. Install the zip into a throw-away profile (`web-install.ps1 -ZipPath <zip> -InstallRoot <folder>` from a PowerShell whose
   `USERPROFILE`, `HOMEDRIVE`/`HOMEPATH` and `LOCALAPPDATA` point at an empty folder), check the skill links, the MCP entries and
   the server's version, then `-Uninstall`. This does not replace a test on a fresh Windows machine with SSIS.
