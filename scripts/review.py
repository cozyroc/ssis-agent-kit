"""Read-only review of an .ispac (or .dtsx): flags what validation does not catch, then prints a checklist to
compare the project against its spec. It never changes anything.

Usage: python -I review.py <Project.ispac | Package.dtsx> [spec.md]
Findings: WARN = likely wrong; INFO = check that it is intended. Exit code 1 when there is at least one WARN.
"""
import re, sys, zipfile
import xml.etree.ElementTree as ET
from urllib.parse import unquote

D = "{www.microsoft.com/SqlServer/Dts}"
SQL = "{www.microsoft.com/sqlserver/dts/tasks/sqltask}"
def a(e, n): return e.get(D + n) or e.get(n) or ""
findings = []
def warn(where, text): findings.append(("WARN", where, text))
def info(where, text): findings.append(("INFO", where, text))

def props(e): return {p.get("name"): (p.text or "") for p in e.findall("./properties/property")}

def review_package(name, xml):
    root = ET.fromstring(xml)
    pl = a(root, "ProtectionLevel")
    if pl not in ("0", "DontSaveSensitive"):
        warn(name, f"ProtectionLevel is {pl or 'the default (EncryptSensitiveWithUserKey)'} - sensitive values are tied to the user/machine that built it; use DontSaveSensitive and parameters")
    pkg_locale = a(root, "LocaleID")
    conns = {}
    for cm in root.iter(D + "ConnectionManager"):
        if not a(cm, "ObjectName"): continue
        conns[a(cm, "DTSID")] = a(cm, "ObjectName")
        inner = cm.find(f"./{D}ObjectData/{D}ConnectionManager")
        if a(cm, "CreationName") == "FLATFILE":
            # the connection's own locale wins; without one it inherits the package's (or the machine's) locale
            loc = (a(inner, "LocaleID") if inner is not None else "") or pkg_locale
            if loc != "1033":
                warn(name, f"flat file '{a(cm, 'ObjectName')}' writes with locale {loc or 'of the machine'}: outside English locales numbers get decimal commas - set LocaleID 1033")
            if not cm.findall(D + "PropertyExpression"):
                info(name, f"flat file '{a(cm, 'ObjectName')}' has a fixed path ({a(inner, 'ConnectionString') if inner is not None else '?'}) - parameterise it with a property expression if it differs per environment")
        elif a(cm, "CreationName").startswith("OLEDB") and not cm.findall(D + "PropertyExpression"):
            info(name, f"package-level connection '{a(cm, 'ObjectName')}' has a fixed connection string - project connections (.conmgr) or parameters are easier to change per environment")
    if "ScriptTask" in xml.decode("utf-8", "replace") or "ScriptComponent" in xml.decode("utf-8", "replace"):
        info(name, "contains a Script Task/Component - check it is allowed and that its code is in source control")

    # control flow: parallel roots, Execute SQL without a connection
    def containers(e):
        yield e
        for x in e.iter(D + "Executable"):
            if x is not e and x.find(D + "Executables") is not None: yield x
    for c in containers(root):
        execs = c.find(D + "Executables")
        if execs is None: continue
        kids = [a(x, "refId") for x in execs.findall(D + "Executable")]
        pcs = c.find(D + "PrecedenceConstraints")
        targets = {a(p, "To") for p in (pcs.findall(D + "PrecedenceConstraint") if pcs is not None else [])}
        roots = [k for k in kids if k not in targets]
        if len(roots) > 1:
            info(name, f"{a(c, 'refId') or 'package'}: {len(roots)} tasks have no predecessor and start in parallel: " + ", ".join(r.split('\\')[-1] for r in roots))
    for ex in root.iter(D + "Executable"):
        sqlt = ex.find(f"./{D}ObjectData/{SQL}SqlTaskData")
        if sqlt is not None and not sqlt.get(SQL + "Connection"):
            warn(name, f"Execute SQL task '{a(ex, 'ObjectName')}' has no connection")

    # data flows
    for ex in root.iter(D + "Executable"):
        pipe = ex.find(f"./{D}ObjectData/pipeline")
        if pipe is None: continue
        task = a(ex, "ObjectName")
        starts = {p.get("startId") for p in pipe.iter("path")}
        for comp in pipe.iter("component"):
            cname, cls, cp = comp.get("name"), comp.get("componentClassID") or "", props(comp)
            for o in comp.iter("output"):
                if o.get("isErrorOut") == "true" or o.get("refId") in starts: continue
                if cls in ("Microsoft.RowCount", "Microsoft.Multicast") or not list(o.iter("outputColumn")) and cls.endswith("Destination"): continue
                if cls.endswith("Destination") or cls == "Microsoft.OLEDBCommand": continue
                if cls == "Microsoft.SCD" and o.get("name") in ("Unchanged Output", "Fixed Attribute Output", "Inferred Member Updates Output"): continue
                kind = "WARN" if cls in ("Microsoft.OLEDBSource", "Microsoft.FlatFileSource", "Microsoft.DerivedColumn", "Microsoft.Sort",
                                         "Microsoft.Aggregate", "Microsoft.MergeJoin", "Microsoft.DataConvert", "Microsoft.UnionAll") else "INFO"
                findings.append((kind, name, f"{task} / {cname}: rows leaving output '{o.get('name')}' go nowhere (dropped)"))
            if cls == "Microsoft.Lookup" and cp.get("NoMatchBehavior") == "0":
                info(name, f"{task} / {cname}: unmatched rows fail the component - redirect them if they are expected")
            if cls == "Microsoft.OLEDBDestination":
                ext = {e.get("refId"): e.get("name") for e in comp.iter("externalMetadataColumn")}
                used = {c.get("externalMetadataColumnId") for c in comp.iter("inputColumn")}
                missing = [n for r, n in ext.items() if r not in used]
                if missing: warn(name, f"{task} / {cname}: destination column(s) not mapped (they get NULL/defaults): " + ", ".join(missing))
            for col in comp.iter("outputColumn"):
                if col.get("truncationRowDisposition") == "IgnoreFailure" or col.get("errorRowDisposition") == "IgnoreFailure":
                    info(name, f"{task} / {cname}.{col.get('name')}: errors/truncation are ignored (values become NULL silently)")

