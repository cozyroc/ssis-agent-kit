# OrderMart - change request

Your working folder contains an existing SSIS project, **OrderMart** (SQL Server 2025 / SSIS 17, project deployment model):
`OrderMart.dtproj` with two packages, `LoadFactSales.dtsx` and `ExportDaily.dtsx`, the project parameters and a `Warehouse`
connection manager that points at your warehouse database. It was made in Visual Studio by another team; there is no other
source for it. Change it as described below and build the project into an `.ispac`. No Script Task or Script Component.

## Environment

- SQL Server on `localhost`, Windows authentication. Your warehouse database (named in your prompt) has these tables. Do not change them:

  | Table | Columns |
  |---|---|
  | `src.Orders` | `OrderID int PK, CustomerID int, OrderDate datetime, Amount money, ChannelCode char(1) NULL` |
  | `dw.FactSales` | `OrderID int PK, CustomerID int, OrderDate date, Amount decimal(19,4), Channel varchar(10) NULL` |
  | `etl.RunLog` | `RunID int IDENTITY PK, PackageName nvarchar(100), RowsLoaded int, RowsSkipped int NULL, LoggedAt datetime2 DEFAULT` |

- `ChannelCode` and `Channel` were added to the tables recently; the packages do not use them yet.

## What the packages do today

- `LoadFactSales.dtsx` empties `dw.FactSales`, loads every order from `src.Orders` into it, and logs a `etl.RunLog` row
  (package name, rows loaded).
- `ExportDaily.dtsx` writes the daily order count and amount of the month of `$Project::RunDate` to
  `<ExportFolder>\Daily_<yyyyMM>.csv` (columns `Day,Orders,Amount`, one line per day, sorted by day) and logs a `etl.RunLog` row.

## Change request

1. **Channel**: `LoadFactSales` fills `dw.FactSales.Channel` from `src.Orders.ChannelCode`: `W` -> `Web`, `S` -> `Store`,
   `P` -> `Phone`, anything else (including NULL) -> `Unknown`.
2. **Minimum amount**: a new project parameter **`MinAmount`** (Int32, default `0`). `LoadFactSales` loads only the orders with
   `Amount >= MinAmount`. Its `etl.RunLog` row gets `RowsLoaded` = orders loaded and `RowsSkipped` = orders not loaded because
   of `MinAmount` (0 when none).
3. **Bug fix**: in the `ExportDaily` file the `Day` column is written as `yyyy-dd-MM` (`2026-01-11` for 1 November 2026).
   It must be `yyyy-MM-dd`. Nothing else about the export changes.
4. **Keep what operations depends on**: the packages are deployed and monitored by package ID and by task and component name.
   Each package keeps its ID (`DTSID`), and every existing task, container and data flow component keeps its name. The project
   name, the existing parameters and the connection manager stay.

## Acceptance test

Done when this passes (ALL PASSED), with the updated `.dtproj`:

    python -I -X utf8 acceptance.py --ispac <your .ispac> --dtproj <your .dtproj> --warehouse <your warehouse> --work-folder <your working folder>\accept

It checks the project, the package IDs, names and parameters, then runs `LoadFactSales` (default `MinAmount`), `ExportDaily`
(for November 2026, into the work folder) and `LoadFactSales` again with `MinAmount` = 250, checking the table, the log and the file.
