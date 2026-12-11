# All three Gemini repeats (repeat 1: gemini-20261210, rounds g121001-g121009; repeats 2 and 3: gemini-20261211,
# rounds g121121-g121129 and g121131-g121139) -> one CSV row per run, then the medians per model, task and arm.
# usage: aggregate.py out.csv [folder ...]   (each folder holds the *.result.json files of its runs)
import csv, glob, json, os, statistics, sys
out = sys.argv[1]
folders = sys.argv[2:] or [r"C:\bench\gemini-20261210", r"C:\bench\gemini-20261211"]
SETS = {"CustomerSales": "dev", "Ingest": "dev", "Delta": "dev", "Dimension": "set1", "Reconcile": "set1", "Change": "set1",
        "Regions": "set2", "WideReport": "set2", "Restart": "set2"}
rows = []
for folder in folders:
    for f in sorted(glob.glob(os.path.join(folder, "g121*.result.json"))):
        d = json.load(open(f, encoding="utf-8-sig"))
        tag = d["tag"]; rnd = tag.split("-")[0]
        repeat = 1 if rnd.startswith("g1210") else int(rnd[5])      # g12112N -> 2, g12113N -> 3
        rows.append(dict(arm="kit" if tag.endswith("-skill") else "nokit", task=d["task"], round=rnd, repeat=repeat,
                         tag=tag, model="gemini-4-neon" if "neon" in tag else "gemini-4-hydrogen", passed=d["passed"],
                         seconds=round(d["harness_seconds"]), input_tokens=d["input_tokens"], cached_input_tokens=d["cached_input_tokens"],
                         output_tokens=d["output_tokens"], steps=d["model_calls"], cost_usd=d["cost_usd"],
                         acceptance_runs=d["acceptance_runs"], acceptance_reported=d.get("reported_acceptance_runs") or ""))
rows.sort(key=lambda r: (r["repeat"], r["round"], r["tag"]))
with open(out, "w", newline="", encoding="utf-8") as fh:
    w = csv.DictWriter(fh, fieldnames=list(rows[0]), lineterminator="\n")
    w.writeheader(); w.writerows(rows)
print(len(rows), "rows;", sum(r["passed"] for r in rows), "passed")

med = lambda v: statistics.median(v)
def cell(m, arm, t):
    rs = [r for r in rows if r["model"] == m and r["arm"] == arm and r["task"] == t]
    return dict(n=len(rs), passed=sum(r["passed"] for r in rs), seconds=med([r["seconds"] for r in rs]),
                cost=med([r["cost_usd"] for r in rs]), acc=med([r["acceptance_runs"] for r in rs]),
                out=med([r["output_tokens"] for r in rs]), first=sum(r["acceptance_runs"] == 1 and r["passed"] for r in rs),
                accsum=sum(r["acceptance_runs"] for r in rs), runs=sorted(r["seconds"] for r in rs))
for m in ["gemini-4-neon", "gemini-4-hydrogen"]:
    print("\n" + m)
    tot = {}
    for t, s in SETS.items():
        k, n = cell(m, "kit", t), cell(m, "nokit", t)
        print(f"  {t:13} {s:4} kit {k['passed']}/{k['n']} {k['seconds']:6.0f}s ${k['cost']:.2f} acc {k['acc']:g} {k['runs']} | "
              f"nokit {n['passed']}/{n['n']} {n['seconds']:6.0f}s ${n['cost']:.2f} acc {n['acc']:g} {n['runs']} | "
              f"saved {1 - k['seconds'] / n['seconds']:.0%} {1 - k['cost'] / n['cost']:.0%}")
        for arm, c in (("kit", k), ("nokit", n)):
            a = tot.setdefault((s, arm), dict(seconds=0, cost=0, out=0, first=0, accsum=0, n=0, passed=0))
            for f in ("seconds", "cost", "out", "first", "accsum", "n", "passed"): a[f] += c[f]
    for s in ("set2", "set1", "dev"):
        k, n = tot[(s, "kit")], tot[(s, "nokit")]
        print(f"  {s} sum of medians: kit {k['seconds']:.0f}s ${k['cost']:.2f} | nokit {n['seconds']:.0f}s ${n['cost']:.2f} | "
              f"saved {1 - k['seconds'] / n['seconds']:.0%} time, {1 - k['cost'] / n['cost']:.0%} cost, {1 - k['out'] / n['out']:.0%} output tokens; "
              f"first-try passes kit {k['first']}/{k['n']} nokit {n['first']}/{n['n']}; acceptance runs kit {k['accsum']} nokit {n['accsum']}; "
              f"passed kit {k['passed']}/{k['n']} nokit {n['passed']}/{n['n']}")
for arm in ("kit", "nokit"):
    rs = [r for r in rows if r["arm"] == arm]
    print(arm, "all runs:", sum(r["passed"] for r in rs), "/", len(rs), "passed;", sum(r["acceptance_runs"] == 1 and r["passed"] for r in rs),
          "first try;", sum(r["acceptance_runs"] for r in rs), "acceptance runs; total", sum(r["seconds"] for r in rs), "s, $%.2f" % sum(r["cost_usd"] for r in rs))
