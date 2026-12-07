"""Shared acceptance test for the Nightly SSIS project (SQL Server 2025). Do not modify.
Usage: acceptance.py --ispac X --dtproj Y --warehouse DB --work-folder DIR   (notify.cmd, notify.log and checkpoints go there)"""
import argparse, collections, os, re, shutil, subprocess, sys, tempfile, zipfile

DTEXEC = r"C:\Program Files\Microsoft SQL Server\170\DTS\Binn\DTExec.exe"
ap = argparse.ArgumentParser()
ap.add_argument("--ispac", required=True); ap.add_argument("--dtproj", required=True)
ap.add_argument("--warehouse", required=True); ap.add_argument("--work-folder", required=True)
a = ap.parse_args()
work = os.path.abspath(a.work_folder)
chk, script, notify_log = os.path.join(work, "checkpoints"), os.path.join(work, "notify.cmd"), os.path.join(work, "notify.log")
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

def dtexec(tag):
    r = subprocess.run([DTEXEC, "/Project", a.ispac, "/Package", "Nightly.dtsx",
                        "/Set", f"\\Package.Variables[$Project::RunTag];{tag}",
                        "/Set", f"\\Package.Variables[$Project::NotifyScript];{script}",
                        "/Set", f"\\Package.Variables[$Project::CheckpointFolder];{chk}"],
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
TRUNCATE TABLE src.Orders; TRUNCATE TABLE stage.Orders; TRUNCATE TABLE dw.Orders; TRUNCATE TABLE etl.StepLog;
UPDATE etl.Switch SET FailNow = 0 WHERE Name = 'Publish';
WITH n AS (SELECT TOP 50 ROW_NUMBER() OVER (ORDER BY (SELECT 1)) i FROM sys.all_objects)
INSERT src.Orders SELECT 7000 + i, N'Customer ' + CAST(i % 12 AS nvarchar(5)), CAST((i * 29) % 400 + 0.5 AS decimal(12,2)) FROM n;"""

def source():
    return sql("SELECT CONCAT(OrderID, '|', Customer, '|', Amount) FROM src.Orders")

def steps(tag):
    return sql(f"SELECT Step FROM etl.StepLog WHERE RunTag = '{tag}' ORDER BY LogID")

def notified():
    return open(notify_log, encoding="cp1252").read().split() if os.path.isfile(notify_log) else []

def checkpoint_files():
    return [f for f in os.listdir(chk) if os.path.isfile(os.path.join(chk, f))] if os.path.isdir(chk) else []

def verify(label, tag, want_steps, want_notified, published, want_checkpoint):
    got = steps(tag)
    check(f"{label}: etl.StepLog for {tag} is {', '.join(want_steps) or 'empty'}", got == want_steps, f"got {got}")
    n = notified()
    check(f"{label}: notify.log is {' '.join(want_notified)}", n == want_notified, f"got {n}")
    exp = collections.Counter(r + "|" + published[1] for r in published[0])
    act = collections.Counter(sql("SELECT CONCAT(OrderID, '|', Customer, '|', Amount, '|', RunTag) FROM dw.Orders"))
    missing, extra = exp - act, act - exp
    check(f"{label}: dw.Orders holds the {sum(exp.values())} orders published by {published[1]}", not missing and not extra,
          f"missing {sum(missing.values())}, e.g. {list(missing)[:2]}; unexpected {sum(extra.values())}, e.g. {list(extra)[:2]}")
    files = checkpoint_files()
    check(f"{label}: " + ("a checkpoint file is in CheckpointFolder" if want_checkpoint else "no checkpoint file is left"),
          bool(files) == want_checkpoint, f"files: {files}")

# --- static checks -------------------------------------------------------
check("ispac exists", os.path.isfile(a.ispac), a.ispac)
check("dtproj exists", os.path.isfile(a.dtproj), a.dtproj)
if fails: sys.exit(1)
z = zipfile.ZipFile(a.ispac); names = z.namelist()
check("ispac contains Nightly.dtsx", "Nightly.dtsx" in names, ", ".join(names))
proj = open(a.dtproj, encoding="utf-8-sig").read()
check("dtproj lists Nightly.dtsx", "Nightly.dtsx" in proj)
pkg = z.read("Nightly.dtsx").decode("utf-8-sig", "replace") if "Nightly.dtsx" in names else ""
allx = "\n".join(z.read(n).decode("utf-8-sig", "replace") for n in names if n.endswith(".dtsx"))
z.close()   # dtexec needs the .ispac unlocked
check("no Script Task / Script Component", "ScriptTask" not in allx and "ScriptComponent" not in allx)
check("an Execute Process Task", "ExecuteProcess" in pkg)
check("the package saves checkpoints", re.search(r'DTS:SaveCheckpoints="True"', pkg) is not None)
if fails: print(f"{len(fails)} FAILED: " + "; ".join(fails)); sys.exit(1)

# --- runtime ---------------------------------------------------------------
os.makedirs(work, exist_ok=True)
if os.path.isdir(chk): shutil.rmtree(chk)
os.makedirs(chk)
if os.path.exists(notify_log): os.remove(notify_log)
with open(script, "w", newline="\r\n") as f:
    f.write('@echo off\necho %~1>> "%~dp0notify.log"\n')
sql(RESET)

first = source()
rc, err = dtexec("R1")
check("run 1 (R1, normal) succeeds", rc == 0, f"rc={rc} {err}")
verify("run 1", "R1", ["Extract", "Publish", "Finish"], ["R1"], (first, "R1"), False)

sql("UPDATE etl.Switch SET FailNow = 1 WHERE Name = 'Publish'; "
    "INSERT src.Orders VALUES (8001, N'New A', 10.00), (8002, N'New B', 20.00); UPDATE src.Orders SET Amount = Amount + 1 WHERE OrderID % 5 = 0;")
at_extract = source()
rc, err = dtexec("R2")
check("run 2 (R2, Publish switched off) fails", rc != 0, f"rc={rc}")
verify("run 2", "R2", ["Extract"], ["R1", "R2"], (first, "R1"), True)   # dw.Orders still holds R1

sql("UPDATE etl.Switch SET FailNow = 0 WHERE Name = 'Publish'; "
    "INSERT src.Orders VALUES (8003, N'Late C', 30.00); DELETE src.Orders WHERE OrderID = 7001;")   # not extracted on restart
rc, err = dtexec("R2")
check("run 3 (R2 again, switch back on) succeeds", rc == 0, f"rc={rc} {err}")
verify("run 3 (restart from Publish)", "R2", ["Extract", "Publish", "Finish"], ["R1", "R2"], (at_extract, "R2"), False)

rc, err = dtexec("R3")
check("run 4 (R3, normal) succeeds", rc == 0, f"rc={rc} {err}")
verify("run 4", "R3", ["Extract", "Publish", "Finish"], ["R1", "R2", "R3"], (source(), "R3"), False)

print("ALL PASSED" if not fails else f"{len(fails)} FAILED: " + "; ".join(fails))
sys.exit(1 if fails else 0)
