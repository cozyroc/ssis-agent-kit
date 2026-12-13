"""Regression tests for the MCP server and the shared scripts: one check per finding of the Sol 6.2 High review
(benchmarks/reports/review-r5-mcp-sol-high.md).

Usage: python -I -X utf8 mcp/tests/regression.py [warehouse_db]
Needs: a Release build of the server, SSIS 17 + dtexec, and a localhost SQL Server with SsisCmp_Source and a warehouse
database from benchmarks/task/setup.sql (default SsisCmp_WH_Kit), plus the demo data of examples/setup.sql. Writes only to a temp folder. Prints ALL OK.
"""
import json, os, re, shutil, subprocess, sys, tempfile, threading, time, zipfile

KIT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
# SSIS_AGENT_KIT_MCP_EXE tests another build, e.g. the mcpin of a release zip
EXE = os.environ.get("SSIS_AGENT_KIT_MCP_EXE") or os.path.join(KIT, "mcp", "SsisKit.Mcp", "bin", "Release", "net48", "ssis-agent-kit-mcp.exe")
WH = sys.argv[1] if len(sys.argv) > 1 else "SsisCmp_WH_Kit"
W = os.path.join(tempfile.gettempdir(), "ssis-agent-kit-mcp-regression")
shutil.rmtree(W, ignore_errors=True); os.makedirs(W)
ok = True
def check(name, cond, info=""):
    global ok; ok &= bool(cond); print(("PASS " if cond else "FAIL ") + name + ("" if cond else "  >> " + info[-600:]))

p = subprocess.Popen([EXE], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True, encoding="utf-8")
lock = threading.Lock(); pending = {}; nid = [0]
def reader():
    for line in p.stdout:
        r = json.loads(line)
        if "id" in r and r["id"] in pending: pending[r["id"]].append(r)
threading.Thread(target=reader, daemon=True).start()
def rpc(method, params=None):
    with lock:
        nid[0] += 1; i = nid[0]; pending[i] = []
        p.stdin.write(json.dumps({"jsonrpc": "2.0", "id": i, "method": method, "params": params or {}}) + "\n"); p.stdin.flush()
    while not pending[i]: time.sleep(0.05)
    return pending[i][0]
def call(name, **a):
    r = rpc("tools/call", {"name": name, "arguments": a})["result"]
    return "".join(c.get("text", "") for c in r["content"]), bool(r.get("isError"))

rpc("initialize", {"protocolVersion": "2025-06-18", "capabilities": {}, "clientInfo": {"name": "t", "version": "1"}})
p.stdin.write(json.dumps({"jsonrpc": "2.0", "method": "notifications/initialized"}) + "\n"); p.stdin.flush()

def write(name, code):
    d = os.path.join(W, name); os.makedirs(d, exist_ok=True)
    open(os.path.join(d, "Build.cs"), "w", encoding="utf-8").write(code); return os.path.join(d, "Build.cs")

# 1 UTF-8 generator output
t, e = call("ssis_build", source_path=write("utf8", 'using System; static class B { static int Main() { Console.WriteLine("caf\u00e9 \u0421\u043e\u0444\u0438\u044f"); return 0; } }'))
check("utf8 output", "caf\u00e9 \u0421\u043e\u0444\u0438\u044f" in t and not e, t)

# 2 timeout with a grandchild holding the output pipes
src = write("grand", 'using System; using System.Diagnostics; static class B { static int Main() { var psi = new ProcessStartInfo("ping.exe", "-n 30 127.0.0.1") { UseShellExecute = false }; Process.Start(psi); return 0; } }')
t0 = time.time(); t, e = call("ssis_build", source_path=src, timeout_seconds=3); dt = time.time() - t0
check(f"grandchild timeout ({dt:.1f}s)", dt < 12 and "TIMED OUT" in t and e, t)
time.sleep(1)
alive = subprocess.run(["tasklist", "/FI", "IMAGENAME eq PING.EXE"], capture_output=True, text=True).stdout
check("grandchild killed", "PING.EXE" not in alive.upper(), alive)

# 3 compile error -> isError
t, e = call("ssis_build", source_path=write("bad", "static class B { static int Main() { return y; } }"))
check("compile error isError", e and "error CS0103" in t, t)

