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
@"ssis-agent-kit: create, change, diagnose and deploy SSIS projects in C# with the kit's helpers over the SSIS object model -
SQL Server 2016-2025: ssis_build uses the newest SSIS installed (ssis_doctor marks it) unless target names another. Never open or run Visual Studio / devenv.
Start with ssis_guide (once): it says which workflow fits (new project, change a generated or an existing project, diagnose a
failure, deploy) and what to know first. New project: sql_query for the schemas you touch, one Build.cs (C# console program,
static int Main) from an example, ssis_build until it exits 0 with a SAVED line, ssis_run the entry-point packages with real
parameter values, check the data with sql_query, ssis_write_dtproj if a Visual Studio project is needed.";

        static readonly string Workflow =
@"# SSIS authoring with the ssis-agent-kit MCP tools

You build and change SSIS projects **in C#** with the managed object model, using the kit's helpers, which `ssis_build`
compiles together with your `Build.cs`. **Do not open or run Visual Studio / devenv.** The tools cover validation, running and
project files. The ""Pick the workflow"" section below says which path fits the task (create, change, diagnose, deploy) and what
to know before you start. For a new project, one `Build.cs` is the source of truth: change it and rebuild. A typical two-package
project takes one `Build.cs` of ~100 lines and a few build/run cycles of seconds each; keep going until the entry-point packages
have run successfully. When this guide does not answer something (a signature, what a helper sets), `ssis_guide` with section
""source <Name>"" shows that helper's code; for a component without a helper, call the object model directly in `Build.cs`.

## Workflow (tools)

1. **Read the schemas** you touch: `sql_query` with `SELECT TABLE_SCHEMA,TABLE_NAME,COLUMN_NAME,DATA_TYPE,CHARACTER_MAXIMUM_LENGTH,IS_NULLABLE FROM INFORMATION_SCHEMA.COLUMNS WHERE ...`.
   Destination types decide your Derived Column types (nvarchar -> `wstr(n)`, varchar -> `str(n)`, date -> `dbdate`, money -> `cy`, bigint -> `i8`).
2. **Write `Build.cs`** in your working folder: a console program (`static int Main(string[] args)`) that builds the project and
   ends with `return proj.Save(path) == 0 ? 0 : 2;`. Examples (full source via `ssis_guide` with section = the example name): {EXAMPLES}.
3. **Build + validate**: `ssis_build` with the path of your `Build.cs` (and args for your program). It compiles with the kit's helpers,
   runs your program, which validates every package and saves the `.ispac`. Success = exit 0 + a `SAVED` line.
   Compile errors come back as `Build.cs(line,col): error ...`. Read every `WARN` line - unmapped or mismatched destination columns
   appear there. `VALIDATE x: Failure (n errors)` lists the errors just above it.
4. **Run the entry-point packages for real** with `ssis_run` (ispac, package, parameters as an object, e.g. {""RunDate"":""2025-03-15""});
   children run through their parent. Validation does not catch parameter-mapping, truncation or data errors. Then check the
   data with `sql_query` / the output files: ""Checking a run"" below lists the data checks and the expected-failure tests.
