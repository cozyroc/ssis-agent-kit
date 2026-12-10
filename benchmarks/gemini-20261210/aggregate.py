import csv, glob, json, os, statistics, sys
root = r"C:\bench\gemini-20261210"
out = sys.argv[1]
rows = []
for f in sorted(glob.glob(os.path.join(root, "g1210*.result.json"))):
    d = json.load(open(f, encoding="utf-8-sig"))
    tag = d["tag"]
    rows.append(dict(arm="kit" if tag.endswith("-skill") else "nokit", task=d["task"], round=tag.split("-")[0],
                     tag=tag, model="gemini-4-neon" if "neon" in tag else "gemini-4-hydrogen", passed=d["passed"],
                     seconds=round(d["harness_seconds"]), input_tokens=d["input_tokens"], cached_input_tokens=d["cached_input_tokens"],
                     output_tokens=d["output_tokens"], steps=d["model_calls"], cost_usd=d["cost_usd"],
                     acceptance_runs=d["acceptance_commands"], acceptance_reported=d.get("reported_acceptance_runs") or ""))
with open(out, "w", newline="", encoding="utf-8") as fh:
    w = csv.DictWriter(fh, fieldnames=list(rows[0]), lineterminator="\n")
    w.writeheader(); w.writerows(rows)
print(len(rows), "rows")
for m in ["gemini-4-neon", "gemini-4-hydrogen"]:
    k = {r["task"]: r["seconds"] for r in rows if r["model"] == m and r["arm"] == "kit"}
    n = {r["task"]: r["seconds"] for r in rows if r["model"] == m and r["arm"] == "nokit"}
    both = [t for t in k if t in n]
    saves = [1 - k[t] / n[t] for t in both]
    print(m, "tasks", len(both), "kit", sum(k[t] for t in both), "nokit", sum(n[t] for t in both),
          "total saved %.0f%%" % (100 * (1 - sum(k[t] for t in both) / sum(n[t] for t in both))),
          "median per-task %.0f%%" % (100 * statistics.median(saves)) if saves else "")
    for t in both: print("  ", t, k[t], n[t], "%.0f%%" % (100 * (1 - k[t] / n[t])))
