"""Shared acceptance test for the OrderMart change request. Do not modify.
Usage: acceptance.py --ispac X --dtproj Y --warehouse DB --work-folder DIR   (the export is written there)"""
import argparse, decimal, os, re, subprocess, sys, tempfile, zipfile

DTEXEC = r"C:\Program Files\Microsoft SQL Server\170\DTS\Binn\DTExec.exe"
ap = argparse.ArgumentParser()
ap.add_argument("--ispac", required=True); ap.add_argument("--dtproj", required=True)
ap.add_argument("--warehouse", required=True); ap.add_argument("--work-folder", required=True)
a = ap.parse_args()
fails = []

# what the starting project had: package IDs, and the tasks and components that must keep their names
KEEP = {
    "LoadFactSales.dtsx": ("{960A9F44-3D66-467C-BAEA-98580471AE53}", ["SQL Truncate fact", "DFT Load sales", "SQL Log run"],
                           ["SRC Orders", "DER Types", "CNT Loaded", "DST FactSales"]),
    "ExportDaily.dtsx": ("{E577EF14-348B-489A-AC1F-24A81C63621D}", ["FST Export folder", "DFT Export daily", "SQL Log run"],
                         ["SRC Daily totals", "DER Day text", "SRT Day", "CNT Exported", "FF Daily"]),
}

def check(name, ok, detail=""):
    print(("PASS " if ok else "FAIL ") + name + (f"  [{detail}]" if detail and not ok else ""))
    if not ok: fails.append(name)

def sql(q):
    fd, out = tempfile.mkstemp(suffix=".txt"); os.close(fd)
    try:
        r = subprocess.run(["sqlcmd", "-S", "localhost", "-E", "-b", "-d", a.warehouse, "-h", "-1", "-W", "-s", "|", "-u", "-o", out,
                            "-Q", "SET NOCOUNT ON; " + q], capture_output=True, stdin=subprocess.DEVNULL)
        raw = open(out, "rb").read()
    finally:
        os.remove(out)
    text = raw.decode("utf-16") if raw[:2] in (b"\xff\xfe", b"\xfe\xff") else raw.decode("utf-8", "replace")
    if r.returncode: raise RuntimeError(text + r.stdout.decode("utf-8", "replace") + r.stderr.decode("utf-8", "replace"))
    return [l for l in text.splitlines() if l.strip()]

def dtexec(pkg, **params):
    cmd = [DTEXEC, "/Project", a.ispac, "/Package", pkg]
    for k, v in params.items(): cmd += ["/Set", f"\\Package.Variables[$Project::{k}];{v}"]
    r = subprocess.run(cmd, capture_output=True, text=True, errors="replace", stdin=subprocess.DEVNULL)
    errs, on = [], False   # the Description lines of Error blocks (warnings come first and would hide them)
    for l in r.stdout.splitlines():
        t = l.strip()
        if t.startswith(("Error:", "Warning:", "Information:", "Progress:")): on = t.startswith("Error:")
        elif on and t.startswith("Description:"): errs.append(t)
    return r.returncode, " / ".join((errs[:4] or r.stdout.splitlines()[-8:]))

CHANNEL = "CASE ChannelCode WHEN 'W' THEN 'Web' WHEN 'S' THEN 'Store' WHEN 'P' THEN 'Phone' ELSE 'Unknown' END"
def fact_diff(min_amount):
    exp = (f"SELECT OrderID, CustomerID, CAST(OrderDate AS date) OrderDate, CAST(Amount AS decimal(19,4)) Amount, {CHANNEL} Channel "
           f"FROM src.Orders WHERE Amount >= {min_amount}")
    return sql(f"SELECT CONCAT((SELECT COUNT(*) FROM ({exp} EXCEPT SELECT OrderID, CustomerID, OrderDate, Amount, Channel FROM dw.FactSales) x), '|', "
               f"(SELECT COUNT(*) FROM (SELECT OrderID, CustomerID, OrderDate, Amount, Channel FROM dw.FactSales EXCEPT {exp}) y))")[0]

def last_log():
    return sql("SELECT TOP 1 CONCAT(PackageName, '|', RowsLoaded, '|', ISNULL(CAST(RowsSkipped AS varchar(12)), 'NULL')) FROM etl.RunLog ORDER BY RunID DESC")

