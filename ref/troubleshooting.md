## Module: troubleshooting, older SQL Server, existing packages

**When a build or run fails without a clear message**
- `powershell -NoProfile -ExecutionPolicy Bypass -File <kit>/scripts/doctor.ps1` checks SSIS versions, compiler, OLE DB driver and SQL Server.
- `GENERATOR EXIT CODE` with no message, or `SAVE FAILED`: another process holds the `.ispac`/exe open - close it and rebuild.
- `build.ps1` uses a Roslyn compiler (VS folder `csc.exe`, else .NET SDK `csc.dll`). The .NET Framework `csc.exe` only knows C# 5 and rejects the kit.
  No `-Csc` needed; parallel builds in different folders are safe.
- dtexec: `C:\Program Files\Microsoft SQL Server\<NNN>\DTS\Binn\DTExec.exe`, 64-bit; NNN = 170 for SQL Server 2025, 160 for 2022,
  150 for 2019, 140 for 2017, 130 for 2016 (`run.ps1` picks the one matching the `.ispac`). Exit codes: 0 ok, 1 failure, 4 package not found, 5 load failed, 6 bad command line.
  `dtexec /Par` works **only with /ISServer**. For a file `.ispac` use `/Set "\Package.Variables[$Project::LoadDate];2026-10-15"` exactly
  (`.Value` or `.Properties[Value]` fail). `run.ps1 -Param` does this for you.
- In Git Bash, prefix dtexec calls with `MSYS_NO_PATHCONV=1` or `/Project` is rewritten to a path. Prefer running the PowerShell scripts.
- **sqlcmd can print non-ASCII text in the wrong code page, even with `-f 65001`**, on some calls only (`José` comes out garbled).
  Before blaming the package, check the stored characters: `SELECT UNICODE(SUBSTRING(Name, 4, 1))` (233 = é) or
  `CONVERT(varchar(max), CAST(Name AS varbinary(max)), 2)`.
- Object names may not contain `. \ / : [ ] " * ? < > |` (`stg.Customer` is invalid as a task name); the kit replaces them with spaces.

**Older SQL Server**: `build.ps1 -Target 2019` (or 2016/2017/2022) builds with that version's SSIS assemblies (they must be installed -
`doctor.ps1` lists them); `run.ps1` then picks the matching dtexec and `-Dtproj` writes the matching `TargetServerVersion`.

**Modifying an existing package**
If the package was generated with the kit, change `Build.cs` and regenerate (IDs are new; that is fine for deployment).
For a hand-made package: `var app = new Application(); var p = app.LoadPackage(path, null);`, find the task
(`((TaskHost)p.Executables["DFT Load"]).InnerObject as MainPipe`), wrap it as `new Flow { Pipe = pipe, Task = th, Package = p }`,
use the same helpers, then `app.SaveToXml(path, p, null)`, `build`-style validate (`p.Validate(...)`) and run with dtexec `/F`.
Inspect it first with `inspect.py path.dtsx`.
