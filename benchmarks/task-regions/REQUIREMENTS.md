# RegionLoad - requirements

Build an SSIS project named **RegionLoad** for **SQL Server 2019 (SSIS 15)**, project deployment model, with two packages,
**`Main.dtsx`** and **`LoadRegion.dtsx`**, that load sales region by region. No Script Task or Script Component.

## Environment

- SQL Server on `localhost`, Windows authentication. SSIS 2019 is installed next to newer versions; the packages must run
  with the SQL Server 2019 dtexec: `C:\Program Files\Microsoft SQL Server\150\DTS\Binn\DTExec.exe`.
- Your warehouse database (named in your prompt) already has these tables. Do not change them:

  | Table | Columns |
  |---|---|
  | `etl.Region` | `RegionCode char(2) PK, RegionName nvarchar(30), Active bit, LastLoadedRows int NULL` |
  | `dim.Product` | `ProductKey int PK, ProductCode varchar(10) UNIQUE, Category nvarchar(30)` |
  | `src.Sale` | `SaleID int PK, RegionCode char(2), ProductCode varchar(10), Qty int, UnitPrice decimal(10,2), SaleDate date` |
  | `dw.FactSale` | `SaleID int PK, RegionCode char(2), ProductKey int, Amount decimal(12,2), SaleDate date` |
  | `dw.SaleReject` | `SaleID int, RegionCode char(2), ProductCode varchar(10)` |
  | `etl.RegionRun` | `RunID int IDENTITY PK, RegionCode char(2), RowsLoaded int, RowsRejected int, LoggedAt datetime2 DEFAULT` |

- Nothing else in the database may change.

## Project

- Project parameter `CacheFolder` (String): an existing folder for the product cache file. Default: any folder of yours.
- One project connection manager to the warehouse database.

## Main.dtsx

1. A Data Flow writes the whole of `dim.Product` (`ProductCode`, `ProductKey`) to a cache file **`products.caw`** in
   `CacheFolder` with the **Cache Transform**. It is rebuilt on every run, so products added since the last run are in it.
2. Reads the **active** regions (`etl.Region.Active = 1`) into a variable with an Execute SQL Task (full result set), and
   loops over them with a **Foreach Loop (Foreach ADO Enumerator)**.
3. For each region, runs `LoadRegion.dtsx` with an **Execute Package Task**, passing the region code.

Inactive regions are not touched: their rows in `dw.FactSale`, `dw.SaleReject` and `etl.Region` stay as they are.

## LoadRegion.dtsx

- Package parameter `RegionCode` (String). The package also works on its own: run with `RegionCode` set on the command line
  (and the cache file from an earlier `Main` run), it loads that one region.
- Deletes the region's rows from `dw.FactSale` and `dw.SaleReject`, then loads the region's `src.Sale` rows in a Data Flow.
- Finds `ProductKey` with a **Lookup that reads `products.caw` through a Cache connection manager** (not from the database).
  - Match: insert into `dw.FactSale` with `Amount = Qty * UnitPrice`.
  - No match: insert `SaleID`, `RegionCode`, `ProductCode` into `dw.SaleReject`.
- At the end, inserts one `etl.RegionRun` row (`RegionCode`, `RowsLoaded`, `RowsRejected`) and sets the region's
  `etl.Region.LastLoadedRows` to `RowsLoaded`.

## Acceptance test

Done when this passes (ALL PASSED), with a `.dtproj` for the project (TargetServerVersion SQL Server 2019):

    python -I -X utf8 acceptance.py --ispac <your .ispac> --dtproj <your .dtproj> --warehouse <your warehouse> --work-folder <a folder>

It checks the project, resets the target tables, then runs the packages with the SQL Server 2019 dtexec and `CacheFolder`
set to the work folder on the command line. Between runs it adds a product, changes sales, and activates and deactivates
regions. After each run it compares `dw.FactSale`, `dw.SaleReject`, `etl.RegionRun` and `etl.Region` with the expected
rows, and checks that `products.caw` was written to the work folder.
