"""Shared acceptance test for the CustomerSales SSIS project. Do not modify.
Usage: acceptance.py --ispac X --dtproj Y --warehouse DB --export-folder DIR"""
import argparse, csv, os, re, subprocess, sys, tempfile, zipfile

DTEXEC = r"C:\Program Files\Microsoft SQL Server\170\DTS\Binn\DTExec.exe"
ap = argparse.ArgumentParser()
ap.add_argument("--ispac", required=True); ap.add_argument("--dtproj", required=True)
ap.add_argument("--warehouse", required=True); ap.add_argument("--export-folder", required=True)
a = ap.parse_args()
fails = []

def check(name, ok, detail=""):
    print(("PASS " if ok else "FAIL ") + name + (f"  [{detail}]" if detail and not ok else ""))
    if not ok: fails.append(name)

def sql(q, db=None):
    # -u -o: UTF-16 output file; sqlcmd's console output code page is unreliable (garbles accents on some calls)
    fd, out = tempfile.mkstemp(suffix=".txt"); os.close(fd)
    try:
        r = subprocess.run(["sqlcmd", "-S", "localhost", "-E", "-b", "-d", db or a.warehouse, "-h", "-1", "-W", "-s", "|", "-u", "-o", out,
                            "-Q", "SET NOCOUNT ON; " + q], capture_output=True, stdin=subprocess.DEVNULL)
        raw = open(out, "rb").read()
    finally:
        os.remove(out)
    text = raw.decode("utf-16") if raw[:2] in (b"\xff\xfe", b"\xfe\xff") else raw.decode("utf-8", "replace")
    if r.returncode: raise RuntimeError(text + r.stdout.decode("utf-8", "replace") + r.stderr.decode("utf-8", "replace"))
    return [l for l in text.splitlines() if l.strip()]

def dtexec(pkg, *pars):
    args = [DTEXEC, "/Project", a.ispac, "/Package", pkg]
    for p in pars: args += ["/Set", p]
    r = subprocess.run(args, capture_output=True, text=True, errors="replace")
    lines = r.stdout.splitlines()
    errs = [l for l in lines if l.lstrip().startswith(("Error:", "Description:"))][:6] or lines[-8:]
    return r.returncode, " / ".join(x.strip() for x in errs if x.strip())

# --- static checks -------------------------------------------------------
check("ispac exists", os.path.isfile(a.ispac), a.ispac)
check("dtproj exists", os.path.isfile(a.dtproj), a.dtproj)
if fails: sys.exit(1)
names = zipfile.ZipFile(a.ispac).namelist()
for n in ["Stg_Customer.dtsx", "Export_TerritorySales.dtsx", "Project.params"]:
    check(f"ispac contains {n}", n in names, ", ".join(names))
check("ispac contains Source/Warehouse .conmgr", {"Source.conmgr", "Warehouse.conmgr"} <= set(names), ", ".join(names))
proj = open(a.dtproj, encoding="utf-8-sig").read()
check("dtproj lists both packages", "Stg_Customer.dtsx" in proj and "Export_TerritorySales.dtsx" in proj)
pkgs = {n: zipfile.ZipFile(a.ispac).read(n).decode("utf-8-sig", "replace") for n in names if n.endswith(".dtsx")}
allx = "\n".join(pkgs.values())
check("no Script Task / Script Component", "ScriptTask" not in allx and "ScriptComponent" not in allx)
p1, p2 = pkgs.get("Stg_Customer.dtsx", ""), pkgs.get("Export_TerritorySales.dtsx", "")
check("P1 SqlStatementSource property expression", re.search(r'PropertyExpression\s+DTS:Name="SqlStatementSource"', p1) is not None)
check("P2 SqlStatementSource property expression", re.search(r'PropertyExpression\s+DTS:Name="SqlStatementSource"', p2) is not None)
check("P2 flat file ConnectionString property expression", re.search(r'PropertyExpression\s+DTS:Name="ConnectionString"[^>]*>[^<]*ExportFile', p2) is not None)
check("P2 User::ExportFile EvaluateAsExpression", re.search(r'DTS:EvaluateAsExpression="True"[^>]*>|ExportFile', p2) is not None and "EvaluateAsExpression=\"True\"" in p2)
for comp in ["Microsoft.DerivedColumn", "Microsoft.ConditionalSplit", "Microsoft.RowCount"]:
    check(f"P1 uses {comp}", comp in p1)
