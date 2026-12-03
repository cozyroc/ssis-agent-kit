"""Shared acceptance test for the OrderIngest SSIS project. Do not modify.
Usage: acceptance.py --ispac X --dtproj Y --warehouse DB --work-folder DIR"""
import argparse, os, re, shutil, subprocess, sys, tempfile, zipfile

DTEXEC = r"C:\Program Files\Microsoft SQL Server\170\DTS\Binn\DTExec.exe"
ap = argparse.ArgumentParser()
ap.add_argument("--ispac", required=True); ap.add_argument("--dtproj", required=True)
ap.add_argument("--warehouse", required=True); ap.add_argument("--work-folder", required=True)
a = ap.parse_args()
fails = []

def check(name, ok, detail=""):
    print(("PASS " if ok else "FAIL ") + name + (f"  [{detail}]" if detail and not ok else ""))
    if not ok: fails.append(name)

def sql(q):
    # -u -o: UTF-16 output file; sqlcmd's console output code page is unreliable (garbles accents on some calls)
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

def dtexec(pkg, *pars):
    args = [DTEXEC, "/Project", a.ispac, "/Package", pkg]
    for p in pars: args += ["/Set", p]
    r = subprocess.run(args, capture_output=True, text=True, errors="replace", stdin=subprocess.DEVNULL)
    lines = r.stdout.splitlines()
    errs = [l for l in lines if l.lstrip().startswith(("Error:", "Description:"))][:6] or lines[-8:]
    return r.returncode, " / ".join(x.strip() for x in errs if x.strip())

# --- static checks -------------------------------------------------------
check("ispac exists", os.path.isfile(a.ispac), a.ispac)
check("dtproj exists", os.path.isfile(a.dtproj), a.dtproj)
if fails: sys.exit(1)
z = zipfile.ZipFile(a.ispac); names = z.namelist()
for n in ["Main.dtsx", "Batch.dtsx", "Project.params"]:
    check(f"ispac contains {n}", n in names, ", ".join(names))
proj = open(a.dtproj, encoding="utf-8-sig").read()
check("dtproj lists both packages", "Main.dtsx" in proj and "Batch.dtsx" in proj)
params = z.read("Project.params").decode("utf-8-sig", "replace") if "Project.params" in names else ""
check("project parameters ImportFolder and ArchiveFolder", 'Name="ImportFolder"' in params and 'Name="ArchiveFolder"' in params)
pkgs = {n: z.read(n).decode("utf-8-sig", "replace") for n in names if n.endswith(".dtsx")}
allx = "\n".join(pkgs.values())
z.close()   # dtexec needs the .ispac unlocked
main, batch = pkgs.get("Main.dtsx", ""), pkgs.get("Batch.dtsx", "")
check("no Script Task / Script Component", "ScriptTask" not in allx and "ScriptComponent" not in allx)
for label, pat in [("Flat File Source", r'componentClassID="Microsoft\.FlatFileSource"'),
                   ("Foreach Loop", r'DTS:CreationName="STOCK:FOREACHLOOP"'),
                   ("File System Task", r'DTS:CreationName="Microsoft\.FileSystemTask"'),
                   ("ADO.NET Source", r'UserComponentTypeName">Microsoft\.DataReaderSourceAdapter'),
                   ("ADO.NET Destination", r'UserComponentTypeName">Microsoft\.ADONETDestination'),
                   ("ODBC Source", r'componentClassID="[^"]*ODBC(Src|Source)[^"]*"'),
                   ("ODBC Destination", r'componentClassID="[^"]*ODBC(Dst|Destination)[^"]*"'),
                   ("For Loop", r'DTS:CreationName="STOCK:FORLOOP"'),
                   ("Expression Task", r'DTS:CreationName="Microsoft\.ExpressionTask"'),
                   ("Execute Package Task (project reference to Batch.dtsx)", r'UseProjectReference>True<[\s\S]{0,400}PackageName>Batch\.dtsx<')]:
    check(f"Main uses {label}", re.search(pat, main) is not None)
check("Batch has package parameter BatchNo", re.search(r'DTS:PackageParameter[^>]*DTS:ObjectName="BatchNo"', batch) is not None)

