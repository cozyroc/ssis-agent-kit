# Adds token counts and API-list-price cost to each g1210*.result.json from the run's Antigravity transcript.
import glob, json, os, re, sys
brain = sys.argv[1]   # ...\antigravity-acp\brain
root = os.path.dirname(os.path.abspath(__file__))
# Google AI Studio list prices per token (standard tier): uncached input, cached input, output
PRICES = {"neon": (3e-6, 1.5e-7, 1.5e-5), "hydrogen": (1.5e-6, 7.5e-8, 7.5e-6)}
# Model calls after the agent's final report are not counted (one run: a stray background command
# woke the session 19 minutes later; its time already ends at the final report).
CUTOFF = {"g121007-geminihydrogen4low-none": "2026-12-10T12:53:29Z"}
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
    acc = mem = 0
    for c in cs:
        for tc in c.get("tool_calls") or []:
            a = json.dumps(tc.get("args", {}))
            if tc["name"] == "run_command" and "acceptance.py" in a: acc += 1
            if re.search(r"\.gemini|\.claude|\.codex|knowledge|memory\.md|MEMORY", a): mem += 1
    d.update(acceptance_commands=acc, memory_tool_calls=mem,
             acceptance_commands_note="tool calls in the transcript whose command line invokes acceptance.py; a few chained it after a build step that could fail, so this is an upper bound on acceptance runs")
    if d["tag"] in CUTOFF: d["token_cutoff"] = CUTOFF[d["tag"]] + " (model calls after the final report excluded)"
    with open(f, "w", encoding="utf-8", newline="\n") as fh: json.dump(d, fh, indent=2); fh.write("\n")
print(len(calls), "transcripts")