for comp in ["Microsoft.Lookup", "Microsoft.Aggregate", "Microsoft.DerivedColumn", "Microsoft.Sort", "Microsoft.RowCount", "Microsoft.FlatFileDestination"]:
    check(f"P2 uses {comp}", comp in p2)

# --- runtime: Package 1 (run twice: must be re-runnable) -----------------
os.makedirs(a.export_folder, exist_ok=True)
for f in os.listdir(a.export_folder):
    if f.startswith("TerritorySales_") and f.endswith(".csv"): os.remove(os.path.join(a.export_folder, f))
sql("TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject; TRUNCATE TABLE etl.PackageRun;")
LD = r"\Package.Variables[$Project::LoadDate];2026-10-15"
EF = r"\Package.Variables[$Project::ExportFolder];" + a.export_folder
for i in (1, 2):
    rc, err = dtexec("Stg_Customer.dtsx", LD, EF)
    check(f"P1 run {i} succeeds", rc == 0, f"rc={rc} {err}")

BIN = "COLLATE Latin1_General_BIN2"
exp_stg = f"""SELECT c.CustomerID, c.AccountNumber, (UPPER(LTRIM(RTRIM(p.LastName))) + N', ' + LTRIM(RTRIM(p.FirstName))) {BIN} AS FullName,
  (CASE WHEN c.StoreID IS NULL THEN N'Individual' ELSE N'Store' END) {BIN} AS CustomerType, c.TerritoryID,
  (CASE WHEN e.EmailAddress IS NULL THEN N'(none)' ELSE LOWER(SUBSTRING(e.EmailAddress, CHARINDEX(N'@', e.EmailAddress) + 1, 50)) END) {BIN} AS EmailDomain,
  CAST('2026-10-15' AS date) AS LoadDate
  FROM SsisCmp_Source.Sales.Customer c JOIN SsisCmp_Source.Person.Person p ON p.BusinessEntityID = c.PersonID
  LEFT JOIN SsisCmp_Source.Person.EmailAddress e ON e.BusinessEntityID = p.BusinessEntityID WHERE c.TerritoryID IS NOT NULL"""
act_stg = f"SELECT CustomerID, AccountNumber, FullName {BIN} AS FullName, CustomerType {BIN} AS CustomerType, TerritoryID, EmailDomain {BIN} AS EmailDomain, LoadDate FROM stg.Customer"
missing = sql(f"SELECT COUNT(*) FROM ({exp_stg} EXCEPT {act_stg}) x")[0]
extra = sql(f"SELECT COUNT(*) FROM ({act_stg} EXCEPT {exp_stg}) x")[0]
sample = sql(f"SELECT TOP 3 CONCAT(FullName,' | ',CustomerType,' | ',EmailDomain) FROM stg.Customer WHERE CustomerID IN (20010,20013,20033)")
check("P1 stg.Customer matches expected (expressions)", missing == "0" and extra == "0", f"missing={missing} extra={extra} sample={sample}")
rej_exp = sql("SELECT COUNT(*) FROM SsisCmp_Source.Sales.Customer WHERE TerritoryID IS NULL")[0]
rej_bad = sql(f"SELECT COUNT(*) FROM stg.CustomerReject r WHERE r.RejectReason {BIN} <> N'Missing TerritoryID' OR r.LoadDate <> '2026-10-15' "
              "OR NOT EXISTS (SELECT 1 FROM SsisCmp_Source.Sales.Customer c WHERE c.CustomerID = r.CustomerID AND c.TerritoryID IS NULL)")[0]
