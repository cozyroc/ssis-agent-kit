"""Per-run metrics from agent logs (Codex rollouts, Claude Code transcripts).

For every run folder tag (e.g. r4-astra-kit) it finds each agent log whose prompt names that folder and reports:
wall time, time to the first ALL PASSED, tool steps, acceptance runs (failed), build failures, reads of SsisKit.cs,
input/output tokens, cached input tokens, the cost at API list prices (PRICES below), MCP tool calls, and the size of the
agent's Build.cs.

Usage: python -I metrics.py --runs runs.json --bench <bench folder> --claude-projects <dir> [--exclude <orchestrator session id>] [--codex-home ~/.codex] > results.csv
runs.json: [{"tag": "r4-astra-kit", "round": "r4", "arm": "skill", "model": "...", "effort": "low"}, ...]
"""
import argparse, csv, glob, json, os, re, sys
from datetime import datetime

BAD = re.compile(r"BUILD FAILED|GENERATOR EXIT CODE|SAVE FAILED|: Failure|error CS\d+")
MCP = re.compile(r"\S*?(ssis_(?:guide|build|run|inspect|write_dtproj)|sql_query)")

# USD per 1M tokens: input, cached input (cache read), output. Claude cache writes: 1.25x input (5 min), 2x input (1 h).
# Claude: Anthropic's price list. GPT: third-party price guides of 2026-12 (OpenAI's page was not reachable).
PRICES = {"claude-opus-5-5": (4, 0.20, 20), "claude-sonnet-5-5": (2, 0.10, 10), "claude-haiku-5-5": (0.10, 0.01, 0.50),
          "gpt-6.3-astra": (8, 0.40, 40), "gpt-6.2-astra": (8, 0.40, 40), "gpt-6.2-sol": (2, 0.10, 10), "gpt-6.1-terra": (1, 0.05, 5), "gpt-6-luna": (0.10, 0.01, 0.50)}

def price(model):
    for k, v in PRICES.items():
        if model and model.startswith(k): return v
    return None

def ts(s): return datetime.fromisoformat(s.replace("Z", "+00:00"))

def scan(kind, path, model=None):
    rows = [json.loads(l) for l in open(path, encoding="utf-8") if l.strip()]
    t = [ts(r["timestamp"]) for r in rows if r.get("timestamp")]
    start, end = t[0], t[-1]
    m = dict(steps=0, acc=0, accfail=0, first=None, buildfail=0, libread=0, tin=0, tout=0, tcache=0, mcp=0)
    usage, last, calls, sessions = {}, {"t": ""}, {}, {}
    def call(text, cid=None):
        m["steps"] += 1; last["t"] = text
        poll = re.search(r"write_stdin\(\{[^}]*session_id\s*:\s*(\d+)", text)   # Codex polling a command still running
        if cid: calls[cid] = sessions.get(poll.group(1), text) if poll else text
        if kind == "claude" and MCP.match(text): m["mcp"] += 1
        if "SsisKit.cs" in text and re.search(r"Read|Get-Content|cat |sed |rg |grep |Select-String", text): m["libread"] += 1
    def out(text, when, cid=None):
        cmd = calls.get(cid, last["t"])   # the call this output answers (calls can run in parallel)
        for sid in re.findall(r"SESSION_ID (\d+)", text): sessions[sid] = cmd   # later polls of this session belong to cmd
        src = "check(" in text or "def check" in text          # the agent printed acceptance.py source, not its output
        # an acceptance run = output of a command that runs acceptance.py (not a read of REQUIREMENTS.md, which quotes "ALL PASSED")
        ran = re.search(r"acceptance\.py", cmd) and not re.search(r"Get-Content|cat |\"file_path\"|sed -n|Select-String|rg ", cmd)
        if ran and not src and ("ALL PASSED" in text or re.search(r"\d+ FAILED", text)):
            m["acc"] += 1
            if "ALL PASSED" in text: m["first"] = m["first"] or when
            else: m["accfail"] += 1
        # a build failure = failure text in the output of a build command (not of a command that printed docs or scripts)
        # the build script's own source contains "BUILD FAILED": an agent that printed it did not fail a build
        if BAD.search(text) and re.search(r"build\.ps1|Build\.exe|csc|ssis_build", cmd) and "Write-Host 'BUILD FAILED" not in text \
                and not re.search(r"Get-Content|cat |Read |sed -n|SKILL\.md", cmd[:160]): m["buildfail"] += 1
    for r in rows:
        if kind == "codex":
            p = r.get("payload") or {}
            if p.get("type") in ("function_call", "custom_tool_call"): call((p.get("name") or "") + " " + (p.get("arguments") or p.get("input") or ""), p.get("call_id"))
            if p.get("type") in ("function_call_output", "custom_tool_call_output"): out(json.dumps(p.get("output")), ts(r["timestamp"]), p.get("call_id"))
            if (p.get("item") or {}).get("type") == "McpToolCall": m["mcp"] += 1     # Codex runs MCP calls inside its exec tool
            if p.get("type") == "token_count" and p.get("info"):
                u = p["info"]["total_token_usage"]   # input_tokens includes cached_input_tokens; output_tokens includes reasoning
                m["tin"], m["tout"], m["tcache"] = u["input_tokens"], u["output_tokens"], u.get("cached_input_tokens", 0)
        else:
            msg = r.get("message") or {}
            if r.get("type") == "assistant":
                usage[msg.get("id")] = dict(msg.get("usage") or {}, model=msg.get("model"))
                for c in msg.get("content", []):
                    if isinstance(c, dict) and c.get("type") == "tool_use": call(c["name"] + " " + json.dumps(c["input"]), c.get("id"))
            if r.get("type") == "user" and isinstance(msg.get("content"), list):
                for c in msg["content"]:
                    if isinstance(c, dict) and c.get("type") == "tool_result": out(json.dumps(c.get("content")), ts(r["timestamp"]), c.get("tool_use_id"))
    if usage:
        m["tin"] = sum(u.get("input_tokens", 0) + u.get("cache_read_input_tokens", 0) + u.get("cache_creation_input_tokens", 0) for u in usage.values())
        m["tout"] = sum(u.get("output_tokens", 0) for u in usage.values())
        m["tcache"] = sum(u.get("cache_read_input_tokens", 0) for u in usage.values())
        cost = 0.0
        for u in usage.values():
            pr = price(u.get("model"))
            if not pr: cost = None; break
            cc = u.get("cache_creation") or {}
            w1h = cc.get("ephemeral_1h_input_tokens", 0); w5m = u.get("cache_creation_input_tokens", 0) - w1h
            cost += (u.get("input_tokens", 0) * pr[0] + w5m * pr[0] * 1.25 + w1h * pr[0] * 2
                     + u.get("cache_read_input_tokens", 0) * pr[1] + u.get("output_tokens", 0) * pr[2]) / 1e6
        m["cost_usd"] = round(cost, 3) if cost is not None else ""
    elif price(model):
        pr = price(model)
        m["cost_usd"] = round(((m["tin"] - m["tcache"]) * pr[0] + m["tcache"] * pr[1] + m["tout"] * pr[2]) / 1e6, 3)
    m["minutes"] = round((end - start).total_seconds() / 60, 2)
    m["first_pass_min"] = round((m["first"] - start).total_seconds() / 60, 2) if m["first"] else ""
    m["started"] = start.isoformat(timespec="seconds")
    del m["first"]
    return m

