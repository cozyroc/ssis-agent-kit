"""Shared acceptance test for the CustomerDim SSIS project (SQL Server 2019). Do not modify.
Usage: acceptance.py --ispac X --dtproj Y --warehouse DB [--work-folder DIR]   (the work folder is not used)"""
import argparse, collections, datetime, os, subprocess, sys, tempfile, zipfile

DTEXEC = r"C:\Program Files\Microsoft SQL Server\150\DTS\Binn\DTExec.exe"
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

def dtexec(load_date):
    r = subprocess.run([DTEXEC, "/Project", a.ispac, "/Package", "LoadDimCustomer.dtsx",
                        "/Set", f"\\Package.Variables[$Project::LoadDate];{load_date}"],
                       capture_output=True, text=True, errors="replace", stdin=subprocess.DEVNULL)
    lines = r.stdout.splitlines()
    errs, on = [], False   # the Description lines of Error blocks (warnings come first and would hide them)
    for l in lines:
        t = l.strip()
        if t.startswith(("Error:", "Warning:", "Information:", "Progress:")): on = t.startswith("Error:")
        elif on and t.startswith("Description:"): errs.append(t)
    errs = errs[:4] or lines[-8:]
    return r.returncode, " / ".join(x.strip() for x in errs if x.strip())

INITIAL = """
TRUNCATE TABLE src.Customer; TRUNCATE TABLE dw.DimCustomer; TRUNCATE TABLE etl.LoadLog;
WITH n AS (SELECT TOP 200 ROW_NUMBER() OVER (ORDER BY (SELECT 1)) i FROM sys.all_objects)
INSERT src.Customer SELECT 1000 + i,
  CASE i % 25 WHEN 0 THEN N'Zo'+NCHAR(235)+N' ' WHEN 7 THEN N'Jos'+NCHAR(233)+N' ' ELSE N'Customer ' END + CAST(i AS nvarchar(10)),
  CHOOSE(i % 8 + 1, N'London', N'Paris', N'Malm'+NCHAR(246)+N'', N'S'+NCHAR(227)+N'o Paulo', N'Berlin', N'Sofia', N'Toronto', N'Krak'+NCHAR(243)+N'w'),
  CHOOSE(i % 3 + 1, 'Retail', 'Wholesale', 'Online'),
  CASE WHEN i % 10 = 0 THEN NULL ELSE N'c' + CAST(i AS nvarchar(10)) + N'@example.com' END
FROM n;"""
FLIP = "Segment = CASE Segment WHEN 'Retail' THEN 'Wholesale' ELSE 'Retail' END"
CHANGES_1 = f"""
UPDATE src.Customer SET City = N'Wien' WHERE CustomerID IN (1003, 1011, 1019, 1027, 1035, 1043, 1051, 1059, 1067);
UPDATE src.Customer SET City = N'Malm'+NCHAR(246)+N'' WHERE CustomerID = 1075 AND City <> N'Malm'+NCHAR(246)+N'';
UPDATE src.Customer SET {FLIP} WHERE CustomerID IN (1003, 1080, 1081, 1082, 1083);
UPDATE src.Customer SET Name = Name + N' Ltd' WHERE CustomerID IN (1011, 1090, 1091, 1092, 1093, 1094, 1095, 1096);
UPDATE src.Customer SET Email = N'new100@example.com' WHERE CustomerID = 1100;
UPDATE src.Customer SET Email = NULL WHERE CustomerID = 1101;
UPDATE src.Customer SET Email = N'other102@example.com' WHERE CustomerID = 1102;
UPDATE src.Customer SET City = City, Name = Name WHERE CustomerID BETWEEN 1110 AND 1120;
DELETE src.Customer WHERE CustomerID BETWEEN 1150 AND 1155;
INSERT src.Customer VALUES (1201, N''+NCHAR(197)+N'ngstr'+NCHAR(246)+N'm 1201', N'Malm'+NCHAR(246)+N'', 'Online', N'a1201@example.com'),
  (1202, N'New 1202', N'Paris', 'Retail', NULL), (1203, N'New 1203', N'Sofia', 'Wholesale', N'n1203@example.com'),
  (1204, N'New 1204', N'Berlin', 'Online', N'n1204@example.com'), (1205, N'New 1205', N'London', 'Retail', N'n1205@example.com'),
  (1206, N'New 1206', N'Toronto', 'Retail', N'n1206@example.com'), (1207, N'New 1207', N'Krak'+NCHAR(243)+N'w', 'Online', NULL);"""
CHANGES_2 = f"""
INSERT src.Customer VALUES (1150, N'Returned 1150', N'Wien', 'Online', N'back1150@example.com');
UPDATE src.Customer SET City = N'S'+NCHAR(227)+N'o Paulo' WHERE CustomerID = 1003;
UPDATE src.Customer SET Name = N'Renamed 1011', Email = N'r1011@example.com' WHERE CustomerID = 1011;
UPDATE src.Customer SET {FLIP} WHERE CustomerID = 1080;
UPDATE src.Customer SET Name = N'Zo'+NCHAR(235)+N' Ltd 1092' WHERE CustomerID = 1092;
DELETE src.Customer WHERE CustomerID = 1201;"""

NULL = "<NULL>"
def source():
    rows = sql(f"SELECT CONCAT(CustomerID, '|', Name, '|', City, '|', Segment, '|', ISNULL(Email, N'{NULL}')) FROM src.Customer")
    out = {}
    for l in rows:
        cid, name, city, seg, email = l.split("|")
        out[int(cid)] = dict(Name=name, City=city, Segment=seg, Email=email)
    return out

