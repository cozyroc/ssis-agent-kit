# Adds token counts and API-list-price cost to each g1210*.result.json from the run's Antigravity transcript.
import glob, json, os, re, sys
brain = sys.argv[1]   # ...\antigravity-acp\brain
root = os.path.dirname(os.path.abspath(__file__))
# Google AI Studio list prices per token (standard tier): uncached input, cached input, output
PRICES = {"neon": (3e-6, 1.5e-7, 1.5e-5), "hydrogen": (1.5e-6, 7.5e-8, 7.5e-6)}
# Model calls after the agent's final report are not counted (one run: a stray background command
# woke the session 19 minutes later; its time already ends at the final report).
CUTOFF = {"g121007-geminihydrogen4low-none": "2026-12-10T12:53:29Z"}

# Output that shows acceptance.py actually ran: its verdict, its FAIL lines, or a traceback from inside it.
RAN = re.compile(r"ALL PASSED|\b\d+ FAILED\b|^FAIL |acceptance\.py\", line", re.M)
def acceptance(convdir, cutoff):
    st = [json.loads(l) for l in open(os.path.join(convdir, ".system_generated", "logs", "transcript_full.jsonl"), encoding="utf-8")]
    cmds = runs = 0
    for i, s in enumerate(st):
        if s["created_at"] > cutoff: break
        for tc in s.get("tool_calls") or []:
            if tc["name"] != "run_command" or "acceptance.py" not in json.dumps(tc["args"]): continue
            cmds += 1
            outs = []
            for x in st[i + 1:i + 3 + len(s["tool_calls"])]:   # the tool results follow the call
                if x["type"] == "PLANNER_RESPONSE": break
                c = str(x.get("content", ""))
                m = re.search(r"task id: [^/\s]+/(task-\d+)", c)   # a background command logs to tasks/task-K.log
                if m:
                    p = os.path.join(convdir, ".system_generated", "tasks", m.group(1) + ".log")
                    if os.path.exists(p): c += open(p, encoding="utf-8", errors="replace").read()
                outs.append(c)
            if any(RAN.search(o) for o in outs): runs += 1
    return cmds, runs

calls = {}
for conv in os.listdir(brain):
    f = os.path.join(brain, conv, ".system_generated", "logs", "transcript_full.jsonl")
    if not os.path.exists(f): continue
    steps = [json.loads(l) for l in open(f, encoding="utf-8")]
    tags = set(re.findall(r"g1210\d\d-gemini\w+?4low-(?:skill|none)", steps[0].get("content", "")))
    if len(tags) != 1: continue
    tag = tags.pop()
    assert tag not in calls, "two transcripts for " + tag
    calls[tag] = (conv, [s for s in steps if "input_tokens" in s and s["created_at"] <= CUTOFF.get(tag, "9999")])
for f in sorted(glob.glob(os.path.join(root, "g1210*.result.json"))):
    d = json.load(open(f, encoding="utf-8-sig"))
    conv, cs = calls[d["tag"]]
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
    acc_cmds, acc_runs = acceptance(os.path.join(brain, conv), CUTOFF.get(d["tag"], "9999"))
    mem = 0
    for c in cs:
        for tc in c.get("tool_calls") or []:
            if re.search(r"\.gemini|\.claude|\.codex|knowledge|memory\.md|MEMORY", json.dumps(tc.get("args", {}))): mem += 1
    d.pop("acceptance_commands_note", None)
    d.update(acceptance_runs=acc_runs, acceptance_commands=acc_cmds, memory_tool_calls=mem,
             acceptance_note="acceptance_runs: commands invoking acceptance.py whose output shows the test ran (a verdict line, FAIL lines "
                             "or a traceback from acceptance.py); acceptance_commands also counts commands that failed before reaching it")
    if d["tag"] in CUTOFF: d["token_cutoff"] = CUTOFF[d["tag"]] + " (model calls after the final report excluded)"
    with open(f, "w", encoding="utf-8", newline="\n") as fh: json.dump(d, fh, indent=2); fh.write("\n")
print(len(calls), "transcripts")
