# usage: verify.py tag  -> runs the task's acceptance test on the run's newest .ispac/.dtproj, prints verdict and check count
import glob, os, re, shutil, subprocess, sys
B = r"C:\bench\helium-20261219"; tag = sys.argv[1]; rnd = tag.split("-")[0]; n = 7  # Regions
d = sys.argv[2] if len(sys.argv) > 2 else os.path.join(B, tag)   # optional: the folder the run actually used
def newest(ext):
    fs = [f for f in glob.glob(os.path.join(d, "**", "*" + ext), recursive=True)
          if not re.search(r"\\(verify-out|accept)\\", f[len(d):] + "\\")]
    return max(fs, key=os.path.getmtime) if fs else None
isp, dtp = newest(".ispac"), newest(".dtproj")
if not isp or not dtp: sys.exit(f"missing ispac={isp} dtproj={dtp}")
vo = os.path.join(d, "verify-out"); shutil.rmtree(vo, ignore_errors=True)
db = "SsisCmp_" + tag.replace("-", "_")
args = ["python", "-I", "-X", "utf8", os.path.join(B, "task-" + rnd, "acceptance.py"), "--ispac", isp, "--dtproj", dtp, "--warehouse", db]
if n == 1: args += ["--export-folder", vo]
elif n not in (3, 4): args += ["--work-folder", vo]
r = subprocess.run(args, capture_output=True, text=True, encoding="utf-8", errors="replace")
out = r.stdout + r.stderr
print(isp, dtp, sep="\n")
print("\n".join(l for l in out.splitlines() if not l.startswith("PASS"))[-1500:])
print("PASS lines:", sum(l.startswith("PASS") for l in out.splitlines()), "exit", r.returncode)