# 4 concurrent builds of the same source both succeed
src = write("conc", 'using System; static class B { static int Main() { System.Threading.Thread.Sleep(3000); Console.WriteLine("done"); return 0; } }')
res = [None, None]
def go(k): res[k] = call("ssis_build", source_path=src)
th = [threading.Thread(target=go, args=(k,)) for k in (0, 1)]; [x.start() for x in th]; [x.join() for x in th]
check("concurrent builds", all(r and "done" in r[0] and "EXIT 0" in r[0] and not r[1] for r in res), json.dumps(res))

# 5 project with a space in a package name: build, inspect, dtproj (CONSISTENT, logical name) + GUID parity with dtproj.py
out = os.path.join(W, "space", "out")
src = write("space", r'''using System; using System.IO;
static class B { static int Main(string[] a) {
  var proj = new SsisProject("Spacey");
  proj.Param("ExportFolder", TypeCode.String, @"C:\temp");
  proj.OleDb("Included", "localhost", "master");
  var p = proj.Package("Make Folder");
  p.Var("X", 0);
  return proj.Save(Path.Combine(a[0], "Spacey.ispac")) == 0 ? 0 : 2; } }''')
t, e = call("ssis_build", source_path=src, args=[out])
check("space build", "SAVED" in t and not e, t)
ispac = os.path.join(out, "Spacey.ispac")
names = zipfile.ZipFile(ispac).namelist()
print("   entries:", names)
t, e = call("ssis_inspect", path=ispac, package="Make Folder")
check("inspect logical name", "=== Make Folder.dtsx" in t, t)
dtsid = re.search(r"DTSID=\"(\{[0-9A-Fa-f-]+\})\"", zipfile.ZipFile(ispac).read("Make%20Folder.dtsx").decode("utf-8-sig"))
check("inspect shows the package DTSID", dtsid and ("=== Make Folder.dtsx  DTSID " + dtsid.group(1)) in t, t)
proj = os.path.join(W, "space", "proj")
t, e = call("ssis_write_dtproj", ispac=ispac, folder=proj)
check("dtproj consistent", "CONSISTENT" in t and "INCONSISTENT" not in t and os.path.exists(os.path.join(proj, "Make Folder.dtsx")) and not e, t)
pyproj = os.path.join(W, "space", "pyproj")
r = subprocess.run([sys.executable, "-I", os.path.join(KIT, "scripts", "dtproj.py"), ispac, pyproj], capture_output=True, text=True)
check("dtproj.py consistent", "CONSISTENT" in r.stdout and "INCONSISTENT" not in r.stdout and os.path.exists(os.path.join(pyproj, "Make Folder.dtsx")), r.stdout + r.stderr)
g = lambda f: re.search(r'"(\{[0-9A-F-]+\})"', open(f, encoding="utf-8-sig").read()).group(1)
check("sln GUID parity", g(os.path.join(proj, "Spacey.sln")) == g(os.path.join(pyproj, "Spacey.sln")))
r = subprocess.run([sys.executable, "-I", os.path.join(KIT, "scripts", "inspect.py"), ispac, "Make Folder"], capture_output=True, text=True)
check("inspect.py logical name", "=== Make Folder.dtsx" in r.stdout, r.stdout + r.stderr)
check("inspect.py shows the package DTSID", dtsid and ("=== Make Folder.dtsx  DTSID " + dtsid.group(1)) in r.stdout, r.stdout + r.stderr)

# Open the explicit manifest and its containing folder. Invalid backup XML makes accidental loading fail.
import xml.etree.ElementTree as ET
S = "{www.microsoft.com/SqlServer/SSIS}"
dt = os.path.join(proj, "Spacey.dtproj")
tree = ET.parse(dt)
tree.find(".//" + S + "Package").set(S + "EntryPoint", "0")
tree.write(dt, encoding="utf-8")  # also changes the namespace prefix
for file in ("Excluded.dtsx", "Excluded.conmgr"):
    with open(os.path.join(proj, file), "w") as stream: stream.write("excluded backup")
src = write("reopen", """static class B { static int Main(string[] a) {
    var project = SsisProject.Open(a[0]);
    return project.Save(a[1]); } }""")
for path in (dt, proj):
    saved = os.path.join(W, "reopen", "Saved.ispac")
    t, e = call("ssis_build", source_path=src, args=[path, saved])
    check("reopen " + path, not e and "SAVED" in t, t)
    if not e:
        with zipfile.ZipFile(saved) as z:
            manifest = ET.fromstring(z.read("@Project.manifest"))
            check("only child with EntryPoint=0", [(x.get(S + "Name"), x.get(S + "EntryPoint"))
                  for x in manifest.iter(S + "Package")] == [("Make Folder.dtsx", "0")]
                  and [x.get(S + "Name") for x in manifest.iter(S + "ConnectionManager")] == ["Included.conmgr"])

