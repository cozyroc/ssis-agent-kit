﻿using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Data.SqlClient;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace SsisKit.Mcp
{
    [McpServerToolType]
    public sealed class SsisTools
    {
        static readonly Dictionary<string, string> Harmless = new Dictionary<string, string>
        {
            { "0xC002915A", " (harmless: the folder already exists)" },
            { "0x80047076", " (harmless: a column is read but not used; drop it from the SELECT to silence it)" },
        };

        /// <summary>The dtexec of the SSIS version that built the .ispac (read from the first package), default 17.</summary>
        static string DtExecFor(string ispac)
        {
            int major = 17;
            try
            {
                using (var z = System.IO.Compression.ZipFile.OpenRead(ispac))
                {
                    var e = z.Entries.FirstOrDefault(x => x.FullName.EndsWith(".dtsx"));
                    if (e != null)
                    {
                        var head = Inspector.Text(e);
                        var m = Regex.Match(head.Length > 4096 ? head.Substring(0, 4096) : head, "LastModifiedProductVersion=\"(\\d+)\\.");
                        if (m.Success) major = int.Parse(m.Groups[1].Value);
                    }
                }
            }
            catch { }
            return @"C:\Program Files\Microsoft SQL Server\" + major + @"0\DTS\Binn\DTExec.exe";
        }

        [McpServerTool(Name = "ssis_review", ReadOnly = true, Idempotent = true)]
        [Description("Read-only review of a built .ispac/.dtsx: flags what validation does not catch (rows dropped by unconnected outputs, unmapped " +
                     "destination columns, flat files without locale 1033, tasks that start in parallel, Execute SQL without a connection, " +
                     "fixed connection strings, unused parameters, ignored errors), then prints a checklist and the spec's requirement lines to tick off. " +
                     "WARN = likely wrong, INFO = check it is intended.")]
        public static CallToolResult Review(
            [Description("Absolute path of the .ispac or .dtsx")] string path,
            [Description("Optional: the requirements file, to list its requirement lines as a checklist")] string spec_path = null)
        {
            try { var (text, warns) = Reviewer.Review(Path.GetFullPath(path), spec_path); return Result(text, warns > 0); }
            catch (Exception e) { return Result("REVIEW FAILED: " + e.Message, true); }
        }

        [McpServerTool(Name = "ssis_doctor", ReadOnly = true, Idempotent = true)]
        [Description("Checks this machine: installed SSIS versions (build targets + dtexec), the OLE DB driver, SQL Server connectivity with " +
                     "Windows authentication and its memory limit. Use it first on a new machine or when a build/run fails for no visible reason.")]
        public static CallToolResult Doctor([Description("SQL Server instance, default localhost")] string server = "localhost")
        {
            var (text, fails) = Diagnostics.Run(server);
            return Result(text, fails > 0);
        }

        [McpServerTool(Name = "ssis_guide", ReadOnly = true, Idempotent = true)]
        [Description("Read this first. How to create, change, diagnose and deploy SSIS projects (SQL Server 2016-2025) in C# with the kit's helpers " +
                     "(compiled by ssis_build): which workflow fits, cheat sheet, complete API reference, recipes, and the gotchas seen in practice. " +
                     "section: 'all' (default, everything you need, ~43 KB), 'workflow', 'api', 'recipes', 'gotchas', an example name for a full Build.cs, " +
                     "or 'source <Name>' for the kit's own code of one helper when the guide does not answer a question.")]
        public static string Guide([Description("all | workflow | api | recipes | gotchas | <example name> | source <Name>")] string section = "all")
        {
            if (section != null && section.Equals("gotchas", StringComparison.OrdinalIgnoreCase)) section = "Rules that break";
            if (section != null && section.Equals("api", StringComparison.OrdinalIgnoreCase)) section = "API";
            return Kit.Guide(section);
        }

        static CallToolResult Result(string text, bool error) =>
            new CallToolResult { Content = new List<ContentBlock> { new TextContentBlock { Text = text } }, IsError = error };

        static readonly Regex BuildFailed = new Regex(@"BUILD FAILED|GENERATOR EXIT CODE|GENERATOR TIMED OUT|SAVE FAILED");

        [McpServerTool(Name = "ssis_build")]
        [Description("Compile your Build.cs (a C# console program: static int Main(string[] args)) together with the kit's helpers (x64, .NET Framework; SSIS 17 / SQL Server 2025 by default, target 2016-2022 for older versions) " +
                     "and run it. Your program builds the project, validates every package and saves the .ispac (proj.Save). " +
                     "Returns compile errors as 'Build.cs(line,col): error ...', or the program output: VALIDATE / WARN / SAVED lines. " +
                     "Success = 'EXIT 0' and a SAVED line. The compiled generator goes to obj\\ next to Build.cs; it runs in Build.cs's folder. " +
                     "Saves round trips: if the build succeeds, it can also run packages with dtexec (run_packages + parameters, same output as ssis_run) " +
                     "and write the .dtproj (dtproj_folder, same as ssis_write_dtproj) in the same call. Builds of the same Build.cs are serialized.")]
        public static CallToolResult Build(
            [Description("Absolute path of your Build.cs")] string source_path,
            [Description("Command-line arguments passed to your program's Main")] string[] args = null,
            [Description("After a successful build, run these packages in order (names with or without .dtsx): the entry points, not children their parents run. " +
                         "[\"*\"] = every package in project order - only when each package is independent and safe to run again")] string[] run_packages = null,
            [Description("Project parameter values for those runs, e.g. {\"RunDate\": \"2025-03-15\", \"OutputFolder\": \"C:\\\\out\"}")] Dictionary<string, string> parameters = null,
            [Description("After a successful build, also write the Visual Studio project into this folder")] string dtproj_folder = null,
            [Description("SQL Server version to build for: 2025 (default), 2022, 2019, 2017 or 2016 - needs that SSIS version installed (ssis_doctor)")] string target = "2025",
            [Description("Kill the generator (and its child processes) after this many seconds")] int timeout_seconds = 300)
        {
            string text;
            try { text = Builder.Build(source_path, args, timeout_seconds, target); }
            catch (Exception e) { text = "BUILD FAILED: " + e.Message; }
            bool failed = BuildFailed.IsMatch(text);
            var saved = Regex.Match(text, @"^SAVED (.+?\.ispac)", RegexOptions.Multiline);
            if (failed || !saved.Success || ((run_packages == null || run_packages.Length == 0) && string.IsNullOrEmpty(dtproj_folder)))
                return Result(text, failed);

            var sb = new StringBuilder(text);
            var ispac = saved.Groups[1].Value.Trim();
            if (run_packages != null && run_packages.Length > 0)
            {
                var names = run_packages.Length == 1 && run_packages[0] == "*" ? Inspector.PackageNames(ispac) : run_packages.ToList();
                foreach (var pkg in names)
                {
                    sb.AppendLine().AppendLine("=== ssis_run " + pkg);
                    sb.AppendLine(RunPackage(ispac, pkg, parameters, false, false, 600, out bool runFailed));
                    failed |= runFailed;
                    if (runFailed) { sb.AppendLine("(stopped: later packages not run)"); break; }
                }
            }
            if (!failed && !string.IsNullOrEmpty(dtproj_folder))
            {
                sb.AppendLine().AppendLine("=== ssis_write_dtproj");
                try
                {
                    var d = DtprojWriter.Write(ispac, Path.GetFullPath(dtproj_folder), "SQLServer" + (target ?? "2025"));
                    sb.Append(d); failed |= d.Contains("INCONSISTENT");
                }
                catch (Exception e) { sb.AppendLine("DTPROJ FAILED: " + e.Message); failed = true; }
            }
            return Result(sb.ToString(), failed);
        }

        /// <summary>dtexec splits a /Set value on ';': quote values that contain ';' or '"'.</summary>
        internal static string SetArg(string name, string value)
        {
            value = value ?? "";
            if (value.IndexOfAny(new[] { ';', '"' }) >= 0) value = "\"" + value.Replace("\"", "\\\"") + "\"";
            return @"\Package.Variables[$Project::" + name + "];" + value;
        }

        [McpServerTool(Name = "ssis_run")]
        [Description("Run (or only validate) one package from an .ispac with dtexec (64-bit, the SSIS version that built the .ispac), setting project parameters, " +
                     "and return one line per error/warning plus 'RESULT SUCCESS|FAILURE (exit n)'. " +
                     "Validation alone does not catch parameter-mapping, truncation or data errors - run every package for real.")]
        public static CallToolResult Run(
            [Description("Absolute path of the .ispac")] string ispac,
            [Description("Package name, with or without .dtsx")] string package,
            [Description("Project parameter values by name, e.g. {\"RunDate\": \"2025-03-15\", \"OutputFolder\": \"C:\\\\out\"}")] Dictionary<string, string> parameters = null,
            [Description("Only validate, do not execute")] bool validate_only = false,
            [Description("Return dtexec's full output instead of the condensed error lines")] bool full_output = false,
            int timeout_seconds = 600)
        {
            var text = RunPackage(ispac, package, parameters, validate_only, full_output, timeout_seconds, out bool failed);
            return Result(text, failed);
        }

        internal static string RunPackage(string ispac, string package, Dictionary<string, string> parameters, bool validate_only, bool full_output,
                                          int timeout_seconds, out bool failedOut)
        {
            failedOut = true;
            ispac = Path.GetFullPath(ispac);
            if (!File.Exists(ispac)) return "RESULT LOAD FAILED: file not found: " + ispac;
            if (!package.EndsWith(".dtsx", StringComparison.OrdinalIgnoreCase)) package += ".dtsx";
            var a = new List<string> { "/Project", ispac, "/Package", package };
            foreach (var kv in parameters ?? new Dictionary<string, string>())
            {
                var name = kv.Key.Trim();
                if (name.StartsWith("$Project::")) name = name.Substring(10);
                a.Add("/Set"); a.Add(SetArg(name, kv.Value));
            }
            if (validate_only) a.Add("/Validate");
            a.Add("/Rep"); a.Add("EW");
            var dtexec = DtExecFor(ispac);
            if (!File.Exists(dtexec)) return "RESULT LOAD FAILED: " + dtexec + " not found - install that SSIS version (ssis_doctor lists what is installed)";
            var sw = Stopwatch.StartNew();
            // stdin from NUL: dtexec 15 (2019) rejects a piped stdin; output via a temp file
            var r = ProcessRunner.RunWithNullStdin(dtexec, string.Join(" ", a.Select(Builder.Quote)), Path.GetDirectoryName(ispac), timeout_seconds);
            var names = new Dictionary<int, string> { { 0, "SUCCESS" }, { 1, "FAILURE" }, { 3, "CANCELLED" }, { 4, "PACKAGE NOT FOUND" }, { 5, "LOAD FAILED" }, { 6, "COMMAND LINE ERROR" } };
            bool failed = r.TimedOut || r.ExitCode != 0;
            if (!r.TimedOut && !names.ContainsKey(r.ExitCode))
            {
                // dtexec itself crashes (access violation) when the package name is not in the project
                names[r.ExitCode] = "DTEXEC CRASHED";
                string pk; try { pk = string.Join(", ", Inspector.PackageNames(ispac)); } catch { pk = "?"; }
                r.Output = "dtexec crashed - most often the package name is not in the project. Packages: " + pk + "\n" + r.Output;
            }
            string tail = r.TimedOut ? "RESULT TIMED OUT after " + timeout_seconds + " s (killed)"
                : string.Format(System.Globalization.CultureInfo.InvariantCulture, "RESULT {0} (exit {1}, {2:0.0} s)", names.TryGetValue(r.ExitCode, out var n) ? n : "EXIT", r.ExitCode, sw.Elapsed.TotalSeconds);
            failedOut = failed;
            if (full_output) return Builder.Trim(r.Output, 30000) + tail;

            var sb = new StringBuilder();
            string cur = null, code = "", src = "";
            int details = 0;
            string desc = null;
            void Emit()
            {
                if (cur != null && desc != null)
                {
                    Harmless.TryGetValue(code, out var note);   // warnings seen in almost every run that need no action
                    sb.AppendLine(cur + " [" + src + "] " + code + " " + desc.Trim() + note); details++;
                }
                cur = null; desc = null;
            }
            foreach (var line in r.Output.Split('\n').Select(l => l.TrimEnd('\r')))
            {
                Match m;
                if ((m = Regex.Match(line, "^(Error|Warning): ")).Success) { Emit(); cur = m.Groups[1].Value.ToUpperInvariant(); }
                else if (Regex.IsMatch(line, "^End (Error|Warning)")) Emit();
                else if (cur != null && desc == null && (m = Regex.Match(line, @"^\s+Code: (0x[0-9A-F]+)")).Success) code = m.Groups[1].Value;
                else if (cur != null && desc == null && (m = Regex.Match(line, @"^\s+Source: (.*)$")).Success) src = m.Groups[1].Value.Trim();
                else if (cur != null && (m = Regex.Match(line, @"^\s+Description: (.*)$")).Success) desc = m.Groups[1].Value.Trim();
                else if (cur != null && desc != null && line.Trim().Length > 0) desc += " " + line.Trim();   // multi-line SQL errors stay whole
                else if ((m = Regex.Match(line, "^DTExec: (.*)$")).Success) { Emit(); sb.AppendLine(m.Groups[1].Value); }
            }
            Emit();
            // a failure without error lines (e.g. a command-line error): the explanation is only in the raw output
            if (failed && details == 0) sb.AppendLine("--- dtexec output ---").Append(Builder.Trim(r.Output, 8000));
            return Builder.Trim(sb.ToString(), 20000) + tail;
        }

        [McpServerTool(Name = "ssis_inspect", ReadOnly = true, Idempotent = true)]
        [Description("Readable outline of an .ispac or .dtsx: project parameters and connections, variables (+expressions), tasks with property expressions, " +
                     "Execute SQL statements, precedence constraints, and each data flow's components, column expressions, aggregates, sort keys, lookups and paths.")]
        public static CallToolResult Inspect(
            [Description("Absolute path of an .ispac or .dtsx")] string path,
            [Description("Only packages whose name contains this text")] string package = null)
        {
            try { return Result(Inspector.Outline(Path.GetFullPath(path), package), false); }
            catch (Exception e) { return Result("INSPECT FAILED: " + e.Message, true); }
        }

        [McpServerTool(Name = "ssis_write_dtproj")]
        [Description("Write a Visual Studio SSIS project folder from an .ispac: <Name>.dtproj (VS 2026/SSDT layout, manifest copied from the .ispac), " +
                     ".database, .sln, and the unpacked .dtsx/.conmgr/Project.params. Prints CONSISTENT when the manifest and the .ispac's files match.")]
        public static CallToolResult WriteDtproj(
            [Description("Absolute path of the .ispac")] string ispac,
            [Description("Project folder to write (created if missing)")] string folder,
            [Description("TargetServerVersion, e.g. SQLServer2019, SQLServer2022, SQLServer2025")] string target = "SQLServer2025")
        {
            try
            {
                var text = DtprojWriter.Write(Path.GetFullPath(ispac), Path.GetFullPath(folder), target);
                return Result(text, text.Contains("INCONSISTENT"));
            }
            catch (Exception e) { return Result("DTPROJ FAILED: " + e.Message, true); }
        }

        // Statements that end the tool's transaction or act outside it. A convenience guard for agents, not a security
        // boundary: the query runs with the caller's Windows identity.
        static readonly Regex Escapes = new Regex(
            @"\b(COMMIT|ROLLBACK|SAVE\s+TRAN\w*|BEGIN\s+DISTRIBUTED|BACKUP|RESTORE|CREATE\s+DATABASE|ALTER\s+DATABASE|DROP\s+DATABASE|DBCC|RECONFIGURE|SHUTDOWN|KILL|" +
            @"xp_\w+|sp_configure|sp_executesql|sp_OA\w+|OPENQUERY|OPENROWSET|OPENDATASOURCE|EXEC(UTE)?\s*\(|EXEC(UTE)?\s+@|EXEC(UTE)?\s+[\w.\[\]]+\s+AT\b)",
            RegexOptions.IgnoreCase);

        [McpServerTool(Name = "sql_query")]
        [Description("Run T-SQL against a SQL Server database (Windows authentication, your own identity) and return the result sets as compact pipe-separated text. " +
                     "For reading schemas (INFORMATION_SCHEMA.COLUMNS) and checking loaded data. Several statements and three-part names (OtherDb.INFORMATION_SCHEMA.COLUMNS) " +
                     "work in one call, so read all the schemas you need at once. The batch runs in a transaction that is rolled back; batches that would end it or act " +
                     "outside it (COMMIT/ROLLBACK, BACKUP/RESTORE, CREATE/ALTER/DROP DATABASE, DBCC, xp_*, dynamic SQL, linked servers) are refused. " +
                     "Use it for reads - it is a guard, not a security boundary.")]
        public static CallToolResult SqlQuery(
            [Description("Database name")] string database,
            [Description("T-SQL batch (no GO)")] string sql,
            [Description("Server, default localhost")] string server = "localhost",
            [Description("Maximum rows returned per result set")] int max_rows = 200)
        {
            var code = Regex.Replace(sql ?? "", @"/\*.*?\*/|--[^\r\n]*", " ", RegexOptions.Singleline);
            var bad = Escapes.Match(code);
            if (bad.Success)
                return Result("REFUSED: '" + bad.Value.Trim() + "' would end or bypass the rolled-back transaction. sql_query is for reads; " +
                              "change data through your packages instead.", true);
            var sb = new StringBuilder();
            bool error = false;
            try
            {
                var cs = new SqlConnectionStringBuilder { DataSource = server, InitialCatalog = database, IntegratedSecurity = true, ConnectTimeout = 15, ApplicationName = "ssis-agent-kit-mcp" };
                using (var cn = new SqlConnection(cs.ConnectionString))
                {
                    cn.InfoMessage += (s, e) => sb.AppendLine("MSG " + e.Message);
                    cn.Open();
                    var tx = cn.BeginTransaction();
                    try
                    {
                        using (var cmd = new SqlCommand(sql, cn, tx) { CommandTimeout = 120 })
                        using (var rd = cmd.ExecuteReader())
                        {
                            do
                            {
                                if (rd.FieldCount == 0) continue;
                                sb.AppendLine(string.Join("|", Enumerable.Range(0, rd.FieldCount).Select(rd.GetName)));
                                int n = 0;
                                while (rd.Read())
                                {
                                    if (++n > max_rows) continue;
                                    sb.AppendLine(string.Join("|", Enumerable.Range(0, rd.FieldCount).Select(i => Cell(rd, i))));
                                }
                                sb.AppendLine("(" + n + " rows" + (n > max_rows ? ", first " + max_rows + " shown" : "") + ")");
                            } while (rd.NextResult());
                            if (rd.RecordsAffected > 0) sb.AppendLine("(" + rd.RecordsAffected + " rows affected - rolled back)");
                        }
                    }
                    catch (SqlException e) { sb.AppendLine("SQL ERROR " + e.Number + ": " + e.Message); error = true; }
                    finally
                    {
                        // check the transaction is still open before rolling back; say so loudly if the batch ended it
                        int open = -1;
                        try { using (var chk = new SqlCommand("SELECT @@TRANCOUNT", cn, tx)) open = Convert.ToInt32(chk.ExecuteScalar()); } catch { }
                        try { tx.Rollback(); }
                        catch (Exception e) { sb.AppendLine("WARNING: rollback failed (" + e.Message + ")"); error = true; }
                        if (open == 0) { sb.AppendLine("WARNING: the batch ended the transaction itself - its changes may have been committed."); error = true; }
                    }
                }
            }
            catch (SqlException e) { sb.AppendLine("SQL ERROR " + e.Number + ": " + e.Message); error = true; }
            catch (Exception e) { sb.AppendLine("ERROR: " + e.Message); error = true; }
            return Result(Builder.Trim(sb.ToString(), 30000), error);
        }

        static string Cell(IDataRecord r, int i)
        {
            if (r.IsDBNull(i)) return "NULL";
            var v = r.GetValue(i);
            if (v is DateTime d) return d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd") : d.ToString("yyyy-MM-dd HH:mm:ss.fff");
            if (v is byte[] b) return "0x" + BitConverter.ToString(b.Take(32).ToArray()).Replace("-", "") + (b.Length > 32 ? "..." : "");
            var s = Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
            return s.Replace("\r", "\\r").Replace("\n", "\\n");
        }
    }
}
