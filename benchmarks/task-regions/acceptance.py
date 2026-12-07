"""Shared acceptance test for the RegionLoad SSIS project (SQL Server 2019). Do not modify.
Usage: acceptance.py --ispac X --dtproj Y --warehouse DB --work-folder DIR   (the cache file is written there)"""
import argparse, collections, decimal, os, re, subprocess, sys, tempfile, zipfile

DTEXEC = r"C:\Program Files\Microsoft SQL Server\150\DTS\Binn\DTExec.exe"
ap = argparse.ArgumentParser()
ap.add_argument("--ispac", required=True); ap.add_argument("--dtproj", required=True)
ap.add_argument("--warehouse", required=True); ap.add_argument("--work-folder", required=True)
a = ap.parse_args()
fails = []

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

def dtexec(package, *sets):
    args = [DTEXEC, "/Project", a.ispac, "/Package", package]
    for s in sets: args += ["/Set", s]
    r = subprocess.run(args, capture_output=True, text=True, errors="replace", stdin=subprocess.DEVNULL)
    lines = r.stdout.splitlines()
    errs, on = [], False   # the Description lines of Error blocks (warnings come first and would hide them)
    for l in lines:
        t = l.strip()
        if t.startswith(("Error:", "Warning:", "Information:", "Progress:")): on = t.startswith("Error:")
        elif on and t.startswith("Description:"): errs.append(t)
    errs = errs[:4] or lines[-8:]
    return r.returncode, " / ".join(x.strip() for x in errs if x.strip())

CACHE_SET = "\\Package.Variables[$Project::CacheFolder];" + os.path.abspath(a.work_folder)
CACHE_FILE = os.path.join(os.path.abspath(a.work_folder), "products.caw")

RESET = """
TRUNCATE TABLE dw.FactSale; TRUNCATE TABLE dw.SaleReject; TRUNCATE TABLE etl.RegionRun; TRUNCATE TABLE src.Sale;
DELETE dim.Product WHERE ProductKey > 140;
UPDATE etl.Region SET Active = CASE WHEN RegionCode IN ('A1', 'B2', 'C3') THEN 1 ELSE 0 END, LastLoadedRows = NULL;
WITH n AS (SELECT TOP 600 ROW_NUMBER() OVER (ORDER BY (SELECT 1)) i FROM sys.all_objects)
INSERT src.Sale SELECT 500000 + i, CHOOSE(i % 5 + 1, 'A1', 'B2', 'C3', 'D4', 'E5'),
  'P' + RIGHT('00' + CAST((i * 7) % 45 + 1 AS varchar(3)), 3), i % 9 + 1, CAST((i * 13) % 200 + 9.99 AS decimal(10,2)),
  DATEADD(day, i % 60, '2026-10-01')
FROM n;"""
CHANGES = """
INSERT dim.Product VALUES (141, 'P041', N'Bikes');
UPDATE etl.Region SET Active = 0 WHERE RegionCode = 'B2';
UPDATE etl.Region SET Active = 1 WHERE RegionCode = 'D4';
UPDATE src.Sale SET Qty = Qty + 10 WHERE SaleID IN (500005, 500010, 500001, 500006);
DELETE src.Sale WHERE SaleID IN (500002, 500007);
INSERT src.Sale VALUES (600001, 'A1', 'P045', 2, 5.50, '2026-12-01'), (600002, 'A1', 'P041', 3, 7.25, '2026-12-01'),
  (600003, 'B2', 'P001', 1, 1.00, '2026-12-01');"""

# --- the expected state, computed independently of SSIS ---------------------------
fact, reject, runs, last = {}, {}, collections.Counter(), {}   # per region: fact rows, reject rows; RegionRun rows; LastLoadedRows

def load_region(code):
    products = dict(l.split("|") for l in sql("SELECT CONCAT(ProductCode, '|', ProductKey) FROM dim.Product"))
    sales = [l.split("|") for l in sql(f"SELECT CONCAT(SaleID, '|', ProductCode, '|', Qty, '|', UnitPrice, '|', CONVERT(char(10), SaleDate, 23)) "
                                       f"FROM src.Sale WHERE RegionCode = '{code}'")]
    fact[code] = {f"{sid}|{code}|{products[pc]}|{(int(q) * decimal.Decimal(up)).quantize(decimal.Decimal('0.01'))}|{d}"
                  for sid, pc, q, up, d in sales if pc in products}
    reject[code] = {f"{sid}|{code}|{pc}" for sid, pc, q, up, d in sales if pc not in products}
    runs[f"{code}|{len(fact[code])}|{len(reject[code])}"] += 1
    last[code] = len(fact[code])

def compare(label, name, exp, got):
    missing, extra = exp - got, got - exp
    check(f"{label}: {name} matches ({sum(exp.values())} rows)", not missing and not extra,
          f"missing {sum(missing.values())}, e.g. {list(missing)[:2]}; unexpected {sum(extra.values())}, e.g. {list(extra)[:2]}")

