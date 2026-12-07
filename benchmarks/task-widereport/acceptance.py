"""Shared acceptance test for the WideReport SSIS project (SQL Server 2025). Do not modify.
Usage: acceptance.py --ispac X --dtproj Y --warehouse DB --work-folder DIR   (the report files are written there)"""
import argparse, collections, decimal, os, subprocess, sys, tempfile, zipfile

DTEXEC = r"C:\Program Files\Microsoft SQL Server\170\DTS\Binn\DTExec.exe"
YEARS = range(2022, 2027)
ap = argparse.ArgumentParser()
ap.add_argument("--ispac", required=True); ap.add_argument("--dtproj", required=True)
ap.add_argument("--warehouse", required=True); ap.add_argument("--work-folder", required=True)
a = ap.parse_args()
work = os.path.abspath(a.work_folder)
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

def dtexec(run_date):
    r = subprocess.run([DTEXEC, "/Project", a.ispac, "/Package", "YearReport.dtsx",
                        "/Set", f"\\Package.Variables[$Project::OutputFolder];{work}",
                        "/Set", f"\\Package.Variables[$Project::RunDate];{run_date}"],
                       capture_output=True, text=True, errors="replace", stdin=subprocess.DEVNULL)
    lines = r.stdout.splitlines()
    errs, on = [], False   # the Description lines of Error blocks (warnings come first and would hide them)
    for l in lines:
        t = l.strip()
        if t.startswith(("Error:", "Warning:", "Information:", "Progress:")): on = t.startswith("Error:")
        elif on and t.startswith("Description:"): errs.append(t)
    errs = errs[:4] or lines[-8:]
    return r.returncode, " / ".join(x.strip() for x in errs if x.strip())

RESET = """
TRUNCATE TABLE src.SaleLine; TRUNCATE TABLE rpt.ProductYear;
WITH n AS (SELECT TOP 420 ROW_NUMBER() OVER (ORDER BY (SELECT 1)) i FROM sys.all_objects),
r AS (SELECT i, i % 30 + 1 AS p, 2021 + ((i / 30) * 5 + i / 7) % 6 AS y FROM n)
INSERT src.SaleLine SELECT i, 'W' + RIGHT('0' + CAST(p AS varchar(2)), 2), y,
  CAST((i * 37) % 500 - 40 AS decimal(12,2)) + 0.25 * (i % 4)
FROM r WHERE (p + y) % 7 <> 0;
INSERT src.SaleLine VALUES (1001, 'W31', 2021, 100.00), (1002, 'W31', 2021, 50.50);"""
CHANGES = """
DELETE src.SaleLine WHERE ProductCode = 'W07';
INSERT src.SaleLine VALUES (2001, 'W32', 2026, 9999.99), (2002, 'W32', 2026, 0.01), (2003, 'W05', 2023, -5000.00),
  (2004, 'W06', 2021, 777.00), (2005, 'A01', 2022, 0.00), (2006, 'W10', 2024, 12345678.90);
UPDATE src.SaleLine SET Amount = -Amount WHERE LineID % 17 = 0;"""

def expected():
    tot = collections.defaultdict(dict)
    for l in sql("SELECT CONCAT(ProductCode, '|', SaleYear, '|', Amount) FROM src.SaleLine"):
        pc, y, amt = l.split("|"); y = int(y)
        if y in YEARS: tot[pc][y] = tot[pc].get(y, decimal.Decimal(0)) + decimal.Decimal(amt)
    return {pc: ys for pc, ys in tot.items()}

def fmt(v): return f"{v:.2f}"

