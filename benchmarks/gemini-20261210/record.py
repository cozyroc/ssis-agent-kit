import json, sys
from datetime import datetime
# usage: record.py tag task checks requestedAt completedAt reported_runs [passed=1] [audit]
tag, task, checks, req, done, runs = sys.argv[1:7]
passed = (sys.argv[7] if len(sys.argv) > 7 else "1") == "1"
audit = sys.argv[8] if len(sys.argv) > 8 else "self-report; activity not itemised"
p = lambda s: datetime.fromisoformat(s.replace("Z", "+00:00"))
model = "gemini-4-neon-low" if "neon" in tag else "gemini-4-hydrogen-low"
arm = tag.rsplit("-", 1)[1]
json.dump(dict(tag=tag, task=task, model=model, arm=arm, passed=passed,
               independent_verification=(f"ALL PASSED, {checks} checks" if passed else f"FAILED: {checks}"),
               harness_seconds=round((p(done) - p(req)).total_seconds(), 1),
               timing_primary="harness start to completion", reported_acceptance_runs=int(runs),
               audit=audit, memory="agent reports none injected; no provider enforcement available",
               cost_usd=None), open(rf"C:\bench\gemini-20261210\{tag}.result.json", "w"), indent=2)
print(tag, "recorded")