def verify(label):
    compare(label, "dw.FactSale", collections.Counter(r for s in fact.values() for r in s), collections.Counter(sql(
        "SELECT CONCAT(SaleID, '|', RegionCode, '|', ProductKey, '|', Amount, '|', CONVERT(char(10), SaleDate, 23)) FROM dw.FactSale")))
    compare(label, "dw.SaleReject", collections.Counter(r for s in reject.values() for r in s), collections.Counter(sql(
        "SELECT CONCAT(SaleID, '|', RegionCode, '|', ProductCode) FROM dw.SaleReject")))
    compare(label, "etl.RegionRun", runs, collections.Counter(sql(
        "SELECT CONCAT(RegionCode, '|', RowsLoaded, '|', RowsRejected) FROM etl.RegionRun")))
    want = sorted(f"{c}|{last.get(c, '-')}" for c in ("A1", "B2", "C3", "D4", "E5"))
    got = sorted(sql("SELECT CONCAT(RegionCode, '|', ISNULL(CAST(LastLoadedRows AS varchar(10)), '-')) FROM etl.Region"))
    check(f"{label}: etl.Region.LastLoadedRows {' '.join(want)}", got == want, f"got {got}")

def active():
    return sql("SELECT RegionCode FROM etl.Region WHERE Active = 1 ORDER BY RegionCode")

# --- static checks -------------------------------------------------------
check("ispac exists", os.path.isfile(a.ispac), a.ispac)
check("dtproj exists", os.path.isfile(a.dtproj), a.dtproj)
if fails: sys.exit(1)
z = zipfile.ZipFile(a.ispac); names = z.namelist()
for pk in ("Main.dtsx", "LoadRegion.dtsx"):
    check(f"ispac contains {pk}", pk in names, ", ".join(names))
proj = open(a.dtproj, encoding="utf-8-sig").read()
check("dtproj lists Main.dtsx and LoadRegion.dtsx", "Main.dtsx" in proj and "LoadRegion.dtsx" in proj)
check("dtproj targets SQL Server 2019", "SQLServer2019" in proj)
read = lambda n: z.read(n).decode("utf-8-sig", "replace") if n in names else ""
main, child = read("Main.dtsx"), read("LoadRegion.dtsx")
allx = "\n".join(read(n) for n in names if n.endswith((".dtsx", ".conmgr")))
z.close()   # dtexec needs the .ispac unlocked
check("no Script Task / Script Component", "ScriptTask" not in allx and "ScriptComponent" not in allx)
check("Main.dtsx: a Cache Transform", '"Microsoft.Cache"' in main or "DTSTransform.Cache" in main)
check("Main.dtsx: a Foreach ADO Enumerator", "ForEachADOEnumerator" in main)
check("Main.dtsx: an Execute Package Task running LoadRegion.dtsx", "ExecutePackageTask" in main and "LoadRegion.dtsx" in main)
check("LoadRegion.dtsx: a Lookup in cache connection manager mode",
      '"Microsoft.Lookup"' in child and re.search(r'name="ConnectionType"[^>]*>1<', child) is not None)
check("a Cache connection manager", re.search(r'DTS:CreationName="CACHE"', allx) is not None)
if fails: print(f"{len(fails)} FAILED: " + "; ".join(fails)); sys.exit(1)

# --- runtime ---------------------------------------------------------------
os.makedirs(a.work_folder, exist_ok=True)
if os.path.exists(CACHE_FILE): os.remove(CACHE_FILE)
sql(RESET)

rc, err = dtexec("Main.dtsx", CACHE_SET)
check("run 1 (Main, regions A1 B2 C3) succeeds with the SQL Server 2019 dtexec", rc == 0, f"rc={rc} {err}")
check("run 1: products.caw written to CacheFolder", os.path.isfile(CACHE_FILE), CACHE_FILE)
for c in active(): load_region(c)
verify("run 1")

sql(CHANGES)   # a new product, B2 off, D4 on, changed / removed / new sales (B2's changes must not load)
rc, err = dtexec("Main.dtsx", CACHE_SET)
check("run 2 (Main, regions A1 C3 D4 after changes) succeeds", rc == 0, f"rc={rc} {err}")
for c in active(): load_region(c)
verify("run 2")

rc, err = dtexec("LoadRegion.dtsx", CACHE_SET, "\\Package.Variables[$Package::RegionCode];E5")
check("run 3 (LoadRegion alone, RegionCode E5) succeeds", rc == 0, f"rc={rc} {err}")
load_region("E5")
verify("run 3")

rc, err = dtexec("Main.dtsx", CACHE_SET)
check("run 4 (Main again, nothing changed) succeeds", rc == 0, f"rc={rc} {err}")
for c in active(): load_region(c)
verify("run 4")

print("ALL PASSED" if not fails else f"{len(fails)} FAILED: " + "; ".join(fails))
sys.exit(1 if fails else 0)
