"""Shared acceptance test for the Reconcile SSIS project. Do not modify.
Usage: acceptance.py --ispac X --dtproj Y --warehouse DB --work-folder DIR   (the test writes its own input files there)"""
import argparse, collections, datetime, os, re, subprocess, sys, tempfile, zipfile

DTEXEC = r"C:\Program Files\Microsoft SQL Server\170\DTS\Binn\DTExec.exe"

# --- test data -----------------------------------------------------------------
def ref(i):
    return (f"INV-2026-{i:03d}", f"INV2026{i:03d}", f"TRF_{i}", f"PAY-{i}")[i % 4]

def ledger():
    """(PaymentRef, PostedOn, Amount, Counterparty): 40 rows in November 2026, 5 in October."""
    rows = []
    for i in range(1, 46):
        month, day = (11, 1 + i % 28) if i <= 40 else (10, 10 + i - 40)
        amount = round((i * 37) % 500 + (i % 7) * 0.25 + 12, 2) * (-1 if i % 5 == 0 else 1)
        rows.append((ref(i), f"2026-{month:02d}-{day:02d}", amount, f"Counterparty {i}"))
    return rows

def bank(month):
    """Bank statement lines (Reference as printed, ValueDate, Amount, Text) for a month."""
    lines = []
    for i, (r, posted, amount, cp) in enumerate(ledger(), 1):
        if int(posted[5:7]) != month: continue
        if month == 11 and i > 34: continue                    # 35-40: in the ledger, not on the statement
        if month == 10 and i == 45: continue
        if i in (5, 12, 19, 26, 44): amount = round(amount + 10, 2)   # amount mismatches
        printed = f"  {r.lower()} " if i % 6 == 0 else r       # references are matched trimmed and upper-cased
        d = datetime.date.fromisoformat(posted) + datetime.timedelta(days=1)
        lines.append((printed, d, amount, f"Payment {cp}; ref {r}" if i % 3 == 0 else cp))
    extra = {11: [("PAY-900", 3, 99.99), ("inv2026901", 4, -15.5), ("TRF_902", 20, 1200.0)], 10: [("TRF_950", 28, 45.0)]}[month]
    for r, day, amount in extra:
        lines.append((r, datetime.date(2026, month, day), amount, "Unknown payer"))
    return lines

def bank_file(path, month):
    def amt(x): return f"{x:.2f}".replace(".", ",")
    def q(t): return '"' + t.replace('"', '""') + '"' if ";" in t else t
    with open(path, "w", encoding="cp1252", newline="") as f:
        f.write("Reference;ValueDate;Amount;Text\r\n")
        for r, d, a, t in bank(month):
            f.write(f"{r};{d:%d.%m.%Y};{amt(a)};{q(t)}\r\n")

MONTHS = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"]
def budget():
    """{Account: [12 amounts or None]}."""
    out = {}
    for k in range(12):
        acct = f"{4000 + k}"
        vals = [None if (k + m) % 5 == 0 or k == 11 else round(1000 + 37.5 * k + 12.25 * m, 2) for m in range(12)]
        out[acct] = vals
    return out

def budget_file(path):
    with open(path, "w", encoding="cp1252", newline="") as f:
        f.write("Account," + ",".join(MONTHS) + "\r\n")
        for acct, vals in budget().items():
            f.write(acct + "," + ",".join("" if v is None else f"{v:.2f}" for v in vals) + "\r\n")

def expected_result(month, run_date):
    led = {r: (p, a) for r, p, a, _ in ledger() if int(p[5:7]) == month}
    bk = {r.strip().upper(): (d, a) for r, d, a, _ in bank(month)}
    out = []
    for r in sorted(set(led) | set(bk)):
        la = f"{led[r][1]:.2f}" if r in led else "-"
        ba = f"{bk[r][1]:.2f}" if r in bk else "-"
        bd = bk[r][0].isoformat() if r in bk else "-"
        if r in led and r in bk:
            diff = round(bk[r][1] - led[r][1], 2)
            st, df = ("Matched" if diff == 0 else "AmountMismatch"), f"{diff + 0.0:.2f}"
        else:
            st, df = ("MissingInBank" if r in led else "MissingInLedger"), "-"
        out.append(f"{run_date}|{r}|{st}|{la}|{ba}|{df}|{bd}")
    return collections.Counter(out)