def main():
    path = sys.argv[1]
    spec = sys.argv[2] if len(sys.argv) > 2 else None
    if spec and not __import__("os").path.exists(spec):
        warn("spec", f"requirements file not found: {spec}"); spec = None
    if path.lower().endswith(".dtsx"):
        review_package(path, open(path, "rb").read())
    else:
        z = zipfile.ZipFile(path)
        manifest = z.read("@Project.manifest").decode("utf-8-sig")
        m = re.search(r'SSIS:ProtectionLevel="([^"]+)"', manifest)
        if m and m.group(1) != "DontSaveSensitive":
            warn("project", f"ProtectionLevel is {m.group(1)} - use DontSaveSensitive and parameters for secrets")
        params = z.read("Project.params").decode("utf-8-sig") if "Project.params" in z.namelist() else ""
        names = re.findall(r'SSIS:Parameter\s+SSIS:Name="([^"]+)"', params)
        bodies = {unquote(n): z.read(n) for n in z.namelist() if n.endswith(".dtsx")}
        for p in names:
            if not any(("$Project::" + p).encode() in b for b in bodies.values()):
                info("project", f"parameter $Project::{p} is not used by any package")
        for n, b in bodies.items(): review_package(n, b)
    warns = sum(1 for f in findings if f[0] == "WARN")
    for kind, where, text in findings: print(f"{kind} [{where}] {text}")
    print(f"REVIEW: {warns} warning(s), {len(findings) - warns} note(s)" + ("" if findings else " - nothing found"))
    print("\nChecklist (compare with the spec; ssis_inspect / inspect.py shows the details):")
    for item in ["every required package, parameter (name, type, default) and connection exists",
                 "each data flow: source query/filter, every transformation and expression, the destination and its column mapping",
                 "rows that must be counted, rejected or dropped go to the right output (nothing silently dropped)",
                 "audit/log steps run after the data flow and use the right variables",
                 "file outputs: name from the right expression, folder created first, header, delimiter, column order, decimal point",
                 "re-runnable: target tables are emptied or merged, files overwritten",
                 "every package was run for real with the parameter values the task cares about, and the data was checked"]:
        print(" - " + item)
    if spec:
        reqs = [l.strip() for l in open(spec, encoding="utf-8-sig") if re.match(r"\s*(?:[-*]|\d+\.)\s+\S", l)]
        if reqs:
            print(f"\nRequirements in {spec} ({len(reqs)} lines) - tick each against the outline:")
            for r in reqs: print("   [ ] " + re.sub(r"^\s*(?:[-*]|\d+\.)\s+", "", r)[:160])
    sys.exit(1 if warns else 0)

main()
