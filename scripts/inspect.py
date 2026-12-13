"""Prints a compact, reviewable outline of every package in an .ispac (or a single .dtsx):
parameters, connections, variables (+expressions), tasks with property expressions, precedence,
and each data flow's components, paths and column expressions. Use it instead of opening the designer.

Usage: python -I inspect.py <Project.ispac | Package.dtsx> [PackageName]
"""
import re, sys, zipfile
import xml.etree.ElementTree as ET

D = "{www.microsoft.com/SqlServer/Dts}"
def a(e, n): return e.get(D + n) or e.get(n) or ""
def short(s): return re.sub(r"#\{[^}]*\.Columns\[([^\]]+)\]\}", r"[\1]", s or "")

# Match complete quoted values, including embedded semicolons and doubled delimiters.
credential = re.compile(
    r"""(?i)(\b(?:password|pwd|access[ _-]?token|sharedaccesskey|accountkey|client[ _-]?secret|"""
    r"""sharedaccesssignature|sas[ _-]?token|api[ _-]?key|token)\s*=\s*)"""
    r"""(?:"(?:[^"]|"")*(?:"|$)|'(?:[^']|'')*(?:'|$)|\{(?:[^}]|}})*(?:}|$)|[^;]*)""")
def redact(value): return credential.sub(r"\1<redacted>", value or "")

def connection(cm):
    return next((redact(a(e, "ConnectionString")) for e in cm.iter() if a(e, "ConnectionString")), "")

