using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace SsisKit.Mcp
{
    /// <summary>Embedded kit files and the guide text derived from SKILL.md (one source of truth with the skill).</summary>
    static class Kit
    {
        public static readonly HashSet<string> Hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static string Resource(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (s == null) return null;
                using (var r = new StreamReader(s)) return r.ReadToEnd();
            }
        }

        public static string KitSource => Resource("kit/SsisKit.cs");

        /// <summary>Example name -> Build.cs text.</summary>
        public static IDictionary<string, string> Examples =>
            Assembly.GetExecutingAssembly().GetManifestResourceNames()
                .Where(n => n.StartsWith("example/"))
                .Select(n => new { n, name = n.Substring(8).Trim('\\', '/') })
                .Where(x => x.name.Length > 0 && !Hidden.Contains(x.name))
                .ToDictionary(x => x.name, x => Resource(x.n), StringComparer.OrdinalIgnoreCase);

        public const string Instructions =
@"ssis-agent-kit: build SSIS projects in C# with the kit's helpers - SQL Server 2025 (SSIS 17) by default, 2016-2022 with ssis_build target;
no Visual Studio, no hand-written .dtsx XML.
Workflow: 1) ssis_guide (once; API, recipes, gotchas)  2) sql_query to read the schemas you touch
3) write one Build.cs (C# console program, static int Main) in your working folder - start from an example in ssis_guide
4) ssis_build until it exits 0 with a SAVED line  5) ssis_run every package with real parameter values and check the data with sql_query
6) ssis_write_dtproj if a Visual Studio project is needed. Never open or run Visual Studio / devenv.";

        static readonly string Workflow =
@"# SSIS authoring with the ssis-agent-kit MCP tools

You build SSIS projects **in C#** with the managed object model, using the kit's helpers, which `ssis_build` compiles
together with your `Build.cs`. One `Build.cs` per project is the source of truth; regenerate instead of editing `.dtsx` XML.
**Do not open or run Visual Studio / devenv.** The tools cover validation, running and project files.
A typical two-package project takes one `Build.cs` of ~100 lines and a few build/run cycles of seconds each;
keep going until every package has run successfully.

## Workflow (tools)

1. **Read the schemas** you touch: `sql_query` with `SELECT TABLE_SCHEMA,TABLE_NAME,COLUMN_NAME,DATA_TYPE,CHARACTER_MAXIMUM_LENGTH,IS_NULLABLE FROM INFORMATION_SCHEMA.COLUMNS WHERE ...`.
   Destination types decide your Derived Column types (nvarchar -> `wstr(n)`, varchar -> `str(n)`, date -> `dbdate`, money -> `cy`, bigint -> `i8`).
2. **Write `Build.cs`** in your working folder: a console program (`static int Main(string[] args)`) that builds the project and
   ends with `return proj.Save(path) == 0 ? 0 : 2;`. Examples (full source via `ssis_guide` with section = the example name): {EXAMPLES}.
3. **Build + validate**: `ssis_build` with the path of your `Build.cs` (and args for your program). It compiles with the kit's helpers,
   runs your program, which validates every package and saves the `.ispac`. Success = exit 0 + a `SAVED` line.
   Compile errors come back as `Build.cs(line,col): error ...`. Read every `WARN` line - unmapped or mismatched destination columns
   appear there. `VALIDATE x: Failure (n errors)` lists the errors just above it.
4. **Run each package for real** with `ssis_run` (ispac, package, parameters as an object, e.g. {""RunDate"":""2025-03-15""}).
   Validation does not catch parameter-mapping, truncation or data errors. Then check the data with `sql_query` / the output files.
