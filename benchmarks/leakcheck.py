"""Checks that nothing task-specific from the benchmarks leaked into the kit that agents read: the tables, packages and
projects of every benchmark task must not appear in SKILL.md, ref/, lib/, scripts/ or examples/.
Usage: python -I benchmarks/leakcheck.py    Prints LEAKCHECK OK, or each hit and exits 1."""
import glob, os, re, sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
KIT = [os.path.join(ROOT, "SKILL.md")] + [f for d in ("ref", "lib", "scripts", "examples")
                                         for f in glob.glob(os.path.join(ROOT, d, "**", "*"), recursive=True) if os.path.isfile(f)]

names = {}
for task in glob.glob(os.path.join(ROOT, "benchmarks", "task*")):
    t = os.path.basename(task)
    for sql in glob.glob(os.path.join(task, "**", "*.sql"), recursive=True):
        for m in re.finditer(r"CREATE\s+(?:TABLE|PROCEDURE|VIEW)\s+(\w+)\.(\w+)", open(sql, encoding="utf-8", errors="replace").read(), re.I):
            names.setdefault(f"{m.group(1)}.{m.group(2)}", t)
    for md in glob.glob(os.path.join(task, "*.md")):
        text = open(md, encoding="utf-8", errors="replace").read()
        for m in re.finditer(r"\b(\w+)\.dtsx\b", text): names.setdefault(m.group(1) + ".dtsx", t)
        for m in re.finditer(r"project named \*\*(\w+)\*\*|^# (\w+) - ", text, re.M): names.setdefault(m.group(1) or m.group(2), t)

hits = []
for f in KIT:
    try: text = open(f, encoding="utf-8", errors="replace").read()
    except OSError: continue
    for n, t in names.items():
        if re.search(r"(?<![\w.])" + re.escape(n) + r"(?![\w])", text, re.I):
            hits.append(f"{os.path.relpath(f, ROOT)}: '{n}' (from {t})")

print(f"checked {len(names)} task names in {len(KIT)} kit files")
for h in hits: print("LEAK " + h)
print("LEAKCHECK OK" if not hits else f"{len(hits)} LEAKS")
sys.exit(1 if hits else 0)
