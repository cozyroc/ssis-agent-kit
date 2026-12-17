using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace SsisKit.Mcp
{
    /// <summary>Compiles Build.cs + SsisKit.cs in-process with Roslyn (x64, .NET Framework, the SSIS version of the target) and runs the result.</summary>
    static class Builder
    {
        const string Gac = @"C:\Windows\Microsoft.NET\assembly";
        const string Fw = @"C:\Windows\Microsoft.NET\Framework64\v4.0.30319";

        /// <summary>SQL Server version -> SSIS major version (assemblies v{major}.0.0.0, dtexec in {major}0\DTS\Binn).</summary>
        public static readonly Dictionary<string, int> Targets = new Dictionary<string, int> { { "2016", 13 }, { "2017", 14 }, { "2019", 15 }, { "2022", 16 }, { "2025", 17 } };

        public static bool HasAssemblies(int major) => SsisRefs(major).All(File.Exists);
        public static bool HasDtexec(int major) => File.Exists(@"C:\Program Files\Microsoft SQL Server\" + major + @"0\DTS\Binn\DTExec.exe");

        /// <summary>The target used when none is given: the newest SQL Server version whose SSIS can build and run
        /// (assemblies + dtexec), else the newest that can build, else 2025. Same rule as scripts\targets.ps1.</summary>
        public static string DefaultTarget()
        {
            var newest = Targets.OrderByDescending(kv => kv.Value).ToList();
            return newest.Where(kv => HasAssemblies(kv.Value) && HasDtexec(kv.Value)).Select(kv => kv.Key).FirstOrDefault()
                ?? newest.Where(kv => HasAssemblies(kv.Value)).Select(kv => kv.Key).FirstOrDefault()
                ?? "2025";
        }

        /// <summary>The SSIS major version that built an .ispac (its first package's LastModifiedProductVersion), or null.</summary>
        public static int? MajorOf(string ispac)
        {
            try
            {
                using (var z = System.IO.Compression.ZipFile.OpenRead(ispac))
                {
                    var e = z.Entries.FirstOrDefault(x => x.FullName.EndsWith(".dtsx", StringComparison.OrdinalIgnoreCase));
                    if (e == null) return null;
                    var head = Inspector.Text(e);
                    var m = Regex.Match(head.Length > 4096 ? head.Substring(0, 4096) : head, "LastModifiedProductVersion=\"(\\d+)\\.");
                    return m.Success ? int.Parse(m.Groups[1].Value) : (int?)null;
                }
            }
            catch { return null; }
        }

        /// <summary>The SQL Server version that built an .ispac ("2019"), or null.</summary>
        public static string TargetOf(string ispac)
        {
            var major = MajorOf(ispac);
            return major == null ? null : Targets.Where(kv => kv.Value == major).Select(kv => kv.Key).FirstOrDefault();
        }

        static string[] SsisRefs(int major)
        {
            var v = @"\v4.0_" + major + @".0.0.0__89845dcd8080cc91\";
            return new[]
            {
                Gac + @"\GAC_MSIL\Microsoft.SqlServer.ManagedDTS" + v + "Microsoft.SqlServer.ManagedDTS.dll",
                Gac + @"\GAC_MSIL\Microsoft.SqlServer.DTSPipelineWrap" + v + "Microsoft.SqlServer.DTSPipelineWrap.dll",
                Gac + @"\GAC_64\Microsoft.SqlServer.DTSRuntimeWrap" + v + "Microsoft.SqlServer.DTSRuntimeWrap.dll",
            };
        }
        static readonly string[] FwRefs = { "mscorlib", "System", "System.Core", "System.Xml", "System.Xml.Linq", "System.Data", "System.IO.Compression", "System.IO.Compression.FileSystem", "Microsoft.CSharp" /* 'dynamic' */ };

        static readonly Dictionary<int, List<MetadataReference>> refs = new Dictionary<int, List<MetadataReference>>();
        static List<MetadataReference> References(int major)
        {
            lock (refs)
            {
                if (refs.TryGetValue(major, out var r)) return r;
                var missing = SsisRefs(major).Where(p => !File.Exists(p)).ToList();
                if (missing.Count > 0) throw new InvalidOperationException("SSIS " + major + " assembly missing: " + string.Join(", ", missing) +
                    " - install SSIS for that SQL Server version or pick another target (ssis_doctor lists what is installed)");
                r = SsisRefs(major).Concat(FwRefs.Select(n => Path.Combine(Fw, n + ".dll")))
                    .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToList();
                return refs[major] = r;
            }
        }

        public static string Build(string sourcePath, string[] args, int timeoutSeconds, string target = null)
        {
            if (string.IsNullOrEmpty(target)) target = DefaultTarget();
            if (!Targets.TryGetValue(target, out int major)) return "BUILD FAILED: unknown target '" + target + "' - use one of " + string.Join(", ", Targets.Keys);
            var sb = new StringBuilder();
            sourcePath = Path.GetFullPath(sourcePath);
            if (!File.Exists(sourcePath)) return "BUILD FAILED: file not found: " + sourcePath;
            var dir = Path.GetDirectoryName(sourcePath);
            var objDir = Path.Combine(dir, "obj");
            Directory.CreateDirectory(objDir);
            var name = Path.GetFileNameWithoutExtension(sourcePath);
            var exe = Path.Combine(objDir, name + ".exe");
            var pdb = Path.Combine(objDir, name + ".pdb");

            var po = new CSharpParseOptions(LanguageVersion.Latest);
            var trees = new[]
            {
                CSharpSyntaxTree.ParseText(Kit.KitSource, po, "SsisKit.cs", Encoding.UTF8),
                CSharpSyntaxTree.ParseText(File.ReadAllText(sourcePath), po, sourcePath, Encoding.UTF8),
                CSharpSyntaxTree.ParseText(Utf8Init, po, "SsisKitUtf8Init.cs", Encoding.UTF8),
            };
            var comp = CSharpCompilation.Create(name, trees, References(major),
                new CSharpCompilationOptions(OutputKind.ConsoleApplication, platform: Platform.X64,
                    optimizationLevel: OptimizationLevel.Debug, warningLevel: 4));

            // One build per output exe at a time, across all server instances (Claude, Codex, ...): a second call waits
            // instead of killing the first one's generator or overwriting its exe.
            using (var gate = new Mutex(false, @"Global\ssis-agent-kit-build-" + Hash(exe.ToUpperInvariant())))
            {
                bool owned;
                try { owned = gate.WaitOne(TimeSpan.FromSeconds(Math.Max(1, timeoutSeconds))); }
                catch (AbandonedMutexException) { owned = true; }
                if (!owned) return "BUILD FAILED: another ssis_build of " + sourcePath + " is still running (waited " + timeoutSeconds + " s)";
                try { return BuildLocked(comp, sb, dir, name, exe, pdb, args, timeoutSeconds); }
                finally { gate.ReleaseMutex(); }
            }
        }

        // Generator console output as UTF-8 (the default is the OEM code page, which garbles non-ASCII text).
        // .NET Framework runs module initializers; the attribute type is declared here because net48 lacks it.
        const string Utf8Init = @"
namespace System.Runtime.CompilerServices { [System.AttributeUsage(System.AttributeTargets.Method)] internal sealed class ModuleInitializerAttribute : System.Attribute { } }
internal static class SsisKitUtf8Init
{
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Init() { try { System.Console.OutputEncoding = new System.Text.UTF8Encoding(false); } catch { } }
}";

        static string Hash(string s)
        {
            using (var sha = System.Security.Cryptography.SHA1.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-", "");
        }

        static string BuildLocked(CSharpCompilation comp, StringBuilder sb, string dir, string name, string exe, string pdb, string[] args, int timeoutSeconds)
        {
            // holding the lock, any process still running this exe is a stale leftover (e.g. from build.ps1): stop it
            foreach (var p in Process.GetProcessesByName(name))
                try { if (string.Equals(p.MainModule.FileName, exe, StringComparison.OrdinalIgnoreCase)) ProcessRunner.KillTree(p); } catch { }

            Microsoft.CodeAnalysis.Emit.EmitResult result;
            try
            {
                using (var pe = File.Create(exe))
                using (var pd = File.Create(pdb))
                    result = comp.Emit(pe, pd, options: new Microsoft.CodeAnalysis.Emit.EmitOptions(debugInformationFormat: Microsoft.CodeAnalysis.Emit.DebugInformationFormat.PortablePdb));
            }
            catch (IOException e) { return "BUILD FAILED: cannot write " + exe + ": " + e.Message; }

            if (!result.Success)
            {
                var errors = result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
                foreach (var d in errors.Take(30)) sb.AppendLine(Format(d, dir));
                if (errors.Count > 30) sb.AppendLine("... " + (errors.Count - 30) + " more errors");
                foreach (var h in Hints(errors.Select(d => d.GetMessage()))) sb.AppendLine(h);
                sb.AppendLine("BUILD FAILED (" + errors.Count + " compile errors)");
                return sb.ToString();
            }

            // Each generator runs as its own process. (A warm in-process host was measured: it saved under 0.5 s per build,
            // because most of a build is SSIS serializing each new package, ~1.2 s per package even in a warm process.)
            var psi = new ProcessStartInfo(exe, string.Join(" ", (args ?? new string[0]).Select(Quote)))
            {
                WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            var r = ProcessRunner.Run(psi, timeoutSeconds);
            sb.Append(Trim(r.Output, 24000));
            if (r.TimedOut) sb.AppendLine("GENERATOR TIMED OUT after " + timeoutSeconds + " s (killed)");
            else if (r.ExitCode != 0) sb.AppendLine("GENERATOR EXIT CODE " + r.ExitCode);
            else sb.AppendLine("EXIT 0");
            return sb.ToString();
        }

        /// <summary>Background warm-up at server start: JIT the compiler and load the references (the cold first compile
        /// cost ~13 s), then run a tiny generator so the SSIS and OLE DB binaries are loaded and cached by the OS.
        /// The agent spends its first turns reading the guide and schemas, so its first ssis_build finds everything warm.</summary>
        public static void StartWarmUp()
        {
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    var dir = Path.Combine(Path.GetTempPath(), "ssis-agent-kit-mcp", "warmup-" + Process.GetCurrentProcess().Id);
                    Directory.CreateDirectory(dir);
                    var src = Path.Combine(dir, "Warmup.cs");
                    File.WriteAllText(src, WarmupSource);
                    var target = DefaultTarget();
                    Build(src, new[] { Path.Combine(dir, "out") }, 120, target);
                    try { Directory.Delete(dir, true); } catch { }
                }
                catch { }   // warm-up is best effort
            });
        }

        const string WarmupSource = @"using System; using System.IO;
static class Warmup { static int Main(string[] a) {
  var proj = new SsisProject(""Warmup"");
  proj.Param(""D"", TypeCode.DateTime, new DateTime(2026, 1, 1));
  var cm = proj.OleDb(""Src"", ""localhost"", ""master"");
  var p = proj.Package(""P"");
  p.Var(""N"", 0);
  p.ExprVar(""F"", """", Ssis.PathJoin(Ssis.Str(""C:""), Ssis.Str(""x.csv"")));
  var t = p.SqlTask(""SQL"", cm, ""SELECT 1"");
  var f = p.DataFlow(""DFT"");
  var s = f.Source(""SRC"", cm, ""SELECT 1 AS X"");
  var d = f.Derived(""DER"", s.Out(), new Col(""Y"", ""i4"", ""X + 1""));
  f.RowCount(""CNT"", d.Out(), ""User::N"");
  p.Chain(t, f.Task);
  return proj.Save(Path.Combine(a[0], ""Warmup.ispac""));
} }";

        /// <summary>For "X does not contain a definition for 'M'": where the kit defines M and what to call it on
        /// (same rules as build.ps1).</summary>
        internal static IEnumerable<string> Hints(IEnumerable<string> messages)
        {
            var defs = new Dictionary<string, List<string>>();
            string cls = "";
            foreach (var l in Kit.KitSource.Replace("\r\n", "\n").Split('\n'))
            {
                var c = System.Text.RegularExpressions.Regex.Match(l, @"^\s*public (?:static |sealed |abstract )*(?:class|struct) (\w+)");
                if (c.Success) cls = c.Groups[1].Value;
                var m = System.Text.RegularExpressions.Regex.Match(l, @"^\s*public (?:static )?[\w<>\[\],.]+ (\w+)\s*(?:<[^>]+>)?\((.*?)\)\s*(?:\{|$|=>|where)");
                if (!m.Success) continue;
                string name = m.Groups[1].Value, prms = m.Groups[2].Value;
                var on = System.Text.RegularExpressions.Regex.Match(prms, @"^this ([\w.]+)");
                string target = on.Success ? (on.Groups[1].Value == "IDTSSequence" ? "a package or a container (p, a Sequence, a ForEachFile loop) - not a data flow" : on.Groups[1].Value) : null;
                var hint = target != null ? "called on " + target + ": " + cls + "." + name + "(" + prms + ")"
                                          : "a member of " + cls + " (data-flow helpers are called on f = p.DataFlow(...)): " + name + "(" + prms + ")";
                if (!defs.TryGetValue(name, out var list)) defs[name] = list = new List<string>();
                list.Add(hint);
            }
            var seen = new HashSet<string>();
            foreach (var msg in messages)
            {
                var m = System.Text.RegularExpressions.Regex.Match(msg, @"does not contain a definition for '(\w+)'");
                if (m.Success && defs.TryGetValue(m.Groups[1].Value, out var hints) && seen.Add(m.Groups[1].Value))
                    foreach (var h in hints) yield return "HINT: " + m.Groups[1].Value + " is " + h;
            }
        }

        static string Format(Diagnostic d, string dir)
        {
            var span = d.Location.GetLineSpan();
            var file = span.Path ?? "";
            if (file.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) file = file.Substring(dir.Length).TrimStart('\\');
            return string.Format("{0}({1},{2}): error {3}: {4}", file, span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1, d.Id, d.GetMessage());
        }

        /// <summary>Windows command-line quoting (CommandLineToArgvW rules).</summary>
        public static string Quote(string a)
        {
            if (a == null) return "\"\"";
            if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return a;
            var sb = new StringBuilder("\"");
            int bs = 0;
            foreach (var c in a)
            {
                if (c == '\\') { bs++; continue; }
                if (c == '"') { sb.Append('\\', bs * 2 + 1).Append('"'); bs = 0; continue; }
                sb.Append('\\', bs).Append(c); bs = 0;
            }
            sb.Append('\\', bs * 2).Append('"');
            return sb.ToString();
        }

        public static string Trim(string s, int max)
        {
            if (s.Length <= max) return s;
            return s.Substring(0, max / 4) + "\n... [" + (s.Length - max) + " chars cut] ...\n" + s.Substring(s.Length - max * 3 / 4);
        }
    }

    static class ProcessRunner
    {
        public sealed class Result { public string Output; public int ExitCode; public bool TimedOut; }
        const int MaxCapture = 2 * 1024 * 1024;   // cap captured output as it arrives

        /// <summary>Runs a process with one deadline for execution AND output draining. On timeout the whole tree is killed,
        /// so a grandchild that inherited the output pipes cannot hold the call open.</summary>
        public static Result Run(ProcessStartInfo psi, int timeoutSeconds)
        {
            var output = new StringBuilder();
            var gate = new object();
            var outDone = new ManualResetEventSlim(false);
            var errDone = new ManualResetEventSlim(false);
            var deadline = DateTime.UtcNow.AddSeconds(Math.Max(1, timeoutSeconds));
            bool timedOut;
            using (var p = new Process { StartInfo = psi })
            {
                DataReceivedEventHandler sink(ManualResetEventSlim done) => (s, e) =>
                {
                    if (e.Data == null) { done.Set(); return; }
                    lock (gate) if (output.Length < MaxCapture) output.AppendLine(e.Data);
                };
                p.OutputDataReceived += sink(outDone);
                p.ErrorDataReceived += sink(errDone);
                psi.RedirectStandardInput = true;   // never let a child inherit the MCP stdin pipe
                using (var job = new KillJob())
                {
                    p.Start();
                    job.Add(p);                         // everything it starts joins the job; closing the job kills them all
                    p.StandardInput.Close();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();

                    bool exited = p.WaitForExit(Remaining(deadline));
                    bool drained = exited && outDone.Wait(Remaining(deadline)) && errDone.Wait(Remaining(deadline));
                    timedOut = !exited || !drained;
                    if (timedOut) { job.Terminate(); KillTree(p); }
                }   // job closed: any leftover grandchildren (e.g. holding the output pipes) are killed here
                if (timedOut) { outDone.Wait(2000); errDone.Wait(2000); }
                bool exitedFinal = p.HasExited;
                lock (gate)
                    return new Result
                    {
                        Output = output.ToString() + (output.Length >= MaxCapture ? "... [output capped at 2 MB]\n" : ""),
                        ExitCode = exitedFinal && !timedOut ? p.ExitCode : -1,
                        TimedOut = timedOut,
                    };
            }
        }

        /// <summary>A Windows job object with KILL_ON_JOB_CLOSE: child processes (and theirs) die with it.</summary>
        sealed class KillJob : IDisposable
        {
            [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
            static extern IntPtr CreateJobObject(IntPtr attributes, string name);
            [System.Runtime.InteropServices.DllImport("kernel32.dll")]
            static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref ExtendedLimits info, int length);
            [System.Runtime.InteropServices.DllImport("kernel32.dll")]
            static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
            [System.Runtime.InteropServices.DllImport("kernel32.dll")]
            static extern bool TerminateJobObject(IntPtr job, uint exitCode);
            [System.Runtime.InteropServices.DllImport("kernel32.dll")]
            static extern bool CloseHandle(IntPtr handle);

            [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
            struct BasicLimits { public long PerProcessUserTimeLimit, PerJobUserTimeLimit; public uint LimitFlags; public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize; public uint ActiveProcessLimit; public UIntPtr Affinity; public uint PriorityClass, SchedulingClass; }
            [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
            struct IoCounters { public ulong a, b, c, d, e, f; }
            [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
            struct ExtendedLimits { public BasicLimits Basic; public IoCounters Io; public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed; }

            IntPtr handle;
            public KillJob()
            {
                handle = CreateJobObject(IntPtr.Zero, null);
                var info = new ExtendedLimits();
                info.Basic.LimitFlags = 0x2000;   // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                if (handle != IntPtr.Zero)
                    SetInformationJobObject(handle, 9 /* JobObjectExtendedLimitInformation */, ref info, System.Runtime.InteropServices.Marshal.SizeOf(typeof(ExtendedLimits)));
            }
            public void Add(Process p) { if (handle != IntPtr.Zero) try { AssignProcessToJobObject(handle, p.Handle); } catch { } }
            public bool Add(IntPtr processHandle) { return handle != IntPtr.Zero && AssignProcessToJobObject(handle, processHandle); }
            public void Terminate() { if (handle != IntPtr.Zero) TerminateJobObject(handle, 1); }
            public void Dispose() { if (handle != IntPtr.Zero) { CloseHandle(handle); handle = IntPtr.Zero; } }
        }

        // ------------------------------------------------------------------ stdin = NUL, output to files
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        struct StartupInfo
        {
            public int cb; public string lpReserved, lpDesktop, lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags; public short wShowWindow, cbReserved2;
            public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct ProcessInfo { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct SecurityAttributes { public int nLength; public IntPtr lpSecurityDescriptor; public bool bInheritHandle; }
        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern bool CreateProcess(string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string cwd, ref StartupInfo si, out ProcessInfo pi);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr CreateFile(string name, uint access, uint share, ref SecurityAttributes sa, uint disposition, uint flags, IntPtr template);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out int code);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr h, uint code);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern uint ResumeThread(IntPtr h);

        /// <summary>Runs a console program with stdin from NUL and stdout/stderr to a temp file. dtexec 15 (SQL Server 2019)
        /// fails with "Option ... is not valid" when stdin is a pipe (closed or empty) and blocks when the pipe stays open;
        /// a file/device stdin works for every version. Files instead of pipes also mean nothing can hold the call open.</summary>
        public static Result RunWithNullStdin(string exe, string args, string cwd, int timeoutSeconds)
        {
            var outFile = Path.GetTempFileName();
            var sa = new SecurityAttributes { nLength = System.Runtime.InteropServices.Marshal.SizeOf(typeof(SecurityAttributes)), bInheritHandle = true };
            IntPtr nul = CreateFile("NUL", 0x80000000 /* GENERIC_READ */, 3, ref sa, 3 /* OPEN_EXISTING */, 0, IntPtr.Zero);
            IntPtr outH = CreateFile(outFile, 0x40000000 /* GENERIC_WRITE */, 3, ref sa, 2 /* CREATE_ALWAYS */, 0, IntPtr.Zero);
            try
            {
                var si = new StartupInfo { cb = System.Runtime.InteropServices.Marshal.SizeOf(typeof(StartupInfo)), dwFlags = 0x100 /* STARTF_USESTDHANDLES */,
                                           hStdInput = nul, hStdOutput = outH, hStdError = outH };
                var cmd = new StringBuilder(Builder.Quote(exe) + " " + args);
                // suspended until it is in the job, so nothing it starts can escape the job
                if (!CreateProcess(exe, cmd, IntPtr.Zero, IntPtr.Zero, true, 0x08000000 /* CREATE_NO_WINDOW */ | 0x4 /* CREATE_SUSPENDED */, IntPtr.Zero, cwd, ref si, out var pi))
                    return new Result { Output = "could not start " + exe + " (Win32 error " + System.Runtime.InteropServices.Marshal.GetLastWin32Error() + ")\n", ExitCode = -1 };
                using (var job = new KillJob())
                {
                    string note = job.Add(pi.hProcess) ? "" : "(note: could not put dtexec in a job object - a timeout stops dtexec but not processes it started)\n";
                    ResumeThread(pi.hThread);
                    bool exited = WaitForSingleObject(pi.hProcess, (uint)Math.Max(1000, timeoutSeconds * 1000)) == 0;
                    if (!exited) { job.Terminate(); TerminateProcess(pi.hProcess, 1); WaitForSingleObject(pi.hProcess, 5000); }
                    GetExitCodeProcess(pi.hProcess, out int code);
                    CloseHandle(pi.hThread); CloseHandle(pi.hProcess);
                    CloseHandle(outH); outH = IntPtr.Zero;
                    // read at most MaxCapture bytes: a noisy package must not exhaust the server's memory
                    string text; bool capped;
                    using (var fs = new FileStream(outFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        var buf = new byte[(int)Math.Min(fs.Length, MaxCapture)];
                        int n = 0, r; while (n < buf.Length && (r = fs.Read(buf, n, buf.Length - n)) > 0) n += r;
                        capped = fs.Length > MaxCapture;
                        text = Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage).GetString(buf, 0, n);
                    }
                    return new Result { Output = note + text + (capped ? "\n... [output capped at 2 MB]\n" : ""), ExitCode = exited ? code : -1, TimedOut = !exited };
                }
            }
            finally
            {
                if (outH != IntPtr.Zero) CloseHandle(outH);
                CloseHandle(nul);
                try { File.Delete(outFile); } catch { }
            }
        }

        static int Remaining(DateTime deadline) => Math.Max(0, (int)Math.Min(int.MaxValue, (deadline - DateTime.UtcNow).TotalMilliseconds));

        /// <summary>Kills a process and all its descendants (taskkill /T also finds children of an exited parent).</summary>
        public static void KillTree(Process p)
        {
            try
            {
                using (var tk = Process.Start(new ProcessStartInfo("taskkill.exe", "/T /F /PID " + p.Id)
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true }))
                    tk.WaitForExit(10000);
            }
            catch { }
            try { if (!p.HasExited) p.Kill(); } catch { }
            try { p.WaitForExit(5000); } catch { }
        }
    }
}