5. **Review** what you built: `ssis_inspect` (tasks, expressions, components, paths) and `ssis_review` (read-only: rows dropped by
   unconnected outputs, unmapped destination columns, flat files without locale 1033, tasks starting in parallel, plus a checklist
   of the spec's requirement lines when you pass `spec_path`).
6. **Project for Visual Studio users**: `ssis_write_dtproj` writes the `.dtproj` (VS 2026/SSDT layout, manifest copied from the .ispac),
   `.database`, `.sln` and unpacks the packages. If a deliverable must be ""the .ispac built from the .dtproj"", ship the generated `.ispac`.

Iterate on steps 3-4 only; they take seconds. **Do steps 3, 4 and 6 in one call**: `ssis_build` with `run_packages` = the entry
points in order (e.g. [""Main""]) and `parameters` runs them after a successful build, and `dtproj_folder` writes the project files
too - one round trip instead of four. It stops at the first failure and says which step failed. [""*""] runs every package in
project order: use it only when each package is independent - a child run on its own gets no values from its parent, and a
package that moves files or truncates tables does that again on every run. Leave `run_packages` out while fixing build errors.
Compile errors on kit calls come with a `HINT:` saying where the method is defined and what to call it on.
Another SQL Server version: `ssis_build` uses the newest SSIS installed; `target` ""2019"" (or 2016/2017/2022/2025) builds with that SSIS version; `ssis_run` picks the matching dtexec.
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
            s = s.Replace("Write the generator in C#, not PowerShell (the pipeline COM API fails under PowerShell 5.1).", "Write the generator in C#.");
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
                 .Replace("`build.ps1 -Target 2019` (or 2016/2017/2022/2025)", "`ssis_build` with `target` \"2019\" (or 2016/2017/2022/2025)")
                 .Replace("`run.ps1` then picks", "`ssis_run` then picks")
                 .Replace("`doctor.ps1` lists them", "`ssis_doctor` lists them")
                 .Replace("`-Dtproj` writes", "`ssis_write_dtproj` writes")
                 .Replace("(`run.ps1` picks", "(`ssis_run` picks")
                 .Replace("(`run.ps1`)", "(`ssis_run`)")
                 .Replace("(`run.ps1` marks them)", "(`ssis_run` marks them)")
                 .Replace("`inspect.py` prints", "`ssis_inspect` prints")
                 .Replace("// then -Dtproj / dtproj.py for the project files", "// then ssis_write_dtproj for the project files")
                 .Replace("with `inspect.py`", "with `ssis_inspect`")
                 .Replace("`inspect.py` on the new", "`ssis_inspect` on the new")
                 .Replace("line of `inspect.py`", "line of `ssis_inspect`")
                 .Replace("(compare `inspect.py` before", "(compare `ssis_inspect` before")
                 .Replace("`python -I <kit>/scripts/inspect.py <.dtsx or .ispac>` lists", "`ssis_inspect` (a .dtsx or .ispac) lists");
            // the skill's pointers to its ref/ modules: in the guide those are the "Module: ..." sections
            s = Regex.Replace(s, @"`?(<kit>/)?ref/[a-z-]+\.md`?", "the matching \"Module\" section");
            s = Regex.Replace(s, @"`<kit>/examples/(\w+)/Build\.cs`", "the `$1` example (ssis_guide section \"$1\")");
            return s;
        }

        /// <summary>The kit's own code for one helper: every declaration of that name in SsisKit.cs with its doc comment and body.</summary>
        public static string Source(string name)
        {
            if (!Regex.IsMatch(name ?? "", @"^[A-Za-z_]\w*$"))
                return "Use section \"source <Name>\" with one helper, type or method name, e.g. \"source Lookup\" or \"source Open\".";
            var src = (KitSource ?? "").Replace("\r\n", "\n").Split('\n');
            var decl = new Regex(@"^\s*(public|internal|static|protected|private)\b[^;={}()]*?\b" + name + @"\b\s*(\(|<|$|\{|:)");
            var sb = new StringBuilder();
            int found = 0;
            for (int i = 0; i < src.Length && found < 8; i++)
            {
                if (!decl.IsMatch(src[i])) continue;
                int start = i;
                while (start > 0 && src[start - 1].TrimStart().StartsWith("///")) start--;
                int depth = 0, end = i; bool opened = false;
                for (int j = i; j < src.Length; j++)
                {
                    foreach (char ch in src[j]) { if (ch == '{') { depth++; opened = true; } else if (ch == '}') depth--; }
                    end = j;
                    if (opened && depth <= 0) break;
                    if (!opened && src[j].TrimEnd().EndsWith(";")) break;   // expression-bodied member
                }
                bool cut = end - start > 120;
                if (cut) end = start + 120;
                sb.Append("// SsisKit.cs line ").Append(start + 1).Append('\n');
                for (int j = start; j <= end; j++) sb.Append(src[j]).Append('\n');
                if (cut) sb.Append("// ... (cut at 120 lines; ask for a member of it by name)\n");
                sb.Append('\n');
                found++; i = end;
            }
            return found > 0 ? sb.ToString() : "No declaration named '" + name + "' in SsisKit.cs. The API section lists the helpers.";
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
            if (section.StartsWith("source", StringComparison.OrdinalIgnoreCase)) return Source(section.Substring(6).Trim());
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
