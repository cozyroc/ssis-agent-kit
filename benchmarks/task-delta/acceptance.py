"""Shared acceptance test for the OrderDelta SSIS project. Do not modify.
Usage: acceptance.py --ispac X --dtproj Y --warehouse DB [--work-folder DIR]   (the work folder is not used)"""
import argparse, os, re, subprocess, sys, tempfile, zipfile

DTEXEC = r"C:\Program Files\Microsoft SQL Server\170\DTS\Binn\DTExec.exe"
ap = argparse.ArgumentParser()
ap.add_argument("--ispac", required=True); ap.add_argument("--dtproj", required=True)
ap.add_argument("--warehouse", required=True); ap.add_argument("--work-folder")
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

def dtexec(pkg):
    r = subprocess.run([DTEXEC, "/Project", a.ispac, "/Package", pkg], capture_output=True, text=True, errors="replace", stdin=subprocess.DEVNULL)
    lines = r.stdout.splitlines()
    errs = [l for l in lines if l.lstrip().startswith(("Error:", "Description:"))][:6] or lines[-8:]
    return r.returncode, " / ".join(x.strip() for x in errs if x.strip())

EXPECTED = ("SELECT SalesOrderID, CustomerID, CAST(OrderDate AS date) OrderDate, CONVERT(char(7), OrderDate, 126) OrderMonth, "
            "CAST(TotalDue AS decimal(19,4)) TotalDue, CASE WHEN TotalDue >= 900 THEN 'Large' WHEN TotalDue >= 300 THEN 'Medium' ELSE 'Small' END SizeClass "
            "FROM SsisCmp_Source.Sales.SalesOrderHeader")
def reset():
    sql("TRUNCATE TABLE dw.FactOrder; TRUNCATE TABLE dw.CustomerMonth; TRUNCATE TABLE stg.CustomerMonthDelta; TRUNCATE TABLE etl.RunLog; "
        "UPDATE etl.Watermark SET LastID = 52000 WHERE Name = 'SalesOrder'; "
        f"INSERT dw.FactOrder SELECT * FROM ({EXPECTED}) x WHERE SalesOrderID <= 52000; "
        "INSERT dw.CustomerMonth SELECT CustomerID, OrderMonth, COUNT(*), SUM(TotalDue) FROM dw.FactOrder GROUP BY CustomerID, OrderMonth;")

def state():
    return sql("SELECT CONCAT((SELECT COUNT(*) FROM dw.FactOrder), '|', (SELECT LastID FROM etl.Watermark WHERE Name = 'SalesOrder'), '|', "
               "(SELECT COUNT(*) FROM dw.CustomerMonth), '|', (SELECT SUM(Orders) FROM dw.CustomerMonth), '|', (SELECT SUM(Total) FROM dw.CustomerMonth))")[0]

def runlog():
    return sql("SELECT CONCAT(Status, '|', FromID, '|', ISNULL(CAST(RowsRead AS varchar(12)), 'NULL')) FROM etl.RunLog ORDER BY RunID")

# --- static checks -------------------------------------------------------
check("ispac exists", os.path.isfile(a.ispac), a.ispac)
check("dtproj exists", os.path.isfile(a.dtproj), a.dtproj)
if fails: sys.exit(1)
z = zipfile.ZipFile(a.ispac); names = z.namelist()
check("ispac contains LoadOrders.dtsx", "LoadOrders.dtsx" in names, ", ".join(names))
check("dtproj lists LoadOrders.dtsx", "LoadOrders.dtsx" in open(a.dtproj, encoding="utf-8-sig").read())
pkg = z.read("LoadOrders.dtsx").decode("utf-8-sig", "replace") if "LoadOrders.dtsx" in names else ""
allx = "\n".join(z.read(n).decode("utf-8-sig", "replace") for n in names if n.endswith(".dtsx"))
z.close()   # dtexec needs the .ispac unlocked
check("no Script Task / Script Component", "ScriptTask" not in allx and "ScriptComponent" not in allx)
check("Execute SQL Task with a single-row result set bound to User::LastID",
      'ResultType="ResultSetType_SingleRow"' in pkg and re.search(r'ResultBinding[^>]*DtsVariableName="User::LastID"', pkg) is not None)
pcs = re.findall(r"<DTS:PrecedenceConstraint\b[^>]*>", pkg)
check("precedence constraints with expressions on RowsRead",
      sum(1 for c in pcs if re.search(r'DTS:EvalOp="[123]"', c) and "RowsRead" in c) >= 2, f"{len(pcs)} constraints")
check("a failure precedence constraint", any('DTS:Value="1"' in c for c in pcs))
check("a Data Flow with Multicast and Aggregate", "Microsoft.Multicast" in pkg and "Microsoft.Aggregate" in pkg)

# --- runtime ---------------------------------------------------------------
reset()
rc, err = dtexec("LoadOrders.dtsx")
check("run 1 (1000 new orders) succeeds", rc == 0, f"rc={rc} {err}")
diff = sql(f"SELECT CONCAT((SELECT COUNT(*) FROM (SELECT * FROM ({EXPECTED}) e EXCEPT SELECT * FROM dw.FactOrder) x), '|', (SELECT COUNT(*) FROM dw.FactOrder))")[0]
check("run 1: FactOrder has every order with OrderDate, OrderMonth, TotalDue, SizeClass", diff == "0|3000", f"missing|rows = {diff}")
cm = sql(f"SELECT CONCAT((SELECT COUNT(*) FROM (SELECT CustomerID, OrderMonth, COUNT(*) o, SUM(TotalDue) t FROM ({EXPECTED}) e GROUP BY CustomerID, OrderMonth "
         "EXCEPT SELECT CustomerID, OrderMonth, Orders, Total FROM dw.CustomerMonth) x), '|', (SELECT COUNT(*) FROM dw.CustomerMonth), '|', "
         f"(SELECT COUNT(*) FROM (SELECT DISTINCT CustomerID, OrderMonth FROM ({EXPECTED}) e) y))")[0]
m, n, e = cm.split("|")
check("run 1: CustomerMonth merged (existing rows added to, new rows inserted)", m == "0" and n == e, f"wrong={m} rows={n} expected={e}")
check("run 1: watermark advanced to 53000", state().split("|")[1] == "53000", state())
check("run 1: RunLog Loaded|52000|1000", runlog() == ["Loaded|52000|1000"], f"got {runlog()}")

before = state()
rc, err = dtexec("LoadOrders.dtsx")
check("run 2 (no new orders) succeeds", rc == 0, f"rc={rc} {err}")
check("run 2: nothing changed", state() == before, f"{before} -> {state()}")
check("run 2: RunLog NoData|53000|0", runlog()[1:] == ["NoData|53000|0"], f"got {runlog()}")

sql("UPDATE etl.Watermark SET LastID = 52990 WHERE Name = 'SalesOrder'")
before = state()
rc, err = dtexec("LoadOrders.dtsx")
check("run 3 (duplicate keys) does not succeed", rc != 0, f"rc={rc}")
check("run 3: RunLog Failed|52990|NULL and nothing else", runlog()[2:] == ["Failed|52990|NULL"], f"got {runlog()}")
check("run 3: no merge, watermark not advanced", state() == before, f"{before} -> {state()}")

print("ALL PASSED" if not fails else f"{len(fails)} FAILED: " + "; ".join(fails))
sys.exit(1 if fails else 0)