# An explicit empty manifest stays empty even in a folder full of valid and excluded files.
tree.find(".//" + S + "Packages").clear()
tree.find(".//" + S + "ConnectionManagers").clear()
tree.write(dt, encoding="utf-8")
src = write("empty", """static class B { static int Main(string[] a) {
    var p = SsisProject.Open(a[0]).P;
    return p.PackageItems.Count == 0 && p.ConnectionManagerItems.Count == 0 ? 0 : 1; } }""")
t, e = call("ssis_build", source_path=src, args=[dt])
check("empty project manifest", not e and "EXIT 0" in t, t)

# 6 stale files: an .ispac missing a package must not be CONSISTENT just because an older copy is on disk
bad = os.path.join(W, "space", "missing.ispac")
with zipfile.ZipFile(ispac) as zi, zipfile.ZipFile(bad, "w") as zo:
    for n in zi.namelist():
        if not n.endswith(".dtsx"): zo.writestr(n, zi.read(n))
t, e = call("ssis_write_dtproj", ispac=bad, folder=proj)
check("stale file -> INCONSISTENT", "INCONSISTENT" in t and e, t)

# 7 path traversal is refused before writing
evil = os.path.join(W, "space", "evil.ispac")
with zipfile.ZipFile(ispac) as zi, zipfile.ZipFile(evil, "w") as zo:
    for n in zi.namelist(): zo.writestr(n, zi.read(n))
    zo.writestr("../escaped.dtsx", "x")
t, e = call("ssis_write_dtproj", ispac=evil, folder=os.path.join(W, "space", "evilproj"))
check("traversal refused", e and "outside" in t and not os.path.exists(os.path.join(W, "space", "escaped.dtsx")), t)
r = subprocess.run([sys.executable, "-I", os.path.join(KIT, "scripts", "dtproj.py"), evil, os.path.join(W, "space", "evilpy")], capture_output=True, text=True)
check("dtproj.py traversal refused", r.returncode != 0 and "outside" in (r.stdout + r.stderr) and not os.path.exists(os.path.join(W, "space", "escaped.dtsx")), r.stdout + r.stderr)

# 8 dtexec value containing ';' (ExportFolder is a project parameter of the CustomerSales benchmark solution)
cs = os.path.join(W, "cs"); os.makedirs(cs)
shutil.copy(os.path.join(KIT, "benchmarks", "solutions", "CustomerSales", "Build.cs"), cs)
t, e = call("ssis_build", source_path=os.path.join(cs, "Build.cs"), args=[os.path.join(cs, "out"), WH])
check("CustomerSales build", "SAVED" in t and not e, t)
csi = os.path.join(cs, "out", "CustomerSales.ispac")
t, e = call("ssis_run", ispac=csi, package="Stg_Customer", parameters={"LoadDate": "2026-10-15", "ExportFolder": r"C:\temp\a;b"})
check("semicolon value", "RESULT SUCCESS" in t and not e, t)
r = subprocess.run(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", os.path.join(KIT, "scripts", "run.ps1"), "-Ispac", csi, "-Package", "Stg_Customer",
                    "-Param", r"LoadDate=2026-10-15,ExportFolder=C:\temp\a;b"], capture_output=True, text=True)
check("run.ps1 semicolon value", "RESULT SUCCESS" in r.stdout, r.stdout + r.stderr)
# one-call loop: build + run every package + write the .dtproj
exp = os.path.join(cs, "exp"); os.makedirs(exp, exist_ok=True)
t0 = time.time()
t, e = call("ssis_build", source_path=os.path.join(cs, "Build.cs"), args=[os.path.join(cs, "out"), WH], run_packages=["*"],
            parameters={"LoadDate": "2026-10-15", "ExportFolder": exp}, dtproj_folder=os.path.join(cs, "proj"))
check(f"build + run all + dtproj in one call ({time.time() - t0:.1f}s)",
      not e and t.count("RESULT SUCCESS") == 2 and "CONSISTENT" in t and "INCONSISTENT" not in t
      and t.index("Stg_Customer") < t.index("Export_TerritorySales", t.index("=== ssis_run")), t)