def actual():
    return collections.Counter(sql(
        f"SELECT CONCAT(CustomerID, '|', Name, '|', City, '|', Segment, '|', ISNULL(Email, N'{NULL}'), '|', CONVERT(char(10), ValidFrom, 23), "
        "'|', ISNULL(CONVERT(varchar(10), ValidTo, 23), '-'), '|', CAST(IsCurrent AS int)) FROM dw.DimCustomer"))

# --- the expected history, computed independently of SSIS ---------------------------
dim = []   # dicts: CustomerID, Name, City, Segment, Email, ValidFrom, ValidTo, IsCurrent
def expected_load(load_date):
    d = datetime.date.fromisoformat(load_date); prev = (d - datetime.timedelta(days=1)).isoformat()
    src = source(); cur = {r["CustomerID"]: r for r in dim if r["IsCurrent"]}
    n = dict(Inserted=0, NewVersions=0, Updated=0, Closed=0)
    for cid, s in src.items():
        c = cur.get(cid)
        if c is None:
            dim.append(dict(CustomerID=cid, **s, ValidFrom=load_date, ValidTo="-", IsCurrent=1)); n["Inserted"] += 1; continue
        if c["Name"] != s["Name"] or c["Email"] != s["Email"]:
            for r in dim:
                if r["CustomerID"] == cid: r["Name"], r["Email"] = s["Name"], s["Email"]
            n["Updated"] += 1
        if c["City"] != s["City"] or c["Segment"] != s["Segment"]:
            c["ValidTo"], c["IsCurrent"] = prev, 0
            dim.append(dict(CustomerID=cid, **s, ValidFrom=load_date, ValidTo="-", IsCurrent=1)); n["NewVersions"] += 1
    for cid, c in cur.items():
        if cid not in src: c["ValidTo"], c["IsCurrent"] = prev, 0; n["Closed"] += 1
    return n

def expected_rows():
    return collections.Counter("|".join(str(r[k]) for k in ("CustomerID", "Name", "City", "Segment", "Email", "ValidFrom", "ValidTo", "IsCurrent")) for r in dim)

# --- static checks -------------------------------------------------------
check("ispac exists", os.path.isfile(a.ispac), a.ispac)
check("dtproj exists", os.path.isfile(a.dtproj), a.dtproj)
if fails: sys.exit(1)
z = zipfile.ZipFile(a.ispac); names = z.namelist()
check("ispac contains LoadDimCustomer.dtsx", "LoadDimCustomer.dtsx" in names, ", ".join(names))
proj = open(a.dtproj, encoding="utf-8-sig").read()
check("dtproj lists LoadDimCustomer.dtsx", "LoadDimCustomer.dtsx" in proj)
check("dtproj targets SQL Server 2019", "SQLServer2019" in proj)
pkg = z.read("LoadDimCustomer.dtsx").decode("utf-8-sig", "replace") if "LoadDimCustomer.dtsx" in names else ""
allx = "\n".join(z.read(n).decode("utf-8-sig", "replace") for n in names if n.endswith(".dtsx"))
z.close()   # dtexec needs the .ispac unlocked
check("no Script Task / Script Component", "ScriptTask" not in allx and "ScriptComponent" not in allx)
check("a Data Flow with a Lookup, Merge Join or Slowly Changing Dimension",
      any(c in pkg for c in ('"Microsoft.Lookup"', '"Microsoft.MergeJoin"', '"Microsoft.SCD"')))

# --- runtime ---------------------------------------------------------------
def load(label, load_date, note):
    rc, err = dtexec(load_date)
    check(f"{label} ({note}) succeeds with the SQL Server 2019 dtexec", rc == 0, f"rc={rc} {err}")
    n = expected_load(load_date)
    exp, got = expected_rows(), actual()
    missing, extra = exp - got, got - exp
    check(f"{label}: DimCustomer matches the expected history ({sum(exp.values())} rows)", not missing and not extra,
          f"missing {sum(missing.values())}, e.g. {list(missing)[:2]}; unexpected {sum(extra.values())}, e.g. {list(extra)[:2]}")
    want = f"{load_date}|{n['Inserted']}|{n['NewVersions']}|{n['Updated']}|{n['Closed']}"
    log = sql("SELECT TOP 1 CONCAT(CONVERT(char(10), LoadDate, 23), '|', Inserted, '|', NewVersions, '|', Updated, '|', Closed) FROM etl.LoadLog ORDER BY LoadID DESC")
    logs = int(sql("SELECT COUNT(*) FROM etl.LoadLog")[0])
    check(f"{label}: one LoadLog row {want}", log == [want] and logs == load.n, f"got {log}, {logs} rows")
load.n = 0

sql(INITIAL)
load.n = 1; load("run 1", "2026-11-01", "initial load")
sql(CHANGES_1)
load.n = 2; load("run 2", "2026-11-02", "new, changed and removed customers")
load.n = 3; load("run 3", "2026-11-02", "the same again: nothing changes")
sql(CHANGES_2)
load.n = 4; load("run 4", "2026-11-05", "a third version, a returning customer")

print("ALL PASSED" if not fails else f"{len(fails)} FAILED: " + "; ".join(fails))
sys.exit(1 if fails else 0)