def package(name, xml):
    root = ET.fromstring(xml)
    print(f"\n=== {name}  DTSID {a(root, 'DTSID')}")   # the package ID: compare before/after an in-place change
    for v in root.iter(D + "Variable"):
        if a(v, "Namespace") != "User": continue
        val = v.find(D + "VariableValue")
        expr = a(v, "Expression")
        print(f"  VAR User::{a(v,'ObjectName')} = {val.text if val is not None else ''}" + (f"   EXPR {expr}" if a(v, "EvaluateAsExpression") == "True" else ""))
    for cm in root.iter(D + "ConnectionManager"):
        if not a(cm, "ObjectName"): continue
        print(f"  CONN {a(cm,'ObjectName')} ({a(cm,'CreationName')})")
        cs = connection(cm)
        if cs: print(f"    ConnectionString = {cs}")
        for pe in cm.findall(D + "PropertyExpression"):
            key = a(pe, "Name")
            value = pe.text or ""
            if credential.match(key + "=") or credential.search(value): value = "<redacted>"
            print(f"    EXPR {key} = {value}")
    ids = {}
    for ex in root.iter(D + "Executable"):
        if ex is root: continue
        ids[a(ex, "refId")] = a(ex, "ObjectName")
        kind = a(ex, "ExecutableType").split(".")[-1].split(",")[0]
        print(f"  TASK {a(ex,'refId')} [{kind}]")
        for pe in ex.findall(D + "PropertyExpression"): print(f"    EXPR {a(pe,'Name')} = {pe.text}")
        sql = ex.find("./" + D + "ObjectData/{www.microsoft.com/sqlserver/dts/tasks/sqltask}SqlTaskData")
        if sql is not None:
            Q = "{www.microsoft.com/sqlserver/dts/tasks/sqltask}"
            print("    SQL " + re.sub(r"\s+", " ", sql.get(Q + "SqlStatementSource", ""))[:160])
            if sql.get(Q + "ResultType", "ResultSetType_None") != "ResultSetType_None":
                print("    RESULT " + sql.get(Q + "ResultType").replace("ResultSetType_", "") + ": " +
                      ", ".join(f"{b.get(Q + 'ResultName')} -> {b.get(Q + 'DtsVariableName')}" for b in sql.findall(Q + "ResultBinding")))
            for b in sql.findall(Q + "ParameterBinding"):
                print(f"    PARAM ? #{b.get(Q + 'ParameterName')} <- {b.get(Q + 'DtsVariableName')} ({b.get(Q + 'ParameterDirection', 'Input')}, type {b.get(Q + 'DataType')})")
        pipe = ex.find("./" + D + "ObjectData/pipeline")
        if pipe is None: continue
        for c in pipe.iter("component"):
            props = {p.get("name"): (p.text or "") for p in c.findall("./properties/property")}
            info = [f"{k}={re.sub(chr(10)+'|'+chr(13), ' ', props[k])[:120]}" for k in
                    ("SqlCommand", "SqlCommandVariable", "OpenRowset", "VariableName", "AccessMode") if props.get(k)]
            print(f"    COMP {c.get('name')} <{c.get('componentClassID')}> " + " ".join(info))
            for o in c.iter("output"):
                oe = {p.get("name"): p.text for p in o.findall("./properties/property")}
                if oe.get("FriendlyExpression"): print(f"      CASE {o.get('name')}: {oe['FriendlyExpression']}")
                for col in o.iter("outputColumn"):
                    cp = {p.get("name"): p.text for p in col.findall("./properties/property")}
                    t = f"{col.get('dataType')}" + (f"({col.get('length')})" if col.get("length") not in (None, "0") else "") \
                        + (f"({col.get('precision')},{col.get('scale')})" if col.get("dataType") == "numeric" else "")
                    if cp.get("FriendlyExpression") or cp.get("Expression"):
                        print(f"      COL {col.get('name')} {t} = {short(cp.get('FriendlyExpression') or cp.get('Expression'))}")
                    elif cp.get("AggregationType") is not None:
                        kinds = {"0": "GROUP BY", "1": "COUNT", "2": "COUNT(*)", "3": "COUNT DISTINCT", "4": "SUM", "5": "AVG", "6": "MIN", "7": "MAX"}
                        print(f"      AGG {col.get('name')} {t} = {kinds.get(cp['AggregationType'], cp['AggregationType'])}")
            for col in c.iter("inputColumn"):
                cp = {p.get("name"): p.text for p in col.findall("./properties/property")}
                if cp.get("FriendlyExpression"): print(f"      COL {col.get('cachedName')} (replaced) = {short(cp['FriendlyExpression'])}")
                if cp.get("NewSortKeyPosition") not in (None, "0"): print(f"      SORTKEY {cp['NewSortKeyPosition']} {col.get('cachedName')}")
                if cp.get("JoinToReferenceColumn"): print(f"      JOIN {col.get('cachedName')} = ref.{cp['JoinToReferenceColumn']}")
        for p in pipe.iter("path"):
            s = p.get("startId").split("\\")[-1]; e = p.get("endId").split("\\")[-1]
            print(f"    PATH {s.replace('.Outputs[', ' -> [')}  =>  {e.split('.Inputs')[0]}")
    for pc in root.iter(D + "PrecedenceConstraint"):
        on = {"1": "ON FAILURE", "2": "ON COMPLETION"}.get(a(pc, "Value"), "")   # no Value = success
        ev = a(pc, "EvalOp")   # 1 expression only, 2 expression OR constraint, 3 expression AND constraint
        when = f"WHEN {a(pc,'Expression')}" + {"1": " (expression only)", "2": " (or the outcome)"}.get(ev, "") if a(pc, "Expression") else ""
        print(f"  FLOW {a(pc,'From')} -> {a(pc,'To')}  " + "  ".join(x for x in (on, when, "" if a(pc, "LogicalAnd") != "False" else "(any of)") if x))

path = sys.argv[1]; only = sys.argv[2] if len(sys.argv) > 2 else None
if path.lower().endswith(".dtsx"):
    package(path, open(path, "rb").read())
else:
    z = zipfile.ZipFile(path)
    S = "{www.microsoft.com/SqlServer/SSIS}"
    if "Project.params" in z.namelist():
        for p in ET.fromstring(z.read("Project.params")).iter(S + "Parameter"):
            props = {e.get(S + "Name"): e.text or "" for e in p.iter(S + "Property")}
            sensitive = props.get("Sensitive", "").strip().lower() in ("1", "true")
            value = "<redacted>" if sensitive else redact(props.get("Value"))
            print(f"PARAM $Project::{p.get(S + 'Name')} = {value}  (TypeCode {props.get('DataType', '?')})")
    for n in z.namelist():
        if n.endswith(".conmgr"):
            print(f"PROJECT CONN {n}: {connection(ET.fromstring(z.read(n)))}")
    from urllib.parse import unquote  # entries are URI-escaped ("Make%20Folder.dtsx")
    for n in z.namelist():
        if n.endswith(".dtsx") and (not only or only.lower() in unquote(n).lower()): package(unquote(n), z.read(n))
