using System;
using System.Data.SqlClient;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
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

            const string gac = @"C:\Windows\Microsoft.NET\assembly";
            bool any = false;
            foreach (var kv in Builder.Targets)
            {
                var v = @"\v4.0_" + kv.Value + @".0.0.0__89845dcd8080cc91";
                bool asm = Directory.Exists(gac + @"\GAC_MSIL\Microsoft.SqlServer.ManagedDTS" + v) && Directory.Exists(gac + @"\GAC_MSIL\Microsoft.SqlServer.DTSPipelineWrap" + v)
                           && Directory.Exists(gac + @"\GAC_64\Microsoft.SqlServer.DTSRuntimeWrap" + v);
                bool dt = File.Exists(@"C:\Program Files\Microsoft SQL Server\" + kv.Value + @"0\DTS\Binn\DTExec.exe");
                if (asm && dt) { Report("OK", "SSIS " + kv.Value + " (SQL Server " + kv.Key + ")", "ssis_build target \"" + kv.Key + "\"; dtexec " + kv.Value + "0 x64"); any = true; }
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
            catch (Exception e) { Report("FAIL", "SQL Server " + server, "cannot connect with Windows authentication: " + e.GetBaseException().Message); }

            var sep = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
            if (sep != ".") Report("OK", "locale", "decimal separator is '" + sep + "' - the kit writes files with LocaleID 1033; set it yourself on anything built without the kit");
            sb.AppendLine(fails > 0 ? "DOCTOR: " + fails + " problem(s) to fix" : "DOCTOR: ready");
            return (sb.ToString(), fails);
        }
    }
}
