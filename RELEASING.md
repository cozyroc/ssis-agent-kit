# Releasing

Push a tag such as `v1.0.0`. `.github/workflows/release.yml` runs `scripts/package.ps1` on a Windows runner (no SSIS needed:
the server only loads SSIS when an agent's program runs) and publishes a GitHub release with
`ssis-agent-kit-<version>-win-x64.zip`, its `.sha256` and `web-install.ps1`. The tag sets the version the server reports.
To try the packaging without publishing: Actions > release > Run workflow, or run `scripts\package.ps1 -Version 0.0.0-dev`
locally (output in `out\release`).