5. **Review** what you built: `ssis_inspect` (tasks, expressions, components, paths) and `ssis_review` (read-only: rows dropped by
   unconnected outputs, unmapped destination columns, flat files without locale 1033, tasks starting in parallel, plus a checklist
   of the spec's requirement lines when you pass `spec_path`).
6. **Project for Visual Studio users**: `ssis_write_dtproj` writes the `.dtproj` (VS 2026/SSDT layout, manifest copied from the .ispac),
   `.database`, `.sln` and unpacks the packages. If a deliverable must be ""the .ispac built from the .dtproj"", ship the generated `.ispac`.

Iterate on steps 3-4 only; they take seconds. **Do steps 3, 4 and 6 in one call**: `ssis_build` with `run_packages` = [""*""]
(every package, in project order) and `parameters` runs each package after a successful build, and `dtproj_folder` writes the
project files too - one round trip instead of four. It stops at the first failure and says which step failed.
Compile errors on kit calls come with a `HINT:` saying where the method is defined and what to call it on.
Older SQL Server: `ssis_build` with `target` ""2019"" (or 2016/2017/2022) builds with that SSIS version; `ssis_run` picks the matching dtexec.
New machine, or failures with no visible cause: `ssis_doctor`.

Tool arguments (exact names):
- `ssis_build(source_path, args?, run_packages?, parameters?, dtproj_folder?, target?, timeout_seconds?)`
- `ssis_review(path, spec_path?)`, `ssis_doctor(server?)`
- `ssis_run(ispac, package, parameters?, validate_only?, full_output?, timeout_seconds?)` - `parameters` is an object, e.g. {""RunDate"": ""2025-03-15""}
- `ssis_inspect(path, package?)`
- `ssis_write_dtproj(ispac, folder, target?)`
- `sql_query(database, sql, server?, max_rows?)`
- `ssis_guide(section?)`
";

        static List<KeyValuePair<string, string>> Sections()
        {
            // SKILL.md (core) first, then the ref/ modules the skill points to; each "## " heading is a section
            var docs = new[] { "kit/SKILL.md" }.Concat(Assembly.GetExecutingAssembly().GetManifestResourceNames()
                .Where(n => n.StartsWith("kit/ref/") && n.EndsWith(".md")).OrderBy(n => n, StringComparer.Ordinal));
            var list = new List<KeyValuePair<string, string>>();
            foreach (var doc in docs)
                foreach (Match m in Regex.Matches(Resource(doc) ?? "", @"^## (.+?)\r?\n(.*?)(?=^## |\z)", RegexOptions.Multiline | RegexOptions.Singleline))
                    list.Add(new KeyValuePair<string, string>(m.Groups[1].Value.Trim(), Adapt(m.Value)));
            return list;
        }

        /// <summary>Rewrites the skill's script references into tool names; drops script-only lines.</summary>
        static string Adapt(string text)
        {
            var lines = text.Replace("\r\n", "\n").Split('\n')
                .Where(l => !Regex.IsMatch(l, @"csc\.exe|csc\.dll|Git Bash|MSYS_NO_PATHCONV|build\.ps1` uses|yield_time_ms|returning early and polling"));
            var s = string.Join("\n", lines);
            s = s.Replace("`run.ps1 -Param` does this for you", "`ssis_run` does this for you")
                 .Replace("`run.ps1` marks both", "`ssis_run` marks both")
                 .Replace("`review.py` shows no", "`ssis_review` shows no")
                 .Replace("`build.ps1` exits 0", "`ssis_build` exits 0")
                 .Replace("with `run.ps1`", "with `ssis_run`")
                 .Replace("`dtproj.py` printed", "`ssis_write_dtproj` printed")
                 .Replace("`inspect.py path.dtsx`", "`ssis_inspect` (path.dtsx)")
                 .Replace("run with dtexec `/F`", "run with dtexec `/F`")
                 .Replace("`build`-style validate", "validate")
                 .Replace("`powershell -NoProfile -ExecutionPolicy Bypass -File <kit>/scripts/doctor.ps1` checks", "`ssis_doctor` checks")
                 .Replace("`build.ps1 -Target 2019` (or 2016/2017/2022)", "`ssis_build` with `target` \"2019\" (or 2016/2017/2022)")
                 .Replace("`run.ps1` then picks", "`ssis_run` then picks")
                 .Replace("`doctor.ps1` lists them", "`ssis_doctor` lists them")
                 .Replace("`-Dtproj` writes", "`ssis_write_dtproj` writes")
                 .Replace("(`run.ps1` picks", "(`ssis_run` picks");
            // the skill's pointers to its ref/ modules: in the guide those are the "Module: ..." sections
            s = Regex.Replace(s, @"`?(<kit>/)?ref/[a-z-]+\.md`?", "the matching \"Module\" section");
            s = Regex.Replace(s, @"`<kit>/examples/(\w+)/Build\.cs`", "the `$1` example (ssis_guide section \"$1\")");
            return s;
        }

        public static string Guide(string section)
        {
            var secs = Sections();
            var examples = Examples;
            string workflow = Workflow.Replace("{EXAMPLES}", examples.Count == 0 ? "(none)" :
                string.Join(", ", examples.Keys.Select(k => "`" + k + "`")));
            section = (section ?? "all").Trim();
            if (section.Length == 0 || section.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                var sb = new StringBuilder(workflow);
                foreach (var kv in secs.Where(kv => kv.Key != "Workflow")) sb.Append('\n').Append(kv.Value.TrimEnd()).Append('\n');
                return sb.ToString();
            }
            if (section.Equals("workflow", StringComparison.OrdinalIgnoreCase)) return workflow;
            string ex;
            if (examples.TryGetValue(section, out ex))
                return "// example " + section + "/Build.cs\n" +
                       Regex.Replace(ex, @"^// Run: build\.ps1 -Source Build\.cs (.*)$", "// Run: ssis_build with source_path = this file and args = $1", RegexOptions.Multiline);
            var hit = secs.FirstOrDefault(kv => kv.Key.IndexOf(section, StringComparison.OrdinalIgnoreCase) >= 0 && kv.Key != "Workflow");
            if (hit.Key != null) return hit.Value;
            return "Unknown section '" + section + "'. Use: all, workflow, " +
                   string.Join(", ", secs.Where(kv => kv.Key != "Workflow").Select(kv => "\"" + kv.Key + "\"")) +
                   (examples.Count > 0 ? ", or an example: " + string.Join(", ", examples.Keys) : "");
        }
    }
}