# --- runtime ---------------------------------------------------------------
W = os.path.abspath(a.work_folder); imp, arc = os.path.join(W, "import"), os.path.join(W, "archive")
shutil.rmtree(W, ignore_errors=True); os.makedirs(imp)
A = 'OrderID,CustomerName,Amount,OrderDate\r\n1,Alpha Ltd,10.50,2026-11-01\r\n2,"Smith, John",20.25,2026-11-02\r\n3,José Pérez,1234.00,2026-11-03\r\n'
B = 'OrderID,CustomerName,Amount,OrderDate\r\n4,Delta,40.00,2026-11-04\r\n5,Echo,abc,2026-11-05\r\n6,Foxtrot,60.60,2026-11-06\r\n7,Golf,70.00,2026-13-45\r\n'
def put(name, text): open(os.path.join(imp, name), "w", encoding="cp1252", newline="").write(text)
put("orders_a.csv", A); put("orders_b.csv", B); put("notes.txt", "not an order file\r\n")
pars = [r"\Package.Variables[$Project::ImportFolder];" + imp, r"\Package.Variables[$Project::ArchiveFolder];" + arc]

rc, err = dtexec("Main.dtsx", *pars)
check("run 1 succeeds", rc == 0, f"rc={rc} {err}")
rows = sql("SELECT CONCAT(OrderID,'|',CustomerName,'|',Amount,'|',CONVERT(char(10),OrderDate,120),'|',SourceFile) FROM dbo.Orders ORDER BY OrderID")
want = ["1|Alpha Ltd|10.50|2026-11-01|orders_a.csv", "2|Smith, John|20.25|2026-11-02|orders_a.csv", "3|José Pérez|1234.00|2026-11-03|orders_a.csv",
        "4|Delta|40.00|2026-11-04|orders_b.csv", "6|Foxtrot|60.60|2026-11-06|orders_b.csv"]
check("Orders: 5 good rows, quoted comma, accents, SourceFile", rows == want, f"got {rows}")
errs = sql("SELECT CONCAT(ErrorCode,'|',RTRIM(REPLACE(REPLACE(RawRecord,CHAR(13),''),CHAR(10),''))) FROM dbo.OrderErrors ORDER BY RawRecord")
check("OrderErrors: the 2 bad lines with error codes", len(errs) == 2 and [e.split("|", 1)[1] for e in errs] == ["5,Echo,abc,2026-11-05", "7,Golf,70.00,2026-13-45"]
      and all(e.split("|")[0].lstrip("-").isdigit() and e.split("|")[0] != "0" for e in errs), f"got {errs}")
check("files: csv moved to archive, other files left", sorted(os.listdir(imp)) == ["notes.txt"] and os.path.isdir(arc)
      and sorted(os.listdir(arc)) == ["orders_a.csv", "orders_b.csv"], f"import={os.listdir(imp)} archive={os.listdir(arc) if os.path.isdir(arc) else None}")
for t in ("CustomerAdo", "CustomerOdbc"):
    diff = sql(f"SELECT (SELECT COUNT(*) FROM (SELECT CustomerID, AccountNumber, TerritoryID FROM SsisCmp_Source.Sales.Customer EXCEPT "
               f"SELECT CustomerID, AccountNumber, TerritoryID FROM dbo.{t}) x), (SELECT COUNT(*) FROM dbo.{t}), (SELECT COUNT(*) FROM SsisCmp_Source.Sales.Customer)")[0]
    m, n, e = diff.split("|")
    check(f"{t}: all customers", m == "0" and n == e, f"missing={m} rows={n} expected={e}")
log = sql("SELECT CONCAT(Kind,BatchNo) FROM dbo.BatchLog ORDER BY Kind, BatchNo")
check("BatchLog: batch 1-3 from the child, total 6", log == ["batch1", "batch2", "batch3", "total6"], f"got {log}")

# run 2: re-runnable, archive replaces files of the same name
put("orders_a.csv", A)
rc, err = dtexec("Main.dtsx", *pars)
check("run 2 succeeds (archive file already exists)", rc == 0, f"rc={rc} {err}")
n = sql("SELECT CONCAT((SELECT COUNT(*) FROM dbo.Orders), '|', (SELECT COUNT(*) FROM dbo.OrderErrors), '|', (SELECT COUNT(*) FROM dbo.BatchLog), '|', (SELECT COUNT(*) FROM dbo.CustomerAdo) - (SELECT COUNT(*) FROM SsisCmp_Source.Sales.Customer))")[0]
check("run 2: tables cleared first (3 orders, 0 errors, 4 log rows, no duplicate customers)", n == "3|0|4|0", f"got {n}")
check("run 2: file archived again", sorted(os.listdir(imp)) == ["notes.txt"] and "orders_a.csv" in os.listdir(arc), f"import={os.listdir(imp)}")

print("ALL PASSED" if not fails else f"{len(fails)} FAILED: " + "; ".join(fails))
sys.exit(1 if fails else 0)
