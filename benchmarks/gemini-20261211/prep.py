# Prepare repeats 2 and 3 of the Gemini campaign exactly like gemini-20261210:
# same kit snapshot, task copies re-pathed, fresh warehouses, prompts derived from the original prompt files.
import json, os, re, shutil, subprocess, sys, tempfile
OLD = r"C:\bench\gemini-20261210"; NEW = r"C:\bench\gemini-20261211"
REPO = os.environ["SSIS_AGENT_KIT_REPO"]  # a clone of this repository
TASKS = {1: "CustomerSales", 2: "Ingest", 3: "Delta", 4: "Dimension", 5: "Reconcile", 6: "Change", 7: "Regions", 8: "WideReport", 9: "Restart"}
camp = json.load(open(os.path.join(OLD, "campaign.json"), encoding="utf-8-sig"))
cs = open(os.path.join(REPO, r"benchmarks\task\setup.sql"), encoding="utf-8-sig").read()
cs_wh = cs[cs.index("-- Two identical"):]
def sql(text):
    f = tempfile.NamedTemporaryFile("w", suffix=".sql", delete=False, encoding="utf-8"); f.write(text); f.close()
    r = subprocess.run(["sqlcmd", "-S", ".", "-E", "-b", "-I", "-i", f.name], capture_output=True, text=True)
    os.unlink(f.name)
    if r.returncode: sys.exit(r.stdout + r.stderr)
def sub(s, o, n):  # o/n: old/new round
    return s.replace(OLD, NEW).replace(o, n)
out = []
for rep in (2, 3):
    for i, name in TASKS.items():
        o, n = f"g12100{i}", f"g1211{rep}{i}"
        t_old, t_new = os.path.join(OLD, "task-" + o), os.path.join(NEW, "task-" + n)
        if os.path.exists(t_new): shutil.rmtree(t_new)
        shutil.copytree(t_old, t_new)
        for root, _, files in os.walk(t_new):
            for fn in files:
                p = os.path.join(root, fn)
                try: s = open(p, encoding="utf-8").read()
                except UnicodeDecodeError: continue
                if OLD in s: open(p, "w", encoding="utf-8", newline="").write(s.replace(OLD, NEW))
        k_new = os.path.join(NEW, "kit-" + n)
        if os.path.exists(k_new): shutil.rmtree(k_new)
        shutil.copytree(os.path.join(OLD, "kit-" + o), k_new)
        for c in [c for c in camp if c["round"] == o]:
            tag = c["tag"].replace(o, n); db = c["database"].replace(o, n)
            wh = (re.sub(r"\(N'SsisCmp_WH_Toolkit'\), \(N'SsisCmp_WH_Plain'\)", f"(N'{db}')", cs_wh) if name == "CustomerSales"
                  else open(os.path.join(t_old, "setup.sql"), encoding="utf-8-sig").read().replace(f"SsisCmp_WH_{name}", db))
            sql(wh)
            d = os.path.join(NEW, tag)
            if os.path.exists(d): shutil.rmtree(d)
            os.makedirs(d)
            start = os.path.join(t_old, "start")
            if os.path.isdir(start):
                shutil.copytree(start, d, dirs_exist_ok=True)
                for root, _, files in os.walk(d):
                    for fn in files:
                        p = os.path.join(root, fn)
                        try: s = open(p, encoding="utf-8-sig").read()
                        except UnicodeDecodeError: continue
                        if f"SsisCmp_WH_{name}" in s:
                            raw = open(p, "rb").read()
                            open(p, "wb").write(raw.replace(f"SsisCmp_WH_{name}".encode(), db.encode()))
            pr = open(os.path.join(OLD, c["tag"] + ".prompt.txt"), encoding="utf-8-sig").read()
            open(os.path.join(NEW, tag + ".prompt.txt"), "w", encoding="utf-8").write(sub(pr, o, n))
            out.append(dict(c, round=n, tag=tag, database=db, repeat=rep,
                            prompt=os.path.join(NEW, tag + ".prompt.txt"), folder=d, status="prepared"))
json.dump(out, open(os.path.join(NEW, "campaign.json"), "w"), indent=2)
p = json.load(open(os.path.join(OLD, "protocol.json"), encoding="utf-8-sig")); p["repeats"] = "2 and 3 (repeat 1 in gemini-20261210)"
json.dump(p, open(os.path.join(NEW, "protocol.json"), "w"), indent=2)
print(len(out), "runs prepared")