t, e = call("ssis_build", source_path=os.path.join(cs, "Build.cs"), args=[os.path.join(cs, "out"), WH], run_packages=["Export_TerritorySales", "Stg_Customer"],
            parameters={"LoadDate": "2026-10-15", "ExportFolder": os.path.join(cs, "missing")}, dtproj_folder=os.path.join(cs, "proj2"))
check("one call stops at the first failed run", e and "(stopped" in t and "Stg_Customer" not in t.split("=== ssis_run")[-1] and not os.path.exists(os.path.join(cs, "proj2")), t)
# kit v3: compile hints, new helpers end to end (Extras example), SQL Server 2019 target, review, doctor
t, e = call("ssis_build", source_path=write("hint", 'static class B { static int Main() { var proj = new SsisProject("X"); proj.Var("N", 0); return 0; } }'))
check("compile hint names the right receiver", e and "HINT: Var is called on Package" in t, t)

def sql_scalar(q):
    t, _ = call("sql_query", database=WH, sql=q)
    return t.splitlines()[1] if len(t.splitlines()) > 1 else t
# the examples run on the demo shop data (examples/setup.sql: SsisKitDemo_Src); their own tables go into the warehouse WH
def sqlcmd(q):
    return subprocess.run(["sqlcmd", "-S", "localhost", "-E", "-b", "-d", WH, "-Q", q], capture_output=True, text=True)

st = os.path.join(W, "starter"); os.makedirs(st); shutil.copy(os.path.join(KIT, "examples", "Starter", "Build.cs"), st)
sqlcmd("IF OBJECT_ID('etl.JobLog') IS NOT NULL DELETE etl.JobLog")
t, e = call("ssis_build", source_path=os.path.join(st, "Build.cs"), args=[os.path.join(st, "out"), WH], run_packages=["*"],
            parameters={"RunDate": "2025-03-15", "OutputFolder": os.path.join(st, "files")})
check("Starter build + run both packages", not e and t.count("RESULT SUCCESS") == 2, t)
log = sql_scalar("SELECT STRING_AGG(CONCAT(Job, ':', RowsOut, '/', RowsSkipped), ' ') WITHIN GROUP (ORDER BY JobLogID) AS c FROM etl.JobLog")
csv = os.path.join(st, "files", "RegionSales_202503.csv")
lines = open(csv, encoding="utf-8").read().splitlines() if os.path.exists(csv) else []
check(f"Starter data: 112 products loaded, 8 skipped; 14 region x category rows, header ({log}; {lines[:2]})",
      log.strip() == "Load_Products:112/8 Export_RegionSales:14/68" and len(lines) == 15 and lines[0] == "Region,Category,Sales,Revenue,AvgSale", log)

ex = os.path.join(W, "extras"); os.makedirs(os.path.join(ex, "inbox"))
for n in ("one.txt", "two.txt", "it's three.txt", "skip.csv"): open(os.path.join(ex, "inbox", n), "w").write("x")
shutil.copy(os.path.join(KIT, "examples", "Extras", "Build.cs"), ex)
t, e = call("ssis_build", source_path=os.path.join(ex, "Build.cs"), args=[os.path.join(ex, "out"), WH], run_packages=["*"],
            parameters={"RunDate": "2025-04-20", "InboxFolder": os.path.join(ex, "inbox")})
check("Extras build + run (Sequence, ? parameters, Multicast, Aggregate, Union All, Merge Join, SCD, OLE DB Command, Foreach)",
      not e and "GUARD OK" in t and "RESULT SUCCESS" in t, t)
counts = sql_scalar("SELECT CONCAT((SELECT CONCAT(Sales, '/', Products, '/', MinAmount, '/', MaxAmount) FROM ex.SaleStats), ',', (SELECT COUNT(*) FROM ex.BigSale), ',', "
                    "(SELECT COUNT(*) FROM ex.StoreUnion), ',', (SELECT COUNT(*) FROM ex.SaleProduct j JOIN SsisKitDemo_Src.shop.Product p ON p.ProductID = j.ProductID "
                    "AND p.Category = j.Category), ',', (SELECT COUNT(*) FROM ex.DimProduct), ',', (SELECT COUNT(*) FROM ex.InboxFile)) AS c")
check(f"Extras data: April 990 sales, 66 big, union 20, join 6000 correct, dimension 120, 3 files ({counts})",
      counts.strip() == "990/120/7.50/1000.00,66,20,6000,120,3", counts)
t, e = call("ssis_review", path=os.path.join(ex, "out", "ShopExtras.ispac"))
check("review of Extras: no warnings", not e and "REVIEW: 0 warning(s)" in t, t)

