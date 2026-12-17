using System;
using System.Data.SqlClient;
using System.Globalization;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SsisKit.Mcp
{
    /// <summary>ssis_doctor: can this machine build and run SSIS projects? C# twin of scripts/doctor.ps1 (minus the compiler and
    /// Python checks - the server has its own compiler and needs no Python).</summary>
    static class Diagnostics
    {
        public static (string text, int fails) Run(string server)
        {
            var sb = new StringBuilder(); int fails = 0;
            void Report(string level, string what, string detail) { if (level == "FAIL") fails++; sb.AppendLine(string.Format("{0,-4} {1,-26} {2}", level, what, detail)); }
            Report("OK", "SSIS Agent Kit", "MCP server " + Program.KitVersion + " (" + System.AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\') + ")");

            bool any = false;
            var defaultTarget = Builder.DefaultTarget();
            foreach (var kv in Builder.Targets)
            {
                bool asm = Builder.HasAssemblies(kv.Value), dt = Builder.HasDtexec(kv.Value);
                var mark = kv.Key == defaultTarget ? " (default)" : "";
                if (asm && dt) { Report("OK", "SSIS " + kv.Value + " (SQL Server " + kv.Key + ")", "ssis_build target \"" + kv.Key + "\"" + mark + "; dtexec " + kv.Value + "0 x64"); any = true; }
                else if (asm || dt) Report("WARN", "SSIS " + kv.Value + " (SQL Server " + kv.Key + ")", "partial: assemblies=" + asm + " dtexec=" + dt + " - install the SSIS feature of SQL Server " + kv.Key + " to use this target");
            }
            if (!any) Report("FAIL", "SSIS", "no complete SSIS installation (x64 assemblies + dtexec) - install Integration Services from SQL Server setup");

            bool oledb = Registry.ClassesRoot.OpenSubKey("MSOLEDBSQL") != null;
            if (oledb) Report("OK", "MSOLEDBSQL provider", "installed");
            else Report("FAIL", "MSOLEDBSQL provider", "not installed - install \"Microsoft OLE DB Driver for SQL Server\"");

            try
            {
                using (var cn = new SqlConnection("Data Source=" + server + ";Initial Catalog=master;Integrated Security=SSPI;Connect Timeout=5"))
                {
                    cn.Open();
                    using (var cmd = new SqlCommand("SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(32)), (SELECT CAST(value_in_use AS int) FROM sys.configurations WHERE name = 'max server memory (MB)'), " +
                                                    "(SELECT COUNT(*) FROM sys.databases WHERE state_desc = 'ONLINE' AND database_id > 4)", cn))
                    using (var r = cmd.ExecuteReader())
                    {
                        r.Read();
                        Report("OK", "SQL Server " + server, "version " + r.GetString(0) + ", Windows authentication works, " + r.GetInt32(2) + " user databases online");
                        if (r.GetInt32(1) < 2048)
                            Report("WARN", "max server memory", r.GetInt32(1) + " MB - with many databases online SQL Server can fail with 'insufficient system memory'; raise it or take unused databases offline");
                    }
                }
            }
            catch (Exception e)
            {
                // The default localhost is only a guess: builds need no server, and the databases may be on another machine. A server
                // someone named must work. Say what is installed locally (a container or tunnel on localhost has no Windows service).
                bool local = Regex.IsMatch(server ?? "", @"^(localhost|\.|\(local\))$", RegexOptions.IgnoreCase);
                var why = "cannot connect with Windows authentication: " + e.GetBaseException().Message;
                if (local)
                {
                    ServiceController[] all = null;
                    try   // if the services cannot be read, keep the connection error
                    {
                        all = ServiceController.GetServices();
                        var defaultInstance = all.FirstOrDefault(s => s.ServiceName.Equals("MSSQLSERVER", StringComparison.OrdinalIgnoreCase));
                        var named = all.Where(s => s.ServiceName.StartsWith("MSSQL$", StringComparison.OrdinalIgnoreCase)).Select(s => @"localhost\" + s.ServiceName.Substring(6)).ToList();
                        if (defaultInstance == null && named.Count == 0)
                            why = "no local SQL Server instance installed - builds work without one; for packages and sql_query that use a database, pass their server";
                        else if (defaultInstance == null)
                            why = "no default instance on this machine; named instance(s): " + string.Join(", ", named) + " - pass server with one of them";
                        else if (defaultInstance.Status != ServiceControllerStatus.Running)
                            why = "the local SQL Server service (MSSQLSERVER) is " + defaultInstance.Status + " - start it, or pass server <host>";
                    }
                    catch { }
                    finally { if (all != null) foreach (var s in all) s.Dispose(); }
                }
                Report(local ? "WARN" : "FAIL", "SQL Server " + server, why);
            }

            var sep = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
            if (sep != ".") Report("OK", "locale", "decimal separator is '" + sep + "' - the kit writes files with LocaleID 1033; set it yourself on anything built without the kit");
            sb.AppendLine(fails > 0 ? "DOCTOR: " + fails + " problem(s) to fix" : "DOCTOR: ready");
            return (sb.ToString(), fails);
        }
    }
}
