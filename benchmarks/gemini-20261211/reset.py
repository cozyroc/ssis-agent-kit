# usage: reset.py tag  -> archive the run folder as void/<tag>-attemptN, recreate an empty folder (plus start\ project) and a fresh warehouse
import json, os, re, shutil, subprocess, sys, tempfile
B = r"C:\bench\gemini-20261211"; OLD = r"C:\bench\gemini-20261210"; REPO = os.environ["SSIS_AGENT_KIT_REPO"]  # a clone of this repository
tag = sys.argv[1]
c = next(x for x in json.load(open(os.path.join(B, "campaign.json"))) if x["tag"] == tag)
name, db, rnd = c["task"], c["database"], c["round"]
t_old = os.path.join(OLD, "task-g12100" + rnd[-1])
if name == "CustomerSales":
    cs = open(os.path.join(REPO, r"benchmarks\task\setup.sql"), encoding="utf-8-sig").read()
    wh = re.sub(r"\(N'SsisCmp_WH_Toolkit'\), \(N'SsisCmp_WH_Plain'\)", f"(N'{db}')", cs[cs.index("-- Two identical"):])
else:
    wh = open(os.path.join(t_old, "setup.sql"), encoding="utf-8-sig").read().replace(f"SsisCmp_WH_{name}", db)
f = tempfile.NamedTemporaryFile("w", suffix=".sql", delete=False, encoding="utf-8"); f.write(wh); f.close()
r = subprocess.run(["sqlcmd", "-S", ".", "-E", "-b", "-I", "-i", f.name], capture_output=True, text=True); os.unlink(f.name)
if r.returncode: sys.exit(r.stdout + r.stderr)
d = os.path.join(B, tag); os.makedirs(os.path.join(B, "void"), exist_ok=True)
k = 1
while os.path.exists(os.path.join(B, "void", f"{tag}-attempt{k}")): k += 1
shutil.move(d, os.path.join(B, "void", f"{tag}-attempt{k}"))
os.makedirs(d)
start = os.path.join(t_old, "start")
if os.path.isdir(start):
    shutil.copytree(start, d, dirs_exist_ok=True)
    for root, _, files in os.walk(d):
        for fn in files:
            p = os.path.join(root, fn); raw = open(p, "rb").read()
            if f"SsisCmp_WH_{name}".encode() in raw: open(p, "wb").write(raw.replace(f"SsisCmp_WH_{name}".encode(), db.encode()))
print(tag, "reset; old attempt archived as attempt", k)
