# OrderIngest - requirements

Build an SSIS project (project deployment model, SQL Server 2025 / SSIS 17) named **OrderIngest** that loads order files,
copies customers through ADO.NET and ODBC, and runs a child package in a loop.

## Environment

- SQL Server on `localhost`, Windows authentication.
- `SsisCmp_Source` (read-only) has `Sales.Customer (CustomerID int, AccountNumber varchar(10), TerritoryID int NULL, ...)`.
- Your warehouse database (named in your prompt) already has these tables. Do not change them:

  | Table | Columns |
  |---|---|
  | `dbo.Orders` | `OrderID int NOT NULL, CustomerName nvarchar(60) NOT NULL, Amount decimal(18,2) NOT NULL, OrderDate date NOT NULL, SourceFile nvarchar(260) NOT NULL` |
  | `dbo.OrderErrors` | `ErrorCode int NOT NULL, ErrorColumn int NULL, RawRecord varchar(max) NOT NULL` |
  | `dbo.CustomerAdo` | `CustomerID int NOT NULL, AccountNumber varchar(10) NOT NULL, TerritoryID int NULL` |
  | `dbo.CustomerOdbc` | `CustomerID int NOT NULL, AccountNumber varchar(10) NOT NULL, TerritoryID int NULL` |
  | `dbo.BatchLog` | `BatchNo int NOT NULL, Kind varchar(10) NOT NULL` |

- The 64-bit **ODBC Driver 18 for SQL Server** is installed (use `TrustServerCertificate=Yes`).

## Project

- Project parameters (String): `ImportFolder` (folder with the incoming files) and `ArchiveFolder` (where processed files go).
- Packages: **`Main.dtsx`** (the entry point; it does everything below) and **`Batch.dtsx`** (the child).
- No Script Task or Script Component.

## Main.dtsx, in this order

1. **Clear** `dbo.Orders`, `dbo.OrderErrors`, `dbo.CustomerAdo`, `dbo.CustomerOdbc` and `dbo.BatchLog`, so the package can run again.
2. **Create `ArchiveFolder`** if it does not exist (File System Task).
3. **For each `*.csv` file in `ImportFolder`** (other files are left alone), with a Foreach Loop:
   - Load it with a **Flat File Source** into `dbo.Orders`. `SourceFile` = the file's name without its folder (e.g. `orders_a.csv`).
   - Rows that fail to convert (a bad number or date) go to `dbo.OrderErrors`: the SSIS error code, error column and the
     raw line of the file (`RawRecord`). Good rows of the same file are still loaded; the package must not fail.
   - Then **move the file** to `ArchiveFolder` (File System Task), replacing a file of the same name there.
4. **Copy all of `Sales.Customer`** (`CustomerID, AccountNumber, TerritoryID`):
   - into `dbo.CustomerAdo` with an **ADO.NET Source** and an **ADO.NET Destination**;
   - into `dbo.CustomerOdbc` with an **ODBC Source** and an **ODBC Destination**.
5. **For Loop** with `BatchNo` = 1, 2, 3. In each iteration:
   - an **Expression Task** adds `BatchNo` to a variable `BatchTotal` (starts at 0);
   - an **Execute Package Task** runs `Batch.dtsx` (project reference), passing `BatchNo` into the child's package parameter `BatchNo`.
6. Insert one row into `dbo.BatchLog`: `(BatchTotal, 'total')`.

## Batch.dtsx

- Package parameter `BatchNo` (Int32, default 0).
- Inserts `(BatchNo, 'batch')` into `dbo.BatchLog`.

## File format

Windows-1252 text, CRLF line ends, a header row `OrderID,CustomerName,Amount,OrderDate`, comma-delimited. A field may be
enclosed in double quotes (names that contain a comma). Amounts use a decimal point (`1234.50`), dates are `yyyy-MM-dd`.
Names may contain accented letters (`José`); they must arrive unchanged in `nvarchar`.

## Acceptance test

Done when this passes (ALL PASSED), with a `.dtproj` for the project:

    python -I -X utf8 acceptance.py --ispac <your .ispac> --dtproj <your .dtproj> --warehouse <your warehouse> --work-folder <your working folder>\accept

It checks the package structure, runs `Main.dtsx` twice with its own files in `<work-folder>` and checks the tables and folders.
