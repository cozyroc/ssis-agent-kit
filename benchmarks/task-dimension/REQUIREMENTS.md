# CustomerDim - requirements

Build an SSIS project named **CustomerDim** for **SQL Server 2019 (SSIS 15)**, project deployment model, with one package,
**`LoadDimCustomer.dtsx`**, that keeps a customer dimension with history. No Script Task or Script Component.

## Environment

- SQL Server on `localhost`, Windows authentication. SSIS 2019 is installed next to SSIS 2025; the package must run with the
  SQL Server 2019 dtexec: `C:\Program Files\Microsoft SQL Server\150\DTS\Binn\DTExec.exe`.
- Your warehouse database (named in your prompt) already has these tables. Do not change them:

  | Table | Columns |
  |---|---|
  | `src.Customer` | `CustomerID int PK, Name nvarchar(60), City nvarchar(40), Segment varchar(10), Email nvarchar(80) NULL` - the source, changed between loads |
  | `dw.DimCustomer` | `CustomerKey int IDENTITY PK, CustomerID int, Name nvarchar(60), City nvarchar(40), Segment varchar(10), Email nvarchar(80) NULL, ValidFrom date, ValidTo date NULL, IsCurrent bit` |
  | `etl.LoadLog` | `LoadID int IDENTITY PK, LoadDate date, Inserted int, NewVersions int, Updated int, Closed int, LoggedAt datetime2 DEFAULT` |

- You may create your own tables in the `work` schema (for example for staging). Nothing else in the database may change.

## Project

- Project parameter `LoadDate` (DateTime), default `2026-11-01`. Every date the package writes comes from it.
- One project connection manager to the warehouse database.

## LoadDimCustomer.dtsx

Compare `src.Customer` with the **current** rows of `dw.DimCustomer` (`IsCurrent = 1`), by `CustomerID`:

| Case | What happens |
|---|---|
| **New**: no current row for the customer | Insert a row with the source values, `ValidFrom = LoadDate`, `ValidTo = NULL`, `IsCurrent = 1`. |
| **Type 2 change**: `City` or `Segment` differs | Close the current row (`ValidTo = LoadDate - 1 day`, `IsCurrent = 0`) and insert a new current row with the source values and `ValidFrom = LoadDate`. |
| **Type 1 change**: `Name` or `Email` differs (NULL counts as a value: NULL -> address and address -> NULL are changes) | Overwrite `Name` and `Email` on **every** row of that customer, history included. |
| Both kinds of change | Both of the above. |
| **Removed**: a current row whose customer is no longer in `src.Customer` | Close it: `ValidTo = LoadDate - 1 day`, `IsCurrent = 0`. If the customer comes back later, it is New again. |
| No change | Nothing. Running the package again with the same source and `LoadDate` changes nothing in the dimension. |

- Detect new and changed customers in a **Data Flow** (with a Lookup, a Merge Join or the Slowly Changing Dimension
  component). Execute SQL Tasks may apply the updates the Data Flow prepared, and may close removed customers.
- At the end, insert one `etl.LoadLog` row: `LoadDate`, and the number of customers that were New (`Inserted`), had a
  Type 2 change (`NewVersions`), had a Type 1 change (`Updated`) and were Removed (`Closed`). A customer with both kinds of
  change counts in `NewVersions` and in `Updated`.

## Acceptance test

Done when this passes (ALL PASSED), with a `.dtproj` for the project (TargetServerVersion SQL Server 2019):

    python -I -X utf8 acceptance.py --ispac <your .ispac> --dtproj <your .dtproj> --warehouse <your warehouse>

It checks the project, resets `src.Customer` and empties the dimension and the log, then runs the package four times with
the SQL Server 2019 dtexec and `LoadDate` set on the command line, changing `src.Customer` between runs, and compares the
whole dimension and the log with the expected history after each run.