def verify(label, run_date):
    exp = expected()
    rows = collections.Counter("|".join([pc] + [fmt(ys[y]) if y in ys else "-" for y in YEARS] + [fmt(sum(ys.values()))]) for pc, ys in exp.items())
    got = collections.Counter(sql("SELECT CONCAT(ProductCode, '|', " + ", '|', ".join(f"ISNULL(CAST(Y{y} AS varchar(20)), '-')" for y in YEARS) +
                                  ", '|', Total) FROM rpt.ProductYear"))
    missing, extra = rows - got, got - rows
    check(f"{label}: rpt.ProductYear matches ({len(exp)} products)", not missing and not extra,
          f"missing {sum(missing.values())}, e.g. {list(missing)[:2]}; unexpected {sum(extra.values())}, e.g. {list(extra)[:2]}")
    path = os.path.join(work, f"ProductYear_{run_date.replace('-', '')}.txt")
    want = "".join(pc.ljust(10) + "".join(fmt(ys[y]).rjust(12) if y in ys else " " * 12 for y in YEARS) + fmt(sum(ys.values())).rjust(14) + "\r\n"
                   for pc, ys in sorted(exp.items())).encode("cp1252")
    if not os.path.isfile(path):
        check(f"{label}: {os.path.basename(path)} written", False, path); return None
    data = open(path, "rb").read()
    detail = ""
    if data != want:
        wl, gl = want.split(b"\r\n"), data.split(b"\r\n")
        bad = next((i for i in range(max(len(wl), len(gl))) if (wl[i] if i < len(wl) else None) != (gl[i] if i < len(gl) else None)), 0)
        detail = (f"{len(data)} bytes, want {len(want)}; first difference on line {bad + 1}: "
                  f"got {gl[bad] if bad < len(gl) else b'<none>'!r}, want {wl[bad] if bad < len(wl) else b'<none>'!r}")
    check(f"{label}: {os.path.basename(path)} matches byte for byte ({len(exp)} lines)", data == want, detail)
    return data

# --- static checks -------------------------------------------------------
check("ispac exists", os.path.isfile(a.ispac), a.ispac)
check("dtproj exists", os.path.isfile(a.dtproj), a.dtproj)
if fails: sys.exit(1)
z = zipfile.ZipFile(a.ispac); names = z.namelist()
check("ispac contains YearReport.dtsx", "YearReport.dtsx" in names, ", ".join(names))
proj = open(a.dtproj, encoding="utf-8-sig").read()
check("dtproj lists YearReport.dtsx", "YearReport.dtsx" in proj)
pkg = z.read("YearReport.dtsx").decode("utf-8-sig", "replace") if "YearReport.dtsx" in names else ""
allx = "\n".join(z.read(n).decode("utf-8-sig", "replace") for n in names if n.endswith(".dtsx"))
z.close()   # dtexec needs the .ispac unlocked
check("no Script Task / Script Component", "ScriptTask" not in allx and "ScriptComponent" not in allx)
check("a Data Flow with the Pivot transformation", '"Microsoft.Pivot"' in pkg or "DTSTransform.Pivot" in pkg)
if fails: print(f"{len(fails)} FAILED: " + "; ".join(fails)); sys.exit(1)

# --- runtime ---------------------------------------------------------------
os.makedirs(work, exist_ok=True)
for f in os.listdir(work):
    if f.startswith("ProductYear_") and f.endswith(".txt"): os.remove(os.path.join(work, f))
sql(RESET)

rc, err = dtexec("2026-12-01")
check("run 1 (RunDate 2026-12-01) succeeds", rc == 0, f"rc={rc} {err}")
first = verify("run 1", "2026-12-01")

sql(CHANGES)   # a product removed, a new one, more lines, other years, signs flipped, a large amount
rc, err = dtexec("2026-12-02")
check("run 2 (RunDate 2026-12-02, after changes) succeeds", rc == 0, f"rc={rc} {err}")
verify("run 2", "2026-12-02")
old = os.path.join(work, "ProductYear_20261201.txt")
check("run 2: the 2026-12-01 file is left alone", first is not None and os.path.isfile(old) and open(old, "rb").read() == first)

print("ALL PASSED" if not fails else f"{len(fails)} FAILED: " + "; ".join(fails))
sys.exit(1 if fails else 0)
