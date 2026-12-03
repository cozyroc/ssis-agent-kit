"""Per-run metrics from agent logs (Codex rollouts, Claude Code transcripts, OpenCode's session database).

For every run folder tag (e.g. r4-astra-kit) it finds each agent log whose prompt names that folder and reports:
wall time, time to the first ALL PASSED, tool steps, acceptance runs (failed), build failures, reads of SsisKit.cs,
input/output tokens, MCP tool calls, and the size of the agent's Build.cs.

Usage: python -I metrics.py --runs runs.json --bench <bench folder> --claude-projects <dir> [--exclude <orchestrator session id>] [--codex-home ~/.codex] > results.csv
runs.json: [{"tag": "r4-astra-kit", "round": "r4", "arm": "skill", "model": "...", "effort": "low"}, ...]
  OpenCode runs add "provider": "opencode" and "model_id" (e.g. "opencode/qwen4-max-free"); several models may share a tag.
"""
import argparse, csv, glob, json, os, re, sys
from datetime import datetime

BAD = re.compile(r"BUILD FAILED|GENERATOR EXIT CODE|SAVE FAILED|: Failure|error CS\d+")
MCP = re.compile(r"\S*?(ssis_(?:guide|build|run|inspect|write_dtproj)|sql_query)")

def ts(s): return datetime.fromisoformat(s.replace("Z", "+00:00"))

def scan(kind, path):
    rows = [json.loads(l) for l in open(path, encoding="utf-8") if l.strip()]
    t = [ts(r["timestamp"]) for r in rows if r.get("timestamp")]
    start, end = t[0], t[-1]
    m = dict(steps=0, acc=0, accfail=0, first=None, buildfail=0, libread=0, tin=0, tout=0, mcp=0)
    usage, last = {}, {"t": ""}
    def call(text):
        m["steps"] += 1; last["t"] = text
        if kind == "claude" and MCP.match(text): m["mcp"] += 1
        if "SsisKit.cs" in text and re.search(r"Read|Get-Content|cat |sed |rg |grep |Select-String", text): m["libread"] += 1
    def out(text, when):
        src = "check(" in text or "def check" in text          # the agent printed acceptance.py source, not its output
        # an acceptance run = output of a command that runs acceptance.py (not a read of REQUIREMENTS.md, which quotes "ALL PASSED")
        ran = re.search(r"acceptance\.py", last["t"]) and not re.search(r"Get-Content|cat |\"file_path\"|sed -n|Select-String|rg ", last["t"])
        if ran and not src and ("ALL PASSED" in text or re.search(r"\d+ FAILED", text)):
            m["acc"] += 1
            if "ALL PASSED" in text: m["first"] = m["first"] or when
            else: m["accfail"] += 1
        # a build failure = failure text in the output of a build command (not of a command that printed docs or scripts)
        # the build script's own source contains "BUILD FAILED": an agent that printed it did not fail a build
        if BAD.search(text) and re.search(r"build\.ps1|Build\.exe|csc|ssis_build", last["t"]) and "Write-Host 'BUILD FAILED" not in text \
                and not re.search(r"Get-Content|cat |Read |sed -n|SKILL\.md", last["t"][:160]): m["buildfail"] += 1
    for r in rows:
        if kind == "codex":
            p = r.get("payload") or {}
            if p.get("type") in ("function_call", "custom_tool_call"): call((p.get("name") or "") + " " + (p.get("arguments") or p.get("input") or ""))
            if p.get("type") in ("function_call_output", "custom_tool_call_output"): out(json.dumps(p.get("output")), ts(r["timestamp"]))
            if (p.get("item") or {}).get("type") == "McpToolCall": m["mcp"] += 1     # Codex runs MCP calls inside its exec tool
            if p.get("type") == "token_count" and p.get("info"):
                u = p["info"]["total_token_usage"]; m["tin"], m["tout"] = u["input_tokens"], u["output_tokens"]
        else:
            msg = r.get("message") or {}
            if r.get("type") == "assistant":
                usage[msg.get("id")] = msg.get("usage") or {}
                for c in msg.get("content", []):
                    if isinstance(c, dict) and c.get("type") == "tool_use": call(c["name"] + " " + json.dumps(c["input"]))
            if r.get("type") == "user" and isinstance(msg.get("content"), list):
                for c in msg["content"]:
                    if isinstance(c, dict) and c.get("type") == "tool_result": out(json.dumps(c.get("content")), ts(r["timestamp"]))
    if usage:
        m["tin"] = sum(u.get("input_tokens", 0) + u.get("cache_read_input_tokens", 0) + u.get("cache_creation_input_tokens", 0) for u in usage.values())
        m["tout"] = sum(u.get("output_tokens", 0) for u in usage.values())
    m["minutes"] = round((end - start).total_seconds() / 60, 2)
    m["first_pass_min"] = round((m["first"] - start).total_seconds() / 60, 2) if m["first"] else ""
    m["started"] = start.isoformat(timespec="seconds")
    del m["first"]
    return m

