# WideReport - requirements

Build an SSIS project named **WideReport** for **SQL Server 2025 (SSIS 17)**, project deployment model, with one package,
**`YearReport.dtsx`**, that turns sales lines into one row per product with a column per year, in a table and in a
fixed-width text file. No Script Task or Script Component.

## Environment

- SQL Server on `localhost`, Windows authentication.
- Your warehouse database (named in your prompt) already has these tables. Do not change them:

  | Table | Columns |
  |---|---|
  | `src.SaleLine` | `LineID int PK, ProductCode varchar(10), SaleYear smallint, Amount decimal(12,2)` - several lines per product and year; amounts can be negative (returns) |
  | `rpt.ProductYear` | `ProductCode varchar(10) PK, Y2022 decimal(14,2) NULL, Y2023 ... Y2026 decimal(14,2) NULL, Total decimal(14,2)` |

- You may create your own tables in the `work` schema. Nothing else in the database may change.

## Project

- Project parameters: `OutputFolder` (String, an existing folder) and `RunDate` (DateTime, default `2026-12-01`).

## YearReport.dtsx

- One **Data Flow** reads `src.SaleLine`, keeps the years **2022 to 2026** (other years are ignored), adds up the amounts
  per product and year, and turns the years into columns with the **Pivot** transformation.
  - `Y2022` ... `Y2026`: the product's total for that year, `NULL` when the product has no lines in that year.
  - `Total`: the sum of the five year columns (NULLs count as 0).
  - A product with no lines in 2022-2026 is not in the report.
- Replaces the whole contents of `rpt.ProductYear` with the result.
- Writes the same rows to **`<OutputFolder>\ProductYear_<yyyyMMdd of RunDate>.txt`** (for example `ProductYear_20261201.txt`),
  overwriting the file if it exists. Files from other run dates are left alone.

## The text file

Fixed width, Windows-1252, no header row, one line per product **ordered by `ProductCode`**, every line ending in CRLF
(the last one too). Each line is 84 characters:

| Characters | Content |
|---|---|
| 1-10 | `ProductCode`, left-aligned, padded with spaces |
| 11-22, 23-34, 35-46, 47-58, 59-70 | `Y2022` ... `Y2026`, right-aligned in 12 characters; all spaces when NULL |
| 71-84 | `Total`, right-aligned in 14 characters |

Amounts are written with exactly two decimals, a `.` decimal point, a leading `-` when negative, and no thousands
separator: `1234.50`, `-12.75`, `0.00`.

## Acceptance test

Done when this passes (ALL PASSED), with a `.dtproj` for the project:

    python -I -X utf8 acceptance.py --ispac <your .ispac> --dtproj <your .dtproj> --warehouse <your warehouse> --work-folder <a folder>

It checks the project, resets `src.SaleLine`, runs the package with `OutputFolder` set to the work folder and a `RunDate`,
changes the sales lines and runs it again with another `RunDate`. After each run it compares `rpt.ProductYear` and the
text file, byte for byte, with the expected report.
