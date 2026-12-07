# Reconcile - requirements

Build an SSIS project (project deployment model, SQL Server 2025 / SSIS 17) named **Reconcile** with one package,
**`Reconcile.dtsx`**, that reconciles a bank statement against the ledger, loads a budget file and logs its own errors.
No Script Task or Script Component.

## Environment

- SQL Server on `localhost`, Windows authentication.
- Your warehouse database (named in your prompt) already has these tables. Do not change them:

  | Table | Columns |
  |---|---|
  | `fin.Ledger` | `PaymentRef varchar(20) PK, PostedOn date, Amount decimal(12,2), Counterparty nvarchar(60)` |
  | `recon.Result` | `PaymentRef varchar(20), Status varchar(16), LedgerAmount decimal(12,2) NULL, BankAmount decimal(12,2) NULL, Difference decimal(12,2) NULL, BankDate date NULL, RunDate date` |
  | `fin.Budget` | `Account varchar(10), MonthNo tinyint, Amount decimal(12,2)`, PK `(Account, MonthNo)` |
  | `etl.ErrorLog` | `ErrorID int IDENTITY PK, PackageName nvarchar(100), SourceName nvarchar(200), ErrorCode int, Description nvarchar(max), LoggedAt datetime2 DEFAULT` |

- You may create your own tables in the `work` schema. Nothing else in the database may change.
- Sample input files are in the `samples` folder next to this file.

## Project

- Project parameters: `BankFile` (String, a statement file path), `BudgetFile` (String, a budget file path),
  `RunDate` (DateTime, default `2026-11-30`).

## Input files

**Bank statement** (`samples/statement_2026-11.csv`): Windows-1252, CRLF, header row, **semicolon**-delimited, columns
`Reference;ValueDate;Amount;Text`. `ValueDate` is `dd.MM.yyyy`. `Amount` uses a **decimal comma** (`-188,25`), no thousands
separator. `Text` may be enclosed in double quotes and contain semicolons. `Reference` may have surrounding spaces and lower-case
letters: compare it **trimmed and upper-cased** (`  trf_6 ` is `TRF_6`).

**Budget** (`samples/budget_2027.csv`): Windows-1252, CRLF, header row, comma-delimited, columns
`Account,Jan,Feb,Mar,Apr,May,Jun,Jul,Aug,Sep,Oct,Nov,Dec`; amounts with a decimal point. An empty cell means no budget for that month.

## Reconcile.dtsx

1. Delete the `recon.Result` rows of this `RunDate` (other run dates stay), and empty `fin.Budget`, so the package can run again.
2. **Reconcile** in a Data Flow: match the statement lines against the `fin.Ledger` rows whose `PostedOn` is in the calendar month
   of `RunDate`, by reference. Write one `recon.Result` row per reference found on either side, with `RunDate`:

   | Status | When | LedgerAmount | BankAmount | Difference | BankDate |
   |---|---|---|---|---|---|
   | `Matched` | on both sides, same amount | ledger amount | statement amount | `0` | value date |
   | `AmountMismatch` | on both sides, amounts differ | ledger amount | statement amount | statement - ledger | value date |
   | `MissingInLedger` | only on the statement | NULL | statement amount | NULL | value date |
   | `MissingInBank` | only in the ledger (that month) | ledger amount | NULL | NULL | NULL |

   `PaymentRef` is the ledger's reference, or for `MissingInLedger` the trimmed, upper-cased statement reference.
3. **Budget**, in a Data Flow after the reconciliation: turn each budget line into one `fin.Budget` row per month that has an
   amount (`MonthNo` 1-12). Months with an empty cell get no row.
4. **Error log**: an **OnError event handler** on the package inserts one `etl.ErrorLog` row per error event:
   the package name, the name of the task or component that failed (`SourceName`), the error code and the error description.
   A missing or unreadable input file must make the package fail, and be logged this way.

## Acceptance test

Done when this passes (ALL PASSED), with a `.dtproj` for the project:

    python -I -X utf8 acceptance.py --ispac <your .ispac> --dtproj <your .dtproj> --warehouse <your warehouse> --work-folder <your working folder>\accept

It checks the project, writes its own statement and budget files into the work folder, resets the tables and runs the package
four times: November, November again, October (with `RunDate` 2026-10-31), and November with a budget file that does not exist.
