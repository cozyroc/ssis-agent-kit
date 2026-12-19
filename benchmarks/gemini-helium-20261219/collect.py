# usage: collect.py [tag ...]  (pass only finished runs while others are still going)
# Collects Gemini Helium runs: for each h1219* tag, re-runs the acceptance test (verify.py) and reads tokens and time from
# its Antigravity transcript. Writes helium-runs.csv in the columns of benchmarks/gemini-g121001-g121139.csv.
# Time: the delegated task's request to its completion as T3 Code recorded them (harness-times.tsv), as for Neon/Hydrogen.
# Cost: Google AI Studio list price for Gemini Helium, standard tier, same as Gemini 4 Hydrogen: per 1M tokens
# $1.50 uncached input, $0.075 cached input, $7.50 output.
import csv, glob, json, os, re, subprocess, sys
from datetime import datetime
B = os.path.dirname(os.path.abspath(__file__))
BRAIN = os.environ["ANTIGRAVITY_BRAIN"]   # the Antigravity provider's antigravity-acp\brain folder (one subfolder per conversation)
# h121921 kit wrote its whole project to a misspelled sibling folder (underscore); same warehouse, no other folder touched
FOLDER = {"h121921-geminiheliumlow-skill": r"C:\bench\helium-20261219\h121921-geminiheliumlow_skill"}
TASK = {"1": "Regions", "2": "WideReport", "3": "Restart"}
PI, PC, PO = 1.5e-6, 7.5e-8, 7.5e-6
ts = lambda s: datetime.fromisoformat(s.replace("Z", "+00:00"))
runs = {}
for conv in os.listdir(BRAIN):
    f = os.path.join(BRAIN, conv, ".system_generated", "logs", "transcript_full.jsonl")
    if not os.path.exists(f): continue
    st = [json.loads(l) for l in open(f, encoding="utf-8")]
    tags = set(re.findall(r"h1219\d\d-geminiheliumlow-(?:skill|none)", st[0].get("content", "")))
    if len(tags) != 1: continue
    tag = tags.pop()
    if tag in runs and runs[tag]["start"] > st[0]["created_at"]: continue   # keep the latest launch
    cs = [s for s in st if "input_tokens" in s]
    assert {c["model"] for c in cs} <= {"gemini-helium-low"}, (tag, {c["model"] for c in cs})
    acc = sum(1 for s in st for tc in (s.get("tool_calls") or [])
              if tc.get("name") == "run_command" and "acceptance.py" in tc.get("args", {}).get("CommandLine", ""))
    runs[tag] = dict(conv=conv, start=st[0]["created_at"], end=st[-1]["created_at"], calls=len(cs), acc=acc,
                     unc=sum(c["input_tokens"] for c in cs), cached=sum(c.get("cache_read_tokens", 0) for c in cs),
                     out=sum(c.get("output_tokens", 0) for c in cs))
HARNESS = {l.split("\t")[0]: l.split("\t")[1:3] for l in open(os.path.join(B, "harness-times.tsv"), encoding="utf-8").read().splitlines()[1:]}
only = set(sys.argv[1:])   # tags of finished runs only: verify.py resets the run's warehouse
rows = []
for tag in sorted(t for t in runs if not only or t in only):
    r = runs[tag]; rnd, _, arm = tag.split("-")
    v = subprocess.run([sys.executable, "-I", os.path.join(B, "verify.py"), tag] + ([FOLDER[tag]] if tag in FOLDER else []), capture_output=True, text=True)
    m = re.search(r"PASS lines: (\d+) exit (\d+)", v.stdout)
    passed = bool(m) and m.group(2) == "0" and "ALL PASSED" in v.stdout
    rows.append(dict(arm="kit" if arm == "skill" else "nokit", task=TASK[rnd[-1]], round=rnd, repeat=int(rnd[-2]) + 1, tag=tag,
                     model="gemini-helium", passed=passed, seconds=round((ts(HARNESS[tag][1].strip()) - ts(HARNESS[tag][0])).total_seconds()),
                     input_tokens=r["unc"] + r["cached"], cached_input_tokens=r["cached"], output_tokens=r["out"], steps=r["calls"],
                     cost_usd=round(r["unc"] * PI + r["cached"] * PC + r["out"] * PO, 4), acceptance_runs=r["acc"],
                     acceptance_reported=""))
    print(tag, "PASS" if passed else "FAIL " + v.stdout[-300:], rows[-1]["seconds"], "s", rows[-1]["cost_usd"], "$", r["acc"], "acc", r["conv"])
with open(os.path.join(B, "helium-runs.csv"), "w", newline="", encoding="utf-8") as f:
    w = csv.DictWriter(f, fieldnames=list(rows[0])); w.writeheader(); w.writerows(rows)