fi = os.path.join(W, "files"); inbox = os.path.join(fi, "inbox"); done = os.path.join(fi, "done"); os.makedirs(inbox)
open(os.path.join(inbox, "north.csv"), "w").write('StoreCode,Sku,Counted,CountedOn\nST001,SKU-00037,12,2025-05-02\nST002,"SKU-00074",7,2025-05-02\n')
open(os.path.join(inbox, "south.csv"), "w").write('StoreCode,Sku,Counted,CountedOn\nST003,SKU-00111,4,2025-05-03\nST004,SKU-00148,many,2025-05-03\nST005,SKU-00185,9,2025-05-03\n')
open(os.path.join(inbox, "notes.txt"), "w").write("x")
shutil.copy(os.path.join(KIT, "examples", "Files", "Build.cs"), fi)
t, e = call("ssis_build", source_path=os.path.join(fi, "Build.cs"), args=[os.path.join(fi, "out"), WH], run_packages=["Import_Counts"],
            parameters={"InboxFolder": inbox, "DoneFolder": done})
check("Files build + run (Flat File, error redirect, File System, ADO.NET, ODBC, For Loop, Expression, Execute Package)", not e and "RESULT SUCCESS" in t, t)
counts = sql_scalar("SELECT CONCAT((SELECT COUNT(*) FROM ex.StockCount), ',', (SELECT COUNT(*) FROM ex.StockCountError), ',', (SELECT COUNT(*) FROM ex.StoreAdo), ',', "
                    "(SELECT COUNT(*) FROM ex.StoreOdbc), ',', (SELECT STRING_AGG(CONCAT(Kind, Wave), ' ') WITHIN GROUP (ORDER BY Kind, Wave) FROM ex.Wave), ',', "
                    "(SELECT Sku FROM ex.StockCount WHERE StoreCode = 'ST002'), '|', (SELECT BadLine FROM ex.StockCountError), '|', "
                    "(SELECT STRING_AGG(CONCAT(StoreCode, SourceFile), ' ') WITHIN GROUP (ORDER BY StoreCode) FROM ex.StockCount)) AS c")
files = sorted(os.listdir(inbox)) + ["|"] + (sorted(os.listdir(done)) if os.path.isdir(done) else [])
check(f"Files data: 4 rows, 1 bad line, ADO.NET 20, ODBC 20, child 1-3 + total 6, quoted value, SourceFile ({counts}; {files})",
      counts.strip().replace("\\r\\n", "") == "4,1,20,20,child1 child2 child3 total6,SKU-00074|ST004,SKU-00148,many,2025-05-03|ST001north.csv ST002north.csv ST003south.csv ST005south.csv"
      and files == ["notes.txt", "|", "north.csv", "south.csv"], counts)
t, e = call("ssis_review", path=os.path.join(fi, "out", "StockCounts.ispac"))
check("review of Files: no warnings", not e and "REVIEW: 0 warning(s)" in t, t)

inc = os.path.join(W, "incremental"); os.makedirs(inc); shutil.copy(os.path.join(KIT, "examples", "Incremental", "Build.cs"), inc)
sqlcmd("DROP TABLE IF EXISTS ex.FactSale, ex.StoreDay, ex.StoreDayStage, etl.LoadState, etl.LoadRun")
t, e = call("ssis_build", source_path=os.path.join(inc, "Build.cs"), args=[os.path.join(inc, "out"), WH], run_packages=["*"], parameters={"UpTo": "2025-03-31 12:00:00"})
check("Incremental build + first load", not e and "RESULT SUCCESS" in t, t)
ii = os.path.join(inc, "out", "ShopIncremental.ispac")
t2, e2 = call("ssis_run", ispac=ii, package="Load_NewSales", parameters={"UpTo": "2025-03-31 12:00:00"})
t3, e3 = call("ssis_run", ispac=ii, package="Load_NewSales", parameters={"UpTo": "2025-06-30 23:59:59"})
sqlcmd("UPDATE etl.LoadState SET LoadedUpTo = '2025-06-01'")
t4, e4 = call("ssis_run", ispac=ii, package="Load_NewSales", parameters={"UpTo": "2025-07-31"})
state = sql_scalar("SELECT CONCAT((SELECT COUNT(*) FROM ex.FactSale), ',', (SELECT SUM(Sales) FROM ex.StoreDay), ',', "
                   "IIF((SELECT SUM(Amount) FROM ex.StoreDay) = (SELECT SUM(CAST(Quantity * UnitPrice * (1 - ISNULL(Discount, 0)) AS decimal(12,2))) FROM SsisKitDemo_Src.shop.Sale), 'sums', 'diff'), ',', "
                   "(SELECT STRING_AGG(CONCAT(Outcome, ':', ISNULL(CAST(RowsIn AS varchar), '-')), ' ') WITHIN GROUP (ORDER BY LoadRunID) FROM etl.LoadRun)) AS c")
