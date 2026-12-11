# Adds token counts and API-list-price cost to each g121*.result.json from the run's Antigravity transcript.
import glob, json, os, re, sys
brain = sys.argv[1]   # ...\antigravity-acp\brain
root = os.path.dirname(os.path.abspath(__file__))
# Google AI Studio list prices per token (standard tier): uncached input, cached input, output
PRICES = {"neon": (3e-6, 1.5e-7, 1.5e-5), "hydrogen": (1.5e-6, 7.5e-8, 7.5e-6)}
# Model calls after the agent's final report are not counted (one run: a stray background command
# woke the session 19 minutes later; its time already ends at the final report).
CUTOFF = {"g121007-geminihydrogen4low-none": "2026-12-10T12:53:29Z"}

# Each tool call's result is the k-th GENERIC step after the model call that made it (same order).
# A background command's output is in tasks/task-K.log. An acceptance run is a run_command whose
# CommandLine invokes acceptance.py and whose own output shows the test ran.
PASS = re.compile(r"ALL PASSED")
FAIL = re.compile(r"\b\d+ FAILED\b|^FAIL ", re.M)
CRASH = re.compile(r"acceptance\.py\", line")
def acceptance(convdir, cutoff):
    st = [json.loads(l) for l in open(os.path.join(convdir, ".system_generated", "logs", "transcript_full.jsonl"), encoding="utf-8")]
    out = {"passed": 0, "failed": 0, "incomplete": 0, "not_reached": 0}
    for i, s in enumerate(st):
        if s["created_at"] > cutoff: break
        tcs = s.get("tool_calls") or []
        if s["type"] != "PLANNER_RESPONSE" or not tcs: continue
        results = []
        for x in st[i + 1:]:
            if x["type"] == "PLANNER_RESPONSE": break
            if x["type"] == "GENERIC": results.append(str(x.get("content", "")))
        assert len(results) == len(tcs), (convdir, s["step_index"])
        for tc, res in zip(tcs, results):
            if tc["name"] != "run_command" or "acceptance.py" not in tc["args"].get("CommandLine", ""): continue
            m = re.search(r"task id: [^/\s]+/(task-\d+)", res)
            if m:
                p = os.path.join(convdir, ".system_generated", "tasks", m.group(1) + ".log")
                if os.path.exists(p): res += open(p, encoding="utf-8", errors="replace").read()
            out["passed" if PASS.search(res) else "failed" if FAIL.search(res) else "incomplete" if CRASH.search(res) else "not_reached"] += 1
    return out

calls, voided = {}, []
for conv in os.listdir(brain):
    f = os.path.join(brain, conv, ".system_generated", "logs", "transcript_full.jsonl")
    if not os.path.exists(f): continue
    steps = [json.loads(l) for l in open(f, encoding="utf-8")]
    tags = set(re.findall(r"g121[01]\d\d-gemini\w+?4low-(?:skill|none)", steps[0].get("content", "")))
    if len(tags) != 1: continue
    tag = tags.pop()
    # A tag can have several transcripts: voided launches (bad prep path, quota stop, accidental 5th slot;
    # see VOID.md and notes.md) were rerun from a fresh folder and database. The valid run is always the
    # last launch, so keep the transcript that started latest and list the others as voided.
    start = steps[0]["created_at"]
    if tag in calls and calls[tag][2] > start:
        voided.append((tag, conv)); continue
    if tag in calls: voided.append((tag, calls[tag][0]))
    calls[tag] = (conv, [s for s in steps if "input_tokens" in s and s["created_at"] <= CUTOFF.get(tag, "9999")], start)
for f in sorted(glob.glob(os.path.join(root, "g121*.result.json"))):
    d = json.load(open(f, encoding="utf-8-sig"))
    conv, cs, _ = calls[d["tag"]]
    m = "neon" if "neon" in d["tag"] else "hydrogen"
    assert {c["model"] for c in cs} == {f"gemini-4-{m}-low"}, (d["tag"], {c["model"] for c in cs})
    unc = sum(c["input_tokens"] for c in cs); cached = sum(c.get("cache_read_tokens", 0) for c in cs)
    out = sum(c.get("output_tokens", 0) for c in cs)
    pi, pc, po = PRICES[m]
    d.update(input_tokens=unc + cached, cached_input_tokens=cached, output_tokens=out, model_calls=len(cs),
             cost_usd=round(unc * pi + cached * pc + out * po, 4),
             token_source="Antigravity transcript (logs/transcript_full.jsonl, per model call: input_tokens = uncached, cache_read_tokens, output_tokens)",
             antigravity_conversation=conv,
             pricing=f"Google AI Studio list price, gemini-4-{m}, standard tier (USD per 1M: input {pi*1e6:g}, cached input {pc*1e6:g}, output {po*1e6:g})")
    acc = acceptance(os.path.join(brain, conv), CUTOFF.get(d["tag"], "9999"))
    acc_runs = acc["passed"] + acc["failed"] + acc["incomplete"]
    mem = 0
    for c in cs:
        for tc in c.get("tool_calls") or []:
            if re.search(r"\.gemini|\.claude|\.codex|knowledge|memory\.md|MEMORY", json.dumps(tc.get("args", {}))): mem += 1
    d.pop("acceptance_commands_note", None)
    d.pop("acceptance_commands", None)
    d.update(acceptance_runs=acc_runs, acceptance_outcomes=acc, memory_tool_calls=mem,
             acceptance_note="acceptance_runs: run_command calls whose CommandLine invokes acceptance.py and whose own output shows the test ran "
                             "(passed, failed, or incomplete = traceback from inside acceptance.py); not_reached = the chained build failed first")
    if d["tag"] in CUTOFF: d["token_cutoff"] = CUTOFF[d["tag"]] + " (model calls after the final report excluded)"
    with open(f, "w", encoding="utf-8", newline="\n") as fh: json.dump(d, fh, indent=2); fh.write("\n")
print(len(calls), "transcripts;", len(voided), "voided transcripts skipped:")
for t, c in sorted(voided): print("  void", t, c)