# --- static checks -------------------------------------------------------
check("ispac exists", os.path.isfile(a.ispac), a.ispac)
check("dtproj exists", os.path.isfile(a.dtproj), a.dtproj)
if fails: sys.exit(1)
z = zipfile.ZipFile(a.ispac); names = z.namelist()
proj = open(a.dtproj, encoding="utf-8-sig").read()
params = z.read("Project.params").decode("utf-8-sig", "replace") if "Project.params" in names else ""
for pkg, (pid, tasks, comps) in KEEP.items():
    x = z.read(pkg).decode("utf-8-sig", "replace") if pkg in names else ""
    check(f"ispac contains {pkg}, listed in the dtproj", bool(x) and pkg in proj, ", ".join(names))
    root = re.search(r"<DTS:Executable\b[^>]*>", x)
    check(f"{pkg} keeps its package ID {pid}", root is not None and f'DTS:DTSID="{pid}"' in root.group(0),
          root.group(0)[:300] if root else "no package element")
    objs = set(re.findall(r'DTS:ObjectName="([^"]+)"', x)); cs = set(re.findall(r'<component\b[^>]*\bname="([^"]+)"', x))
    lost = [t for t in tasks if t not in objs] + [c for c in comps if c not in cs]
    check(f"{pkg} keeps the names of its tasks and components", not lost, f"missing: {lost}")
allx = "\n".join(z.read(n).decode("utf-8-sig", "replace") for n in names if n.endswith(".dtsx"))
z.close()   # dtexec needs the .ispac unlocked
check("no Script Task / Script Component", "ScriptTask" not in allx and "ScriptComponent" not in allx)
m = re.search(r'<SSIS:Parameter\s+SSIS:Name="MinAmount">(.*?)</SSIS:Parameter>', params, re.S)
check("project parameter MinAmount, Int32, default 0",
      m is not None and re.search(r'SSIS:Name="DataType">9<', m.group(1)) is not None and re.search(r'SSIS:Name="Value">0<', m.group(1)) is not None,
      m.group(1)[:400] if m else "not found")
check("parameters RunDate and ExportFolder are still there", all(f'SSIS:Name="{p}"' in params for p in ("RunDate", "ExportFolder")))

# --- runtime ---------------------------------------------------------------
sql("TRUNCATE TABLE dw.FactSales; TRUNCATE TABLE etl.RunLog;")
total = int(sql("SELECT COUNT(*) FROM src.Orders")[0])

rc, err = dtexec("LoadFactSales.dtsx")
check("LoadFactSales (default MinAmount) succeeds", rc == 0, f"rc={rc} {err}")
check("FactSales has every order with its Channel", fact_diff(0) == "0|0", f"missing|unexpected = {fact_diff(0)}")
check(f"RunLog: LoadFactSales|{total}|0", last_log() == [f"LoadFactSales|{total}|0"], f"got {last_log()}")

os.makedirs(a.work_folder, exist_ok=True)
out = os.path.join(a.work_folder, "Daily_202611.csv")
if os.path.exists(out): os.remove(out)
rc, err = dtexec("ExportDaily.dtsx", RunDate="2026-11-30", ExportFolder=a.work_folder)
check("ExportDaily (November 2026) succeeds", rc == 0, f"rc={rc} {err}")
want = [l.split("|") for l in sql("SELECT CONCAT(CONVERT(char(10), OrderDate, 23), '|', COUNT(*), '|', SUM(Amount)) FROM dw.FactSales "
                                   "WHERE OrderDate >= '2026-11-01' AND OrderDate < '2026-12-01' GROUP BY OrderDate ORDER BY OrderDate")]
got = open(out, encoding="cp1252").read().splitlines() if os.path.exists(out) else []
ok = bool(got) and got[0] == "Day,Orders,Amount" and len(got) - 1 == len(want)
bad = []
for w, g in zip(want, got[1:]):
    f = g.split(",")
    try: same = len(f) == 3 and f[0] == w[0] and int(f[1]) == int(w[1]) and decimal.Decimal(f[2]) == decimal.Decimal(w[2])
    except Exception: same = False
    if not same: bad.append((g, w))
check("Daily_202611.csv: Day as yyyy-MM-dd, one line per day, counts and amounts unchanged", ok and not bad,
      f"{len(got)} lines; first differences {bad[:2]}" if got else "no file")

rc, err = dtexec("LoadFactSales.dtsx", MinAmount="250")
check("LoadFactSales with MinAmount = 250 succeeds", rc == 0, f"rc={rc} {err}")
check("FactSales has only the orders >= 250", fact_diff(250) == "0|0", f"missing|unexpected = {fact_diff(250)}")
kept = int(sql("SELECT COUNT(*) FROM src.Orders WHERE Amount >= 250")[0])
check(f"RunLog: LoadFactSales|{kept}|{total - kept}", last_log() == [f"LoadFactSales|{kept}|{total - kept}"], f"got {last_log()}")

print("ALL PASSED" if not fails else f"{len(fails)} FAILED: " + "; ".join(fails))
sys.exit(1 if fails else 0)