check(f"Incremental: load, no data, rest, failure logged with the state kept ({state})",
      not e2 and not e3 and e4 and "RESULT FAILURE" in t4 and state.strip() == "6000,6000,sums,loaded:2979 no data:0 loaded:3021 failed:-", state + t4[-400:])
r = subprocess.run([sys.executable, "-I", os.path.join(KIT, "scripts", "inspect.py"), ii], capture_output=True, text=True)
check("inspect.py shows result bindings, ? parameters and conditional/failure flow",
      all(x in r.stdout for x in ("RESULT SingleRow: 0 -> User::LoadedAfter", "PARAM ? #0 <- User::Feed (Input, type 130)", "type 7)",
                                  "WHEN @[User::RowsIn] > 0", "ON FAILURE")), r.stdout + r.stderr)
t, e = call("ssis_build", source_path=write("binding", r'''static class B { static int Main(string[] a) {
  var proj = new SsisProject("Bind"); var c = proj.Package("Child"); c.PackageParam("Batch", System.TypeCode.Int32, 0);
  var p = proj.Package("Parent"); p.Var("N", 1); p.ExecutePackage("EPT Typo", "Child", "Bacth=User::N"); p.ExecutePackage("EPT Missing", "Nope");
  return proj.Save(a[0]) == 0 ? 0 : 2; } }'''), args=[os.path.join(W, "binding", "Bind.ispac")])
check("Execute Package: unknown child parameter and missing child are errors",
      e and "has no parameter Bacth" in t and "package Nope.dtsx is not in the project" in t, t)
t, e = call("ssis_build", source_path=write("filename", r'''using System; static class B { static int Main(string[] a) {
  var proj = new SsisProject("FileNames"); var p = proj.Package("P");
  var ins = new[] { @"C:\in\orders.csv", @"\\srv\share\b.csv", "C:/in/slash.csv", "bare.csv", @"C:\in\", "", @"C:/x\mixed/m.csv" };
  for (int i = 0; i < ins.Length; i++) { p.Var("In" + i, ins[i]); p.ExprVar("Out" + i, "", Ssis.FileName("@[User::In" + i + "]")); }
  for (int i = 0; i < ins.Length; i++) Console.WriteLine("NAME " + i + "=[" + p.Variables["User::Out" + i].Value + "]");
  p.Var("Empty", ""); p.Var("R", "");   // an empty variable at validation time must not fail
  p.ExpressionTask("EXP Name", "@[User::R] = " + Ssis.FileName("@[User::Empty]"));
  Console.WriteLine("ODBC " + proj.Odbc("O", "localhost", "Finance 2026").ConnectionString);
  try { proj.Odbc("Bad", "localhost", "Finance;2026"); } catch (ArgumentException x) { Console.WriteLine("REFUSED " + x.Message); }
  return proj.Save(a[0]) == 0 ? 0 : 2; } }'''), args=[os.path.join(W, "filename", "F.ispac")])
names = re.findall(r"NAME \d+=\[(.*?)\]", t)
check("Ssis.FileName: Windows, UNC, forward slashes, bare, trailing separator, empty, mixed; empty variable validates",
      not e and names == ["orders.csv", "b.csv", "slash.csv", "bare.csv", "", "", "m.csv"] and "VALIDATE P.dtsx: Success" in t, t)
check("Odbc(server, database): newest driver, encrypted, ; refused with advice",
      (lambda o: all(x in o for x in ["Driver={ODBC Driver ", "Server=localhost;", "Database=Finance 2026;", "Trusted_Connection=Yes;",
                                      "Encrypt=Yes;", "TrustServerCertificate=Yes;"]))((re.search(r"^ODBC (.*)$", t, re.M) or [None, ""])[1])
      and "REFUSED" in t and "DSN" in t, t)
