using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SsisKit.Mcp
{
    /// <summary>C# port of scripts/inspect.py.</summary>
    static class Inspector
    {
        static readonly XNamespace D = "www.microsoft.com/SqlServer/Dts";
        static readonly XNamespace SqlTask = "www.microsoft.com/sqlserver/dts/tasks/sqltask";

        static string A(XElement e, string n) => (string)e.Attribute(D + n) ?? (string)e.Attribute(n) ?? "";
        static string Short(string s) => Regex.Replace(s ?? "", @"#\{[^}]*\.Columns\[([^\]]+)\]\}", "[$1]");
        static string OneLine(string s) => Regex.Replace(s ?? "", @"\s+", " ");
        static string Cut(string s, int n) => s.Length > n ? s.Substring(0, n) : s;
        static Dictionary<string, string> Props(XElement e) =>
            e.Elements("properties").Elements("property").GroupBy(p => (string)p.Attribute("name"))
             .ToDictionary(g => g.Key ?? "", g => g.First().Value);

        public static string Outline(string path, string only)
        {
            var o = new StringBuilder();
            if (path.EndsWith(".dtsx", StringComparison.OrdinalIgnoreCase))
            {
                Package(o, path, File.ReadAllBytes(path));
                return o.ToString();
            }
            using (var z = ZipFile.OpenRead(path))
            {
                var pe = z.GetEntry("Project.params");
                if (pe != null)
                {
                    var x = XDocument.Parse(Text(pe));
                    XNamespace S = "www.microsoft.com/SqlServer/SSIS";
                    foreach (var p in x.Descendants(S + "Parameter"))
                    {
                        var props = p.Descendants(S + "Property").ToDictionary(e => (string)e.Attribute(S + "Name"), e => e.Value);
                        props.TryGetValue("Value", out var v); props.TryGetValue("DataType", out var dt);
                        o.AppendLine($"PARAM $Project::{(string)p.Attribute(S + "Name")} = {v}  (TypeCode {dt ?? "?"})");
                    }
                }
                foreach (var e in z.Entries.Where(e => e.FullName.EndsWith(".conmgr")))
                {
                    var m = Regex.Match(Text(e), "DTS:ConnectionString=\"([^\"]*)\"");
                    o.AppendLine($"PROJECT CONN {e.FullName}: {(m.Success ? System.Net.WebUtility.HtmlDecode(m.Groups[1].Value) : "")}");
                }
                foreach (var e in z.Entries.Where(e => e.FullName.EndsWith(".dtsx") && (only == null || Logical(e.FullName).IndexOf(only, StringComparison.OrdinalIgnoreCase) >= 0)))
                    using (var s = e.Open()) using (var ms = new MemoryStream()) { s.CopyTo(ms); Package(o, Logical(e.FullName), ms.ToArray()); }
            }
            return o.ToString();
        }

        /// <summary>Package names in project (manifest) order.</summary>
        internal static List<string> PackageNames(string ispac)
        {
            using (var z = ZipFile.OpenRead(ispac))
            {
                var manifest = Text(z.GetEntry("@Project.manifest"));
                var listed = Regex.Matches(manifest, "SSIS:Package SSIS:Name=\"([^\"]+)\"").Cast<Match>().Select(m => System.Net.WebUtility.HtmlDecode(m.Groups[1].Value)).ToList();
                return listed.Count > 0 ? listed : z.Entries.Where(e => e.FullName.EndsWith(".dtsx")).Select(e => Logical(e.FullName)).ToList();
            }
        }

        /// <summary>.ispac entries are URI-escaped ("Make%20Folder.dtsx"); the manifest and Visual Studio use the logical name.</summary>
        internal static string Logical(string entryName) => Uri.UnescapeDataString(entryName);

        internal static string Text(ZipArchiveEntry e)
        {
            using (var r = new StreamReader(e.Open(), Encoding.UTF8, true)) return r.ReadToEnd();
        }

        static void Package(StringBuilder o, string name, byte[] xml)
        {
            XElement root;
            using (var ms = new MemoryStream(xml)) root = XDocument.Load(ms).Root;
            o.AppendLine().AppendLine("=== " + name + "  DTSID " + A(root, "DTSID"));   // the package ID: compare before/after an in-place change
            foreach (var v in root.Descendants(D + "Variable"))
            {
                if (A(v, "Namespace") != "User") continue;
                var val = v.Element(D + "VariableValue");
                o.AppendLine($"  VAR User::{A(v, "ObjectName")} = {val?.Value}" + (A(v, "EvaluateAsExpression") == "True" ? "   EXPR " + A(v, "Expression") : ""));
            }
            foreach (var cm in root.Descendants(D + "ConnectionManager"))
            {
                if (A(cm, "ObjectName") == "") continue;
                o.AppendLine($"  CONN {A(cm, "ObjectName")} ({A(cm, "CreationName")})");
                foreach (var pe in cm.Elements(D + "PropertyExpression")) o.AppendLine($"    EXPR {A(pe, "Name")} = {pe.Value}");
            }
            foreach (var ex in root.Descendants(D + "Executable"))
            {
                var kind = A(ex, "ExecutableType").Split('.').Last().Split(',')[0];
                o.AppendLine($"  TASK {A(ex, "refId")} [{kind}]");
                foreach (var pe in ex.Elements(D + "PropertyExpression")) o.AppendLine($"    EXPR {A(pe, "Name")} = {pe.Value}");
                var sql = ex.Element(D + "ObjectData")?.Element(SqlTask + "SqlTaskData");
                if (sql != null) o.AppendLine("    SQL " + Cut(OneLine((string)sql.Attribute(SqlTask + "SqlStatementSource")), 160));
                var pipe = ex.Element(D + "ObjectData")?.Element("pipeline");
                if (pipe == null) continue;
                foreach (var c in pipe.Descendants("component"))
                {
                    var props = Props(c);
                    var info = new[] { "SqlCommand", "SqlCommandVariable", "OpenRowset", "VariableName", "AccessMode" }
                        .Where(k => props.TryGetValue(k, out var pv) && pv != "")
                        .Select(k => k + "=" + Cut(props[k].Replace("\r", " ").Replace("\n", " "), 120));
                    o.AppendLine($"    COMP {(string)c.Attribute("name")} <{(string)c.Attribute("componentClassID")}> " + string.Join(" ", info));
                    foreach (var output in c.Descendants("output"))
                    {
                        var oe = Props(output);
                        if (oe.TryGetValue("FriendlyExpression", out var fe) && fe != "") o.AppendLine($"      CASE {(string)output.Attribute("name")}: {fe}");
                        foreach (var col in output.Descendants("outputColumn"))
                        {
                            var cp = Props(col);
                            string dt = (string)col.Attribute("dataType"), len = (string)col.Attribute("length");
                            var t = dt + (len != null && len != "0" ? $"({len})" : "") + (dt == "numeric" ? $"({(string)col.Attribute("precision")},{(string)col.Attribute("scale")})" : "");
                            cp.TryGetValue("FriendlyExpression", out var fx); cp.TryGetValue("Expression", out var ex2);
                            if (!string.IsNullOrEmpty(fx) || !string.IsNullOrEmpty(ex2))
                                o.AppendLine($"      COL {(string)col.Attribute("name")} {t} = {Short(string.IsNullOrEmpty(fx) ? ex2 : fx)}");
                            else if (cp.TryGetValue("AggregationType", out var at))
                            {
                                var kinds = new[] { "GROUP BY", "COUNT", "COUNT(*)", "COUNT DISTINCT", "SUM", "AVG", "MIN", "MAX" };
                                o.AppendLine($"      AGG {(string)col.Attribute("name")} {t} = {(int.TryParse(at, out var k) && k >= 0 && k < kinds.Length ? kinds[k] : at)}");
                            }
                        }
                    }
                    foreach (var col in c.Descendants("inputColumn"))
                    {
                        var cp = Props(col);
                        var cn = (string)col.Attribute("cachedName");
                        if (cp.TryGetValue("FriendlyExpression", out var fx) && fx != "") o.AppendLine($"      COL {cn} (replaced) = {Short(fx)}");
                        if (cp.TryGetValue("NewSortKeyPosition", out var sk) && sk != "0") o.AppendLine($"      SORTKEY {sk} {cn}");
                        if (cp.TryGetValue("JoinToReferenceColumn", out var jr) && jr != "") o.AppendLine($"      JOIN {cn} = ref.{jr}");
                    }
                }
                foreach (var p in pipe.Descendants("path"))
                {
                    var s = ((string)p.Attribute("startId")).Split('\\').Last();
                    var e = ((string)p.Attribute("endId")).Split('\\').Last();
                    var ei = e.IndexOf(".Inputs", StringComparison.Ordinal);
                    o.AppendLine($"    PATH {s.Replace(".Outputs[", " -> [")}  =>  {(ei >= 0 ? e.Substring(0, ei) : e)}");
                }
            }
            foreach (var pc in root.Descendants(D + "PrecedenceConstraint"))
                o.AppendLine($"  FLOW {A(pc, "From")} -> {A(pc, "To")}" + (A(pc, "Expression") != "" ? "  WHEN " + A(pc, "Expression") : ""));
        }
    }

    /// <summary>C# port of scripts/dtproj.py.</summary>
    static class DtprojWriter
    {
        public static string Write(string ispac, string folder, string target)
        {
            string manifest; var files = new List<string>();
            folder = Path.GetFullPath(folder);
            Directory.CreateDirectory(folder);
            using (var z = ZipFile.OpenRead(ispac))
            {
                manifest = Inspector.Text(z.GetEntry("@Project.manifest") ?? throw new InvalidDataException("no @Project.manifest in " + ispac));
                var entries = z.Entries.Where(e => e.FullName.EndsWith(".dtsx") || e.FullName.EndsWith(".conmgr") || e.FullName.EndsWith(".params"))
                               .Select(e => new { e, name = Inspector.Logical(e.FullName) }).ToList();
                foreach (var x in entries) SafePath(folder, x.name);              // validate everything before writing anything
                foreach (var x in entries) { x.e.ExtractToFile(SafePath(folder, x.name), true); files.Add(x.name); }
            }
            var nm = Regex.Match(manifest, "SSIS:Name=\"Name\">([^<]+)<");
            var name = nm.Success ? System.Net.WebUtility.HtmlDecode(nm.Groups[1].Value) : Path.GetFileNameWithoutExtension(ispac);
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Trim('.', ' ').Length == 0)
                throw new InvalidDataException("unsafe project name in the manifest: " + name);
            manifest = Regex.Replace(manifest, @"^\s*<\?xml[^>]*\?>\s*", "");

            var dtproj = $@"<?xml version=""1.0"" encoding=""utf-8""?>
<Project xmlns:xsd=""http://www.w3.org/2001/XMLSchema"" xmlns:xsi=""http://www.w3.org/2001/XMLSchema-instance"">
  <DeploymentModel>Project</DeploymentModel>
  <ProductVersion>17.0.1010.2</ProductVersion>
  <SchemaVersion>9.0.1.0</SchemaVersion>
  <Database>
    <Name>{name}.database</Name>
    <FullPath>{name}.database</FullPath>
  </Database>
  <DataSources />
  <DataSourceViews />
  <DeploymentModelSpecificContent>
    <Manifest>
      {manifest}
    </Manifest>
  </DeploymentModelSpecificContent>
  <ControlFlowParts />
  <Miscellaneous />
  <Configurations>
    <Configuration>
      <Name>Development</Name>
      <Options>
        <OutputPath>bin</OutputPath>
        <ConnectionMappings />
        <ConnectionProviderMappings />
        <ConnectionSecurityMappings />
        <DatabaseStorageLocations />
        <TargetServerVersion>{target}</TargetServerVersion>
        <AzureMode>false</AzureMode>
        <LinkedAzureTenantId />
        <LinkedAzureAccountId />
        <LinkedAzureSSISIR />
        <LinkedAzureStorage />
        <RemoteExecutionFolder />
        <ParameterConfigurationValues />
      </Options>
    </Configuration>
  </Configurations>
</Project>
";
            var utf8 = new UTF8Encoding(false);
            var path = Path.Combine(folder, name + ".dtproj");
            File.WriteAllText(path, dtproj.Replace("\r\n", "\n"), utf8);
            File.WriteAllText(Path.Combine(folder, name + ".database"),
                "<Database xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" " +
                $"xmlns=\"http://schemas.microsoft.com/analysisservices/2003/engine\"><ID>{name}</ID><Name>{name}</Name></Database>\n", utf8);
            var gs = "{" + Uuid5Url("ssis-kit/" + name).ToUpperInvariant() + "}";   // same as dtproj.py: uuid5(NAMESPACE_URL, ...)
            var sln = $"\r\nMicrosoft Visual Studio Solution File, Format Version 12.00\r\n# Visual Studio Version 17\r\nVisualStudioVersion = 17.0.31903.59\r\nMinimumVisualStudioVersion = 10.0.40219.1\r\n" +
                      $"Project(\"{{159641D6-6404-4A2A-AE62-294DE0FE8301}}\") = \"{name}\", \"{name}.dtproj\", \"{gs}\"\r\nEndProject\r\nGlobal\r\n" +
                      "\tGlobalSection(SolutionConfigurationPlatforms) = preSolution\r\n\t\tDevelopment|Default = Development|Default\r\n\tEndGlobalSection\r\n" +
                      $"\tGlobalSection(ProjectConfigurationPlatforms) = postSolution\r\n\t\t{gs}.Development|Default.ActiveCfg = Development\r\n\t\t{gs}.Development|Default.Build.0 = Development\r\n\tEndGlobalSection\r\nEndGlobal\r\n";
            File.WriteAllText(Path.Combine(folder, name + ".sln"), sln, new UTF8Encoding(true));

            // compare the manifest with what the .ispac actually contains (not with older files already in the folder)
            var listed = new HashSet<string>(Regex.Matches(manifest, "SSIS:(?:Package|ConnectionManager) SSIS:Name=\"([^\"]+)\"").Cast<Match>()
                .Select(m => System.Net.WebUtility.HtmlDecode(m.Groups[1].Value)));
            var missing = listed.Where(f => !files.Contains(f)).ToList();
            var extra = files.Where(f => (f.EndsWith(".dtsx") || f.EndsWith(".conmgr")) && !listed.Contains(f)).ToList();
            var o = new StringBuilder($"WROTE {path} ({files.Count} files)\n");
            if (missing.Count > 0 || extra.Count > 0)
                o.AppendLine("INCONSISTENT manifest vs files: missing=[" + string.Join(", ", missing) + "] extra=[" + string.Join(", ", extra) + "]");
            else o.AppendLine("CONSISTENT: manifest lists " + string.Join(", ", listed.OrderBy(x => x, StringComparer.Ordinal)) +
                              (files.Contains("Project.params") ? " (+ Project.params)" : ""));
            return o.ToString();
        }

        /// <summary>folder\name, refusing anything that would land outside folder (absolute paths, "..", ADS colons).</summary>
        static string SafePath(string folder, string name)
        {
            var root = folder.TrimEnd('\\') + "\\";
            var full = Path.GetFullPath(Path.Combine(root, name));
            if (name.Contains(":") || Path.IsPathRooted(name) || !full.StartsWith(root, StringComparison.OrdinalIgnoreCase) || full.Length == root.Length)
                throw new InvalidDataException("refusing to write an .ispac entry outside the project folder: " + name);
            return full;
        }

        /// <summary>RFC 4122 version-5 UUID in the URL namespace (Python's uuid.uuid5(uuid.NAMESPACE_URL, s)).</summary>
        static string Uuid5Url(string s)
        {
            byte[] ns = { 0x6b, 0xa7, 0xb8, 0x11, 0x9d, 0xad, 0x11, 0xd1, 0x80, 0xb4, 0x00, 0xc0, 0x4f, 0xd4, 0x30, 0xc8 };
            byte[] h;
            using (var sha = SHA1.Create()) h = sha.ComputeHash(ns.Concat(Encoding.UTF8.GetBytes(s)).ToArray());
            h[6] = (byte)((h[6] & 0x0F) | 0x50);
            h[8] = (byte)((h[8] & 0x3F) | 0x80);
            var hex = BitConverter.ToString(h, 0, 16).Replace("-", "").ToLowerInvariant();
            return hex.Substring(0, 8) + "-" + hex.Substring(8, 4) + "-" + hex.Substring(12, 4) + "-" + hex.Substring(16, 4) + "-" + hex.Substring(20, 12);
        }
    }
}