def logs(tag, codex_home, claude_projects):
    found = []
    for f in sorted(glob.glob(os.path.join(codex_home, "sessions", "*", "*", "*", "*.jsonl")) + glob.glob(os.path.join(codex_home, "archived_sessions", "*.jsonl"))):
        with open(f, encoding="utf-8") as h: head = h.read()
        if re.search(re.escape(tag) + r"(?![\w-])", head): found.append(("codex", f))
    for f in glob.glob(os.path.join(claude_projects, "*.jsonl")):
        with open(f, encoding="utf-8") as h: head = h.read(30000)
        if any(x in f for x in EXCLUDE): continue
        if re.search(re.escape(tag) + r"(?![\w-])", head): found.append(("claude", f))
    # an agent that lists the bench folder names other runs' tags too: when some log ran in the run's own folder, keep only those
    own = [(k, f) for k, f in found if k == "codex" and re.search(r'"cwd":"[^"]*\\\\' + re.escape(tag) + '"', open(f, encoding="utf-8").readline())]
    return own or found

def code(bench, tag):
    p = os.path.join(bench, tag, "Build.cs")
    if not os.path.exists(p): return {}
    s = open(p, encoding="utf-8", errors="replace").read()
    return dict(build_cs_lines=s.count("\n"), hand_escapes=s.count("\\\\"), kit_string_helpers=len(re.findall(r"Ssis\.(Str|Cat|PathJoin)\(", s)))

ap = argparse.ArgumentParser()
ap.add_argument("--runs", required=True); ap.add_argument("--bench", required=True)
ap.add_argument("--codex-home", default=os.path.expanduser("~/.codex"))
ap.add_argument("--claude-projects", required=True)
ap.add_argument("--exclude", action="append", default=[], help="session id(s) of the orchestrating session, whose transcript names every tag")
a = ap.parse_args()
EXCLUDE = a.exclude
cols = ["round", "arm", "model", "effort", "tag", "log", "started", "minutes", "first_pass_min", "acc", "accfail", "steps", "buildfail",
        "libread", "mcp", "tin", "tout", "tcache", "cost_usd", "build_cs_lines", "hand_escapes", "kit_string_helpers", "note"]
w = csv.DictWriter(sys.stdout, cols, extrasaction="ignore", lineterminator="\n"); w.writeheader()
for run in json.load(open(a.runs, encoding="utf-8-sig")):   # utf-8-sig: run.ps1 under PowerShell 5.1 writes a BOM
    found = logs(run["tag"], a.codex_home, a.claude_projects)
    for kind, f in found or [(None, None)]:
        row = dict(run, log=kind or "missing")
        if f: row.update(scan(kind, f, run.get("model_id") or run.get("model"))); row.update(code(a.bench, run["tag"]))
        w.writerow(row)