def expected_budget():
    return collections.Counter(f"{acct}|{m + 1}|{v:.2f}" for acct, vals in budget().items() for m, v in enumerate(vals) if v is not None)

LEDGER_SQL = ("TRUNCATE TABLE fin.Ledger; INSERT fin.Ledger (PaymentRef, PostedOn, Amount, Counterparty) VALUES " +
              ", ".join(f"('{r}', '{p}', {a:.2f}, N'{c}')" for r, p, a, c in ledger()) + ";")

# --- the test --------------------------------------------------------------------
if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("--ispac", required=True); ap.add_argument("--dtproj", required=True)
    ap.add_argument("--warehouse", required=True); ap.add_argument("--work-folder", required=True)
    a = ap.parse_args()
    fails = []

    def check(name, ok, detail=""):
        print(("PASS " if ok else "FAIL ") + name + (f"  [{detail}]" if detail and not ok else ""))
        if not ok: fails.append(name)

    def sql(q):
        fd, out = tempfile.mkstemp(suffix=".txt"); os.close(fd)
        try:
            r = subprocess.run(["sqlcmd", "-S", "localhost", "-E", "-b", "-d", a.warehouse, "-h", "-1", "-W", "-s", "|", "-u", "-o", out,
                                "-Q", "SET NOCOUNT ON; " + q], capture_output=True, stdin=subprocess.DEVNULL)
            raw = open(out, "rb").read()
        finally:
            os.remove(out)
        text = raw.decode("utf-16") if raw[:2] in (b"\xff\xfe", b"\xfe\xff") else raw.decode("utf-8", "replace")
        if r.returncode: raise RuntimeError(text + r.stdout.decode("utf-8", "replace") + r.stderr.decode("utf-8", "replace"))
        return [l for l in text.splitlines() if l.strip()]

    def dtexec(**params):
        cmd = [DTEXEC, "/Project", a.ispac, "/Package", "Reconcile.dtsx"]
        for k, v in params.items(): cmd += ["/Set", f"\\Package.Variables[$Project::{k}];{v}"]
        r = subprocess.run(cmd, capture_output=True, text=True, errors="replace", stdin=subprocess.DEVNULL)
        lines = r.stdout.splitlines()
        errs, on = [], False   # the Description lines of Error blocks (warnings come first and would hide them)
        for l in lines:
            t = l.strip()
            if t.startswith(("Error:", "Warning:", "Information:", "Progress:")): on = t.startswith("Error:")
            elif on and t.startswith("Description:"): errs.append(t)
        errs = errs[:4] or lines[-8:]
        return r.returncode, " / ".join(x.strip() for x in errs if x.strip())

    def results(run_date):
        return collections.Counter(sql(
            "SELECT CONCAT(CONVERT(varchar(10), RunDate, 23), '|', PaymentRef, '|', Status, '|', ISNULL(CAST(LedgerAmount AS varchar(20)), '-'), '|', "
            "ISNULL(CAST(BankAmount AS varchar(20)), '-'), '|', ISNULL(CAST(Difference AS varchar(20)), '-'), '|', ISNULL(CONVERT(varchar(10), BankDate, 23), '-')) "
            f"FROM recon.Result WHERE RunDate = '{run_date}'"))

    def same(label, exp, got):
        missing, extra = exp - got, got - exp
        check(label, not missing and not extra,
              f"missing {sum(missing.values())}, e.g. {list(missing)[:2]}; unexpected {sum(extra.values())}, e.g. {list(extra)[:2]}")

    # static checks
    check("ispac exists", os.path.isfile(a.ispac), a.ispac)
    check("dtproj exists", os.path.isfile(a.dtproj), a.dtproj)
    if fails: sys.exit(1)
    z = zipfile.ZipFile(a.ispac); names = z.namelist()
    check("ispac contains Reconcile.dtsx", "Reconcile.dtsx" in names, ", ".join(names))
    check("dtproj lists Reconcile.dtsx", "Reconcile.dtsx" in open(a.dtproj, encoding="utf-8-sig").read())
    pkg = z.read("Reconcile.dtsx").decode("utf-8-sig", "replace") if "Reconcile.dtsx" in names else ""
    params = z.read("Project.params").decode("utf-8-sig", "replace") if "Project.params" in names else ""
    allx = "\n".join(z.read(n).decode("utf-8-sig", "replace") for n in names if n.endswith(".dtsx"))
    z.close()   # dtexec needs the .ispac unlocked
    check("project parameters BankFile, BudgetFile and RunDate",
          all(re.search(rf'SSIS:Name="{p}"', params) for p in ("BankFile", "BudgetFile", "RunDate")))
    check("no Script Task / Script Component", "ScriptTask" not in allx and "ScriptComponent" not in allx)
    check("an OnError event handler", re.search(r'DTS:EventName="OnError"', pkg) is not None)

    # runtime
    os.makedirs(a.work_folder, exist_ok=True)
    nov, octo, bud = (os.path.join(a.work_folder, n) for n in ("statement_2026-11.csv", "statement_2026-10.csv", "budget_2027.csv"))
    bank_file(nov, 11); bank_file(octo, 10); budget_file(bud)
    sql(LEDGER_SQL + " TRUNCATE TABLE recon.Result; TRUNCATE TABLE fin.Budget; TRUNCATE TABLE etl.ErrorLog;")

    rc, err = dtexec(BankFile=nov, BudgetFile=bud, RunDate="2026-11-30")
    check("run 1 (November) succeeds", rc == 0, f"rc={rc} {err}")
    same("run 1: recon.Result has every November reference with the right status and amounts", expected_result(11, "2026-11-30"), results("2026-11-30"))
    same("run 1: fin.Budget has one row per non-empty month", expected_budget(),
         collections.Counter(sql("SELECT CONCAT(Account, '|', MonthNo, '|', Amount) FROM fin.Budget")))
    check("run 1: ErrorLog is empty", sql("SELECT COUNT(*) FROM etl.ErrorLog") == ["0"])

    rc, err = dtexec(BankFile=nov, BudgetFile=bud, RunDate="2026-11-30")
    check("run 2 (November again) succeeds", rc == 0, f"rc={rc} {err}")
    same("run 2: no duplicates in recon.Result", expected_result(11, "2026-11-30"), results("2026-11-30"))
    check("run 2: no duplicates in fin.Budget", sql("SELECT COUNT(*) FROM fin.Budget") == [str(sum(expected_budget().values()))])

    rc, err = dtexec(BankFile=octo, BudgetFile=bud, RunDate="2026-10-31")
    check("run 3 (October) succeeds", rc == 0, f"rc={rc} {err}")
    same("run 3: October results added", expected_result(10, "2026-10-31"), results("2026-10-31"))
    same("run 3: November results kept", expected_result(11, "2026-11-30"), results("2026-11-30"))

    rc, err = dtexec(BankFile=nov, BudgetFile=os.path.join(a.work_folder, "missing.csv"), RunDate="2026-11-30")
    check("run 4 (budget file missing) fails", rc != 0, f"rc={rc}")
    log = sql("SELECT CONCAT(PackageName, '|', ErrorCode, '|', LEN(Description), '|', SourceName) FROM etl.ErrorLog")
    check("run 4: the OnError handler logged the failure (PackageName Reconcile, error code, description)",
          len(log) >= 1 and all(l.split("|")[0] == "Reconcile" and l.split("|")[1] not in ("", "0") and int(l.split("|")[2] or 0) > 0 for l in log),
          f"got {log[:3]}")

    print("ALL PASSED" if not fails else f"{len(fails)} FAILED: " + "; ".join(fails))
    sys.exit(1 if fails else 0)