bad = write("dropped", r'''using System; using System.IO;
static class B { static int Main(string[] a) {
  var proj = new SsisProject("Dropped"); var src = proj.OleDb("Source", "localhost", "SsisCmp_Source");
  var p = proj.Package("P"); var f = p.DataFlow("DFT");
  f.Derived("DER", f.Source("SRC", src, "SELECT CustomerID FROM Sales.Customer").Out(), new Col("X", "i4", "CustomerID + 1"));
  p.SqlTask("SQL A", src, "SELECT 1"); p.SqlTask("SQL B", src, "SELECT 2");
  return proj.Save(Path.Combine(a[0], "Dropped.ispac")) == 0 ? 0 : 2; } }''')
t, e = call("ssis_build", source_path=bad, args=[os.path.join(W, "dropped", "out")])
t, e = call("ssis_review", path=os.path.join(W, "dropped", "out", "Dropped.ispac"), spec_path=os.path.join(KIT, "benchmarks", "task", "REQUIREMENTS-r2.md"))
check("review flags dropped rows and parallel tasks, lists the spec", e and "go nowhere" in t and "start in parallel" in t and "[ ] " in t, t)
r = subprocess.run([sys.executable, "-I", os.path.join(KIT, "scripts", "review.py"), os.path.join(W, "dropped", "out", "Dropped.ispac")], capture_output=True, text=True)
check("review.py agrees with ssis_review", r.returncode == 1 and "go nowhere" in r.stdout and "start in parallel" in r.stdout, r.stdout + r.stderr)

# Sol 6.1 review of v3: explicit non-English flat-file locale, dropped Union All output, missing spec, build.ps1 edge cases
loc = write("locale", r'''using System; using System.IO;
static class B { static int Main(string[] a) {
  var proj = new SsisProject("Loc"); var src = proj.OleDb("Source", "localhost", "SsisCmp_Source");
  var p = proj.Package("P"); var f = p.DataFlow("DFT");
  var s1 = f.Source("S1", src, "SELECT CustomerID FROM Sales.Customer WHERE CustomerID < 20010");
  var s2 = f.Source("S2", src, "SELECT CustomerID FROM Sales.Customer WHERE CustomerID > 20290");
  f.UnionAll("UA dropped", s1.Out(), s2.Out());
  var s3 = f.Source("S3", src, "SELECT CAST(TotalDue AS numeric(18,2)) AS T FROM Sales.SalesOrderHeader");
  f.FlatFileDest("FF", s3.Out(), "Out CSV", Path.Combine(a[0], "x.csv"));
  p.Connections["Out CSV"].Properties["LocaleID"].SetValue(p.Connections["Out CSV"], 1026);
  return proj.Save(Path.Combine(a[0], "Loc.ispac")) == 0 ? 0 : 2; } }''')
t, e = call("ssis_build", source_path=loc, args=[os.path.join(W, "locale", "out")])
li = os.path.join(W, "locale", "out", "Loc.ispac")
t, e = call("ssis_review", path=li, spec_path=os.path.join(W, "no-such-spec.md"))
check("review: connection locale 1026 flagged inside a 1033 package", "writes with locale 1026" in t, t)
check("review: dropped Union All output is a warning", "WARN" in t and "UA dropped" in t and "go nowhere" in t, t)
check("review: missing spec reported", "requirements file not found" in t, t)
r = subprocess.run([sys.executable, "-I", os.path.join(KIT, "scripts", "review.py"), li, os.path.join(W, "no-such-spec.md")], capture_output=True, text=True)
check("review.py agrees (locale, Union All, missing spec)", all(x in r.stdout for x in ("writes with locale 1026", "UA dropped", "requirements file not found")), r.stdout + r.stderr)
cs2 = os.path.join(W, "cs2"); os.makedirs(cs2, exist_ok=True); shutil.copy(os.path.join(KIT, "benchmarks", "solutions", "CustomerSales", "Build.cs"), cs2)
r = subprocess.run(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", os.path.join(KIT, "scripts", "build.ps1"), "-Source", os.path.join(cs2, "Build.cs"),
                    "-Run", "Stg_Customer", os.path.join(cs2, "out"), WH], capture_output=True, text=True)
