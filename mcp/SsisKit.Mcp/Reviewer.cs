using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SsisKit.Mcp
{
    /// <summary>Read-only review of an .ispac/.dtsx: what validation does not catch, then a checklist against the spec.
    /// C# twin of scripts/review.py (keep the two in step).</summary>
    static class Reviewer
    {
        static readonly XNamespace D = "www.microsoft.com/SqlServer/Dts";
        static readonly XNamespace Sql = "www.microsoft.com/sqlserver/dts/tasks/sqltask";
        static string A(XElement e, string n) => e == null ? "" : (string)e.Attribute(D + n) ?? (string)e.Attribute(n) ?? "";
        static Dictionary<string, string> Props(XElement e) =>
            e.Elements("properties").Elements("property").GroupBy(p => (string)p.Attribute("name") ?? "").ToDictionary(g => g.Key, g => g.First().Value);

        static readonly HashSet<string> DropIsWarn = new HashSet<string> { "Microsoft.OLEDBSource", "Microsoft.FlatFileSource", "Microsoft.DerivedColumn",
            "Microsoft.Sort", "Microsoft.Aggregate", "Microsoft.MergeJoin", "Microsoft.DataConvert", "Microsoft.UnionAll" };

        public static (string text, int warnings) Review(string path, string specPath)
        {
            var f = new List<(string kind, string where, string text)>();
            if (!string.IsNullOrEmpty(specPath) && !File.Exists(specPath)) { f.Add(("WARN", "spec", "requirements file not found: " + specPath)); specPath = null; }
            if (path.EndsWith(".dtsx", StringComparison.OrdinalIgnoreCase)) Package(f, Path.GetFileName(path), File.ReadAllText(path));
            else
                using (var z = ZipFile.OpenRead(path))
                {
                    var manifest = Inspector.Text(z.GetEntry("@Project.manifest"));
                    var m = Regex.Match(manifest, "SSIS:ProtectionLevel=\"([^\"]+)\"");
                    if (m.Success && m.Groups[1].Value != "DontSaveSensitive")
                        f.Add(("WARN", "project", "ProtectionLevel is " + m.Groups[1].Value + " - use DontSaveSensitive and parameters for secrets"));
                    var pe = z.GetEntry("Project.params");
                    var names = pe == null ? new List<string>() : Regex.Matches(Inspector.Text(pe), "SSIS:Parameter\\s+SSIS:Name=\"([^\"]+)\"").Cast<Match>().Select(x => x.Groups[1].Value).ToList();
                    var bodies = z.Entries.Where(e => e.FullName.EndsWith(".dtsx")).ToDictionary(e => Inspector.Logical(e.FullName), e => Inspector.Text(e));
                    foreach (var p in names)
                        if (!bodies.Values.Any(b => b.Contains("$Project::" + p))) f.Add(("INFO", "project", "parameter $Project::" + p + " is not used by any package"));
                    foreach (var kv in bodies) Package(f, kv.Key, kv.Value);
                }

            var sb = new StringBuilder();
            foreach (var x in f) sb.AppendLine(x.kind + " [" + x.where + "] " + x.text);
            int warns = f.Count(x => x.kind == "WARN");
            sb.AppendLine("REVIEW: " + warns + " warning(s), " + (f.Count - warns) + " note(s)" + (f.Count == 0 ? " - nothing found" : ""));
            sb.AppendLine().AppendLine("Checklist (compare with the spec; ssis_inspect shows the details):");
            foreach (var item in new[] {
                "every required package, parameter (name, type, default) and connection exists",
                "each data flow: source query/filter, every transformation and expression, the destination and its column mapping",
                "rows that must be counted, rejected or dropped go to the right output (nothing silently dropped)",
                "audit/log steps run after the data flow and use the right variables",
                "file outputs: name from the right expression, folder created first, header, delimiter, column order, decimal point",
                "re-runnable: target tables are emptied or merged, files overwritten",
                "every package was run for real with the parameter values the task cares about, and the data was checked" })
                sb.AppendLine(" - " + item);
            if (!string.IsNullOrEmpty(specPath) && File.Exists(specPath))
            {
                var reqs = File.ReadAllLines(specPath).Where(l => Regex.IsMatch(l, @"^\s*(?:[-*]|\d+\.)\s+\S")).ToList();
                if (reqs.Count > 0)
                {
                    sb.AppendLine().AppendLine("Requirements in " + specPath + " (" + reqs.Count + " lines) - tick each against the outline:");
                    foreach (var r in reqs) { var t = Regex.Replace(r, @"^\s*(?:[-*]|\d+\.)\s+", ""); sb.AppendLine("   [ ] " + (t.Length > 160 ? t.Substring(0, 160) : t)); }
                }
            }
            return (sb.ToString(), warns);
        }

        static void Package(List<(string, string, string)> f, string name, string xml)
        {
            var root = XDocument.Parse(xml).Root;
            var pl = A(root, "ProtectionLevel");
            if (pl != "0" && pl != "DontSaveSensitive")
                f.Add(("WARN", name, "ProtectionLevel is " + (pl == "" ? "the default (EncryptSensitiveWithUserKey)" : pl) +
                       " - sensitive values are tied to the user/machine that built it; use DontSaveSensitive and parameters"));
            var pkgLocale = A(root, "LocaleID");
            foreach (var cm in root.Descendants(D + "ConnectionManager").Where(c => A(c, "ObjectName") != ""))
            {
                var inner = cm.Element(D + "ObjectData")?.Element(D + "ConnectionManager");
                if (A(cm, "CreationName") == "FLATFILE")
                {
                    // the connection's own locale wins; without one it inherits the package's (or the machine's) locale
                    var loc = A(inner, "LocaleID"); if (loc == "") loc = pkgLocale;
                    if (loc != "1033")
                        f.Add(("WARN", name, "flat file '" + A(cm, "ObjectName") + "' writes with locale " + (loc == "" ? "of the machine" : loc) +
                               ": outside English locales numbers get decimal commas - set LocaleID 1033"));
                    if (!cm.Elements(D + "PropertyExpression").Any())
                        f.Add(("INFO", name, "flat file '" + A(cm, "ObjectName") + "' has a fixed path (" + A(inner, "ConnectionString") + ") - parameterise it with a property expression if it differs per environment"));
                }
                else if (A(cm, "CreationName").StartsWith("OLEDB") && !cm.Elements(D + "PropertyExpression").Any())
                    f.Add(("INFO", name, "package-level connection '" + A(cm, "ObjectName") + "' has a fixed connection string - project connections (.conmgr) or parameters are easier to change per environment"));
            }
            if (xml.Contains("ScriptTask") || xml.Contains("ScriptComponent"))
                f.Add(("INFO", name, "contains a Script Task/Component - check it is allowed and that its code is in source control"));

            foreach (var c in new[] { root }.Concat(root.Descendants(D + "Executable").Where(x => x.Element(D + "Executables") != null)))
            {
                var kids = c.Element(D + "Executables")?.Elements(D + "Executable").Select(x => A(x, "refId")).ToList();
                if (kids == null) continue;
                var targets = new HashSet<string>((c.Element(D + "PrecedenceConstraints")?.Elements(D + "PrecedenceConstraint") ?? Enumerable.Empty<XElement>()).Select(p => A(p, "To")));
                var roots = kids.Where(k => !targets.Contains(k)).ToList();
                if (roots.Count > 1)
                    f.Add(("INFO", name, (A(c, "refId") == "" ? "package" : A(c, "refId")) + ": " + roots.Count + " tasks have no predecessor and start in parallel: " +
                           string.Join(", ", roots.Select(r => r.Split('\\').Last()))));
            }
            foreach (var ex in root.Descendants(D + "Executable"))
            {
                var sqlt = ex.Element(D + "ObjectData")?.Element(Sql + "SqlTaskData");
                if (sqlt != null && string.IsNullOrEmpty((string)sqlt.Attribute(Sql + "Connection")))
                    f.Add(("WARN", name, "Execute SQL task '" + A(ex, "ObjectName") + "' has no connection"));
                var pipe = ex.Element(D + "ObjectData")?.Element("pipeline");
                if (pipe == null) continue;
                var task = A(ex, "ObjectName");
                var starts = new HashSet<string>(pipe.Descendants("path").Select(p => (string)p.Attribute("startId")));
                foreach (var comp in pipe.Descendants("component"))
                {
                    string cname = (string)comp.Attribute("name"), cls = (string)comp.Attribute("componentClassID") ?? "";
                    var cp = Props(comp);
                    foreach (var o in comp.Descendants("output"))
                    {
                        if ((string)o.Attribute("isErrorOut") == "true" || starts.Contains((string)o.Attribute("refId"))) continue;
                        if (cls == "Microsoft.RowCount" || cls == "Microsoft.Multicast" || cls.EndsWith("Destination") || cls == "Microsoft.OLEDBCommand") continue;
                        var oname = (string)o.Attribute("name");
                        if (cls == "Microsoft.SCD" && (oname == "Unchanged Output" || oname == "Fixed Attribute Output" || oname == "Inferred Member Updates Output")) continue;
                        f.Add((DropIsWarn.Contains(cls) ? "WARN" : "INFO", name, task + " / " + cname + ": rows leaving output '" + oname + "' go nowhere (dropped)"));
                    }
                    if (cls == "Microsoft.Lookup" && cp.TryGetValue("NoMatchBehavior", out var nm) && nm == "0")
                        f.Add(("INFO", name, task + " / " + cname + ": unmatched rows fail the component - redirect them if they are expected"));
                    if (cls == "Microsoft.OLEDBDestination")
                    {
                        var ext = comp.Descendants("externalMetadataColumn").ToDictionary(e => (string)e.Attribute("refId") ?? "", e => (string)e.Attribute("name"));
                        var used = new HashSet<string>(comp.Descendants("inputColumn").Select(c => (string)c.Attribute("externalMetadataColumnId") ?? ""));
                        var missing = ext.Where(kv => !used.Contains(kv.Key)).Select(kv => kv.Value).ToList();
                        if (missing.Count > 0) f.Add(("WARN", name, task + " / " + cname + ": destination column(s) not mapped (they get NULL/defaults): " + string.Join(", ", missing)));
                    }
                    foreach (var col in comp.Descendants("outputColumn"))
                        if ((string)col.Attribute("truncationRowDisposition") == "IgnoreFailure" || (string)col.Attribute("errorRowDisposition") == "IgnoreFailure")
                            f.Add(("INFO", name, task + " / " + cname + "." + (string)col.Attribute("name") + ": errors/truncation are ignored (values become NULL silently)"));
                }
            }
        }
    }
}