def scan_opencode(db, sid):
    """Same metrics from an OpenCode session (sqlite: session_v2 / session_message; tool parts carry input and output)."""
    m = dict(steps=0, acc=0, accfail=0, first=None, buildfail=0, libread=0, tin=0, tout=0, mcp=0)
    msgs = [(typ, json.loads(d)) for typ, d in db.execute("select type, data from session_message where session_id=? order by seq", (sid,))]
    start = msgs[0][1]["time"]["created"]; end = start
    for typ, msg in msgs:
        tm = msg.get("time") or {}
        end = max(end, tm.get("completed") or tm.get("created") or 0)
        if typ != "assistant": continue
        u = msg.get("usage") or msg.get("tokens") or {}
        cache = u.get("cache") or {}
        m["tin"] += (u.get("input") or 0) + (cache.get("read") or 0) + (cache.get("write") or 0)
        m["tout"] += (u.get("output") or 0) + (u.get("reasoning") or 0)
        for p in msg.get("content", []):
            if p.get("type") != "tool": continue
            st = p.get("state") or {}
            cmd = (p.get("name") or "") + " " + json.dumps(st.get("input") or {})
            out = json.dumps(st.get("content") or st.get("output") or "")
            m["steps"] += 1
            if MCP.search(cmd): m["mcp"] += 1          # OpenCode routes MCP calls through its 'execute' tool
            if "SsisKit.cs" in cmd and re.match(r"(read|grep|shell|bash)\b", cmd): m["libread"] += 1
            ran = "acceptance.py" in cmd and not cmd.startswith("read ")
            if ran and "def check" not in out and ("ALL PASSED" in out or re.search(r"\d+ FAILED", out)):
                m["acc"] += 1
                if "ALL PASSED" in out: m["first"] = m["first"] or tm.get("completed")
                else: m["accfail"] += 1
            if BAD.search(out) and re.search(r"build\.ps1|Build\.exe|csc|ssis_build", cmd) and not cmd.startswith("read ") \
                    and "Write-Host 'BUILD FAILED" not in out: m["buildfail"] += 1
    m["minutes"] = round((end - start) / 60000, 2)
    m["first_pass_min"] = round((m["first"] - start) / 60000, 2) if m["first"] else ""
    m["started"] = datetime.fromtimestamp(start / 1000).astimezone().isoformat(timespec="seconds")
    del m["first"]
    return m

def opencode_logs(db, tag, model_id):
    """OpenCode sessions whose prompt names the tag, run with the given model (provider/model or model)."""
    if db is None: return []
    want = (model_id or "").split("/")[-1].lower()
    found = []
    for (sid,) in db.execute("select id from session_v2 where id in (select session_id from session_message where type='user' and data like ?) order by time_created",
                             (f"%{tag}%",)):
        model = db.execute("select data from session_message where session_id=? and type='assistant' order by seq limit 1", (sid,)).fetchone()
        mid = ((json.loads(model[0]).get("model") or {}).get("id") or "").lower() if model else ""
        if not want or mid == want: found.append(("opencode", sid))
    return found

def logs(tag, codex_home, claude_projects):
    found = []
    for f in sorted(glob.glob(os.path.join(codex_home, "sessions", "*", "*", "*", "*.jsonl")) + glob.glob(os.path.join(codex_home, "archived_sessions", "*.jsonl"))):
        with open(f, encoding="utf-8") as h: head = h.read()
        if re.search(re.escape(tag) + r"(?![\w-])", head): found.append(("codex", f))
    for f in glob.glob(os.path.join(claude_projects, "*.jsonl")):
        with open(f, encoding="utf-8") as h: head = h.read(30000)
        if any(x in f for x in EXCLUDE): continue
        if re.search(re.escape(tag) + r"(?![\w-])", head): found.append(("claude", f))
    return found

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
ap.add_argument("--opencode-db", default=os.path.expanduser("~/.local/share/opencode/opencode.db"), help="OpenCode's session database (read-only)")
a = ap.parse_args()
EXCLUDE = a.exclude
import sqlite3
ocdb = sqlite3.connect("file:" + a.opencode_db.replace("\\", "/") + "?mode=ro", uri=True) if os.path.exists(a.opencode_db) else None
cols = ["round", "arm", "model", "effort", "tag", "log", "started", "minutes", "first_pass_min", "acc", "accfail", "steps", "buildfail",
        "libread", "mcp", "tin", "tout", "build_cs_lines", "hand_escapes", "kit_string_helpers", "note"]
w = csv.DictWriter(sys.stdout, cols, extrasaction="ignore", lineterminator="\n"); w.writeheader()
for run in json.load(open(a.runs, encoding="utf-8-sig")):   # utf-8-sig: run.ps1 under PowerShell 5.1 writes a BOM
    if run.get("provider") == "opencode": found = opencode_logs(ocdb, run["tag"], run.get("model_id"))
    else: found = logs(run["tag"], a.codex_home, a.claude_projects)
    for kind, f in found or [(None, None)]:
        row = dict(run, log=kind or "missing")
        if f: row.update(scan_opencode(ocdb, f) if kind == "opencode" else scan(kind, f)); row.update(code(a.bench, run["tag"]))
        w.writerow(row)