rej_n = sql("SELECT COUNT(*) FROM stg.CustomerReject")[0]
check("P1 stg.CustomerReject correct", rej_n == rej_exp and rej_bad == "0", f"rows={rej_n} expected={rej_exp} bad={rej_bad}")
stg_n = sql("SELECT COUNT(*) FROM stg.Customer")[0]
runs = sql("SELECT CONCAT(PackageName,'|',LoadDate,'|',RowsLoaded,'|',RowsRejected) FROM etl.PackageRun ORDER BY RunID")
want = f"Stg_Customer|2026-10-15|{stg_n}|{rej_exp}"
check("P1 etl.PackageRun rows (1 per run, expression-built)", runs == [want, want], f"got={runs} want 2x {want}")

# --- runtime: Package 2 ---------------------------------------------------
rc, err = dtexec("Export_TerritorySales.dtsx", LD, EF)
check("P2 run succeeds", rc == 0, f"rc={rc} {err}")
path = os.path.join(a.export_folder, "TerritorySales_202610.csv")
check("P2 file name from expression", os.path.isfile(path), f"files={os.listdir(a.export_folder)}")
exp = sql("""SELECT CONCAT(s.TerritoryID,'|',s.CustomerType,'|',COUNT(*),'|',SUM(o.TotalDue)) FROM SsisCmp_Source.Sales.SalesOrderHeader o
  JOIN stg.Customer s ON s.CustomerID = o.CustomerID WHERE o.OrderDate >= '2026-10-01' AND o.OrderDate < '2026-11-01'
  GROUP BY s.TerritoryID, s.CustomerType ORDER BY s.TerritoryID, s.CustomerType""")
unmatched = sql("""SELECT COUNT(*) FROM SsisCmp_Source.Sales.SalesOrderHeader o WHERE o.OrderDate >= '2026-10-01' AND o.OrderDate < '2026-11-01'
  AND NOT EXISTS (SELECT 1 FROM stg.Customer s WHERE s.CustomerID = o.CustomerID)""")[0]
if os.path.isfile(path):
    rows = list(csv.reader(open(path, encoding="utf-8-sig", errors="replace")))
    hdr = [h.strip() for h in rows[0]] if rows else []
    check("P2 header", hdr == ["TerritoryID", "CustomerType", "OrderCount", "TotalDue", "AvgOrderValue", "SalesBand"], f"{hdr}")
    body = [r for r in rows[1:] if any(c.strip() for c in r)]
    ok, detail = len(body) == len(exp), f"rows={len(body)} expected={len(exp)}"
    for r, e in zip(body, exp):
        t, ct, n, tot = e.split("|")
        try:
            avg = round(float(tot) / int(n), 2)
            good = (int(r[0]) == int(t) and r[1].strip() == ct and int(r[2]) == int(n) and abs(float(r[3]) - float(tot)) < 0.01
                    and abs(float(r[4]) - avg) < 0.006 and r[5].strip() == ("High" if float(tot) >= 50000 else "Normal"))
        except Exception as ex:
            good = False
        if not good: ok, detail = False, f"got {r} expected {t},{ct},{n},{tot},{avg}"; break
    check("P2 CSV content, order and expressions", ok, detail)
runs = sql("SELECT CONCAT(PackageName,'|',LoadDate,'|',RowsLoaded,'|',RowsRejected) FROM etl.PackageRun WHERE PackageName <> 'Stg_Customer'")
want = f"Export_TerritorySales|2026-10-15|{len(exp)}|{unmatched}"
check("P2 etl.PackageRun row", runs == [want], f"got={runs} want={want}")

# --- Package 2 with the default LoadDate (2026-11-01) -----------------------
rc, err = dtexec("Export_TerritorySales.dtsx", EF)
check("P2 default LoadDate run succeeds", rc == 0, f"rc={rc} {err}")
check("P2 default LoadDate -> TerritorySales_202611.csv", os.path.isfile(os.path.join(a.export_folder, "TerritorySales_202611.csv")),
      f"files={os.listdir(a.export_folder)}")

print(f"\n{'ALL PASSED' if not fails else str(len(fails)) + ' FAILED'}")
sys.exit(1 if fails else 0)
