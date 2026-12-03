# OrderDelta - requirements

Build an SSIS project (project deployment model, SQL Server 2025 / SSIS 17) named **OrderDelta** with one package,
**`LoadOrders.dtsx`**, that loads new orders incrementally using a watermark. No Script Task or Script Component.

## Environment

- SQL Server on `localhost`, Windows authentication.
- `SsisCmp_Source` (read-only): `Sales.SalesOrderHeader (SalesOrderID int PK, CustomerID int, OrderDate datetime, TotalDue money)`.
- Your warehouse database (named in your prompt) already has these tables and data. Do not change the schemas:

  | Table | Columns |
  |---|---|
  | `etl.Watermark` | `Name varchar(50) PK, LastID int` - one row `('SalesOrder', <the highest SalesOrderID already loaded>)` |
  | `dw.FactOrder` | `SalesOrderID int PK, CustomerID int, OrderDate date, OrderMonth char(7), TotalDue decimal(19,4), SizeClass varchar(6)` (all NOT NULL) |
  | `stg.CustomerMonthDelta` | `CustomerID int, OrderMonth char(7), Orders int, Total decimal(19,4)` |
  | `dw.CustomerMonth` | `CustomerID int, OrderMonth char(7), Orders int, Total decimal(19,4)`, PK `(CustomerID, OrderMonth)` |
  | `etl.RunLog` | `RunID int identity, Status varchar(10), FromID int, RowsRead int NULL, LoggedAt datetime2 default` |

## LoadOrders.dtsx

1. **Read the watermark** with an Execute SQL Task: `LastID` of the `'SalesOrder'` row goes into an Int32 variable
   `User::LastID` through a **single-row result set**.
2. Empty `stg.CustomerMonthDelta`.
3. **Data Flow**:
   - Source: the `Sales.SalesOrderHeader` rows with `SalesOrderID` greater than `User::LastID` (you choose how the value gets into the query).
   - Derived columns, as **SSIS expressions** (not in the source SQL):
     - `OrderDate` as a date (no time);
     - `OrderMonth` = `yyyy-MM` of OrderDate, e.g. `2026-10`;
     - `SizeClass` = `"Large"` when TotalDue >= 900, `"Medium"` when TotalDue >= 300, otherwise `"Small"`.
   - Count the rows read into `User::RowsRead`.
   - Every row goes to `dw.FactOrder`, and also, aggregated by `CustomerID` and `OrderMonth`
     (`Orders` = number of orders, `Total` = sum of TotalDue), to `stg.CustomerMonthDelta`.
4. **Merge** `stg.CustomerMonthDelta` into `dw.CustomerMonth`: add `Orders` and `Total` to an existing row, insert new rows.
5. **Advance the watermark** to the highest `SalesOrderID` now in `dw.FactOrder`.
6. **Log the run** in `etl.RunLog` (`FromID` = the watermark read in step 1), choosing the task with **precedence constraint expressions**:
   - when `RowsRead > 0`: `('Loaded', LastID, RowsRead)`;
   - when `RowsRead = 0`: `('NoData', LastID, 0)`.
7. **When the Data Flow fails** (for example a duplicate key), log `('Failed', LastID, NULL)` through a **failure** precedence
   constraint. Steps 4-6 must not run then; the package itself may end with a failure.

## Acceptance test

Done when this passes (ALL PASSED), with a `.dtproj` for the project:

    python -I -X utf8 acceptance.py --ispac <your .ispac> --dtproj <your .dtproj> --warehouse <your warehouse>

It checks the package structure, resets the warehouse data to its starting state, then runs `LoadOrders.dtsx` three times:
a normal load, a run with no new orders, and a run whose watermark is set back so that the load hits duplicate keys.