check("build.ps1 -Run without -Param", r.returncode == 0 and "RESULT SUCCESS" in r.stdout, r.stdout + r.stderr)
se = write("stderr", 'using System; static class B { static int Main() { Console.Error.WriteLine("boom on stderr"); return 3; } }')
r = subprocess.run(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", os.path.join(KIT, "scripts", "build.ps1"), "-Source", se], capture_output=True, text=True)
check("build.ps1 keeps the generator's exit code when it writes stderr", r.returncode == 3 and "boom on stderr" in r.stdout and "GENERATOR EXIT CODE 3" in r.stdout, f"rc={r.returncode} " + r.stdout + r.stderr)

if os.path.exists(r"C:\Program Files\Microsoft SQL Server\150\DTS\Binn\DTExec.exe"):
    o19 = os.path.join(W, "cs19"); os.makedirs(o19, exist_ok=True); shutil.copy(os.path.join(KIT, "benchmarks", "solutions", "CustomerSales", "Build.cs"), o19)
    t, e = call("ssis_build", source_path=os.path.join(o19, "Build.cs"), args=[os.path.join(o19, "out"), WH], target="2019", run_packages=["Stg_Customer"],
                parameters={"LoadDate": "2026-10-15"}, dtproj_folder=os.path.join(o19, "proj"))
    dtproj = open(os.path.join(o19, "proj", "CustomerSales.dtproj"), encoding="utf-8").read() if os.path.exists(os.path.join(o19, "proj", "CustomerSales.dtproj")) else ""
    check("target 2019: SSIS 15 build, 2019 dtexec run, dtproj SQLServer2019", not e and "RESULT SUCCESS" in t and "SQLServer2019" in dtproj, t)

t, e = call("ssis_doctor")
check("doctor reports SSIS 17 and SQL Server", "SSIS 17 (SQL Server 2025)" in t and "DOCTOR:" in t, t)
t, e = call("ssis_run", ispac=csi, package="Stg_Customer", parameters={"NoSuchParam": "1"})
check("failure isError + raw output", e and "RESULT" in t, t)
print("   ", t.strip().splitlines()[-3:])

# 8b the guide: the skill's text adapted to tools, workflow routing, and the kit's source on request
t, e = call("ssis_guide")
check("guide names no skill scripts", not e and not re.search(r"build\.ps1|run\.ps1|inspect\.py|review\.py|dtproj\.py|doctor\.ps1|<kit>", t),
      "; ".join(t[max(0, m.start() - 60):m.end() + 20] for m in re.finditer(r"build\.ps1|run\.ps1|inspect\.py|review\.py|dtproj\.py|doctor\.ps1|<kit>", t)))
check("guide routes create/change/diagnose/deploy", all(x in t for x in ("## Pick the workflow", "**Create**", "**Change**", "**Diagnose**", "**Deploy**", "## Checking a run", "**Expected failures**")), t[:400])
check("guide does not run every package by default", '[""*""]' not in t and 'run_packages` = [\"*\"]' not in t and "use it only when each package is independent" in t, t[:400])
t, e = call("ssis_guide", section="source Open")
check("guide source <Name>", not e and "public static SsisProject Open(" in t and "SsisKit.cs line" in t, t[:400])
t, e = call("ssis_guide", section="source Out")
check("guide source Out returns exactly its two overloads, not callers", not e and t.count("// SsisKit.cs line") == 2
      and len(re.findall(r"public\s+IDTSOutput100\s+Out\(", t)) == 2 and " Match " not in t and " NoMatch " not in t, t)
t, e = call("ssis_guide", section="source NoSuchHelper")
check("guide source unknown name", "No declaration named 'NoSuchHelper'" in t, t[:400])

# 9 sql_query guard
for q in ["SELECT 1 x; COMMIT", "IF @@TRANCOUNT > 0 COMMIT TRAN", "BACKUP DATABASE x TO DISK='nul'", "EXEC('SEL'+'ECT 1')", "EXEC master..xp_cmdshell 'dir'", "CREATE DATABASE x1"]:
    t, e = call("sql_query", database=WH, sql=q)
    check("refused: " + q[:30], e and t.startswith("REFUSED"), t)
t, e = call("sql_query", database=WH, sql="-- COMMIT in a comment is fine\nSELECT COUNT(*) n FROM stg.Customer; SELECT TOP 1 COLUMN_NAME FROM SsisCmp_Source.INFORMATION_SCHEMA.COLUMNS")
check("read allowed", "(1 rows)" in t and not e, t)
t, e = call("sql_query", database=WH, sql="DELETE FROM etl.PackageRun WHERE 1 = 0; SELECT 1 x")
check("dml rolled back, not error", not e, t)
t, e = call("sql_query", database=WH, sql="SELECT * FROM dbo.NoSuchTable")
check("sql error isError", e and "SQL ERROR" in t, t)

p.stdin.close(); p.wait(10)
print("ALL OK" if ok else "SOME FAILED"); sys.exit(0 if ok else 1)
