# CustomerSales SSIS project: functional requirements

Build a working SSIS project (SQL Server 2025 / SSIS 17, project deployment model) with two packages.
Use only built-in SSIS components. No Script Tasks or Script Components.

## Environment (already provisioned, do not change)

- SQL Server: `localhost` (default instance, Windows authentication). OLE DB provider: `MSOLEDBSQL`.
- Source database: `SsisCmp_Source` (read only)
  - `Person.Person(BusinessEntityID, FirstName, LastName)`
  - `Person.EmailAddress(BusinessEntityID, EmailAddress NULL)`
  - `Sales.Customer(CustomerID, PersonID, StoreID NULL, TerritoryID NULL, AccountNumber varchar(10) computed)`
  - `Sales.SalesOrderHeader(SalesOrderID, CustomerID, OrderDate datetime, TotalDue money)`
- Warehouse database: given to you (`SsisCmp_WH_Toolkit` or `SsisCmp_WH_Plain`). Tables already exist; do not alter them:
  - `stg.Customer(CustomerID int PK, AccountNumber varchar(10), FullName nvarchar(110), CustomerType nvarchar(10), TerritoryID int, EmailDomain nvarchar(50), LoadDate date)` (all NOT NULL)
  - `stg.CustomerReject(CustomerID int, RejectReason nvarchar(50), LoadDate date)`
  - `etl.PackageRun(RunID identity, PackageName nvarchar(100), LoadDate date, RowsLoaded int, RowsRejected int, LoggedAt default)`
- dtexec: `C:\Program Files\Microsoft SQL Server\170\DTS\Binn\DTExec.exe`.

## Project

- Project name `CustomerSales`. A `.dtproj` that lists both packages, plus a built `CustomerSales.ispac`.
- Project connection managers (`.conmgr`): `Source` -> `SsisCmp_Source`, `Warehouse` -> your warehouse DB.
- Project parameters:
  - `LoadDate` (DateTime), default `2026-11-01`
  - `ExportFolder` (String), default: the `out` folder inside your working folder
- ProtectionLevel `DontSaveSensitive`. Windows authentication only.

## Package 1: `Stg_Customer.dtsx`

1. Execute SQL Task: empty `stg.Customer` and `stg.CustomerReject`, so the package can be re-run.
2. Data Flow:
   - OLE DB Source: `Sales.Customer` joined to `Person.Person` (`PersonID = BusinessEntityID`), left joined to `Person.EmailAddress`. Do the trimming, casing and null handling below in SSIS expressions, not in the source SQL.
   - Derived Column, using SSIS expressions:
     - `FullName` = upper-cased trimmed LastName + `", "` + trimmed FirstName (for example `SMITH13, First13`)
     - `CustomerType` = `"Individual"` when StoreID is NULL, otherwise `"Store"`
     - `EmailDomain` = the lower-cased part after `@`, or `"(none)"` when the email is NULL (for example `contoso.com`)
     - `LoadDate` = `$Project::LoadDate` as a date
   - Conditional Split: rows with a NULL TerritoryID go to `stg.CustomerReject` with `RejectReason = "Missing TerritoryID"` and `LoadDate`. All other rows go to `stg.Customer`.
   - Row Count components: the loaded count goes to `User::RowsLoaded` and the rejected count to `User::RowsRejected`.
3. Execute SQL Task, after the data flow: insert one `etl.PackageRun` row. Build its `SqlStatementSource` with a **property expression** that uses `@[System::PackageName]`, `$Project::LoadDate` and both row-count variables.

## Package 2: `Export_TerritorySales.dtsx`

1. Variable `User::ExportFile` (String, EvaluateAsExpression = true), set to
   `ExportFolder + "\TerritorySales_" + yyyyMM of LoadDate + ".csv"`. For example `...\out\TerritorySales_202610.csv`.
2. Data Flow:
   - OLE DB Source: `Sales.SalesOrderHeader` rows whose OrderDate is in the calendar month of `$Project::LoadDate` (you choose the mechanism, for example a parameter mapping or an expression-built query).
   - Lookup on `Warehouse.stg.Customer` by CustomerID, returning TerritoryID and CustomerType. Count orders with no match into `User::RowsRejected` and drop them; they must not fail the package.
   - Aggregate: group by TerritoryID and CustomerType; `OrderCount` = count of orders; `TotalDue` = sum of TotalDue.
   - Derived Column, using expressions:
     - `AvgOrderValue` = TotalDue / OrderCount rounded to 2 decimals
     - `SalesBand` = `"High"` when TotalDue >= 50000, otherwise `"Normal"`
   - Sort by TerritoryID, then CustomerType.
   - Row Count into `User::RowsLoaded`. Flat File Destination: comma-delimited with a header row.
     The columns are exactly `TerritoryID,CustomerType,OrderCount,TotalDue,AvgOrderValue,SalesBand`.
     The Flat File connection manager's `ConnectionString` comes from a **property expression** = `@[User::ExportFile]`.
     The file is overwritten on each run. Unquoted text is fine.
3. Execute SQL Task: insert one `etl.PackageRun` row (PackageName, LoadDate, RowsLoaded = file rows, RowsRejected = unmatched orders), built with a property expression, as in Package 1.

## Definition of done

The shared acceptance test passes. Also deliver a `.dtproj` for the project. **Do not use Visual Studio** (no designer check, no devenv builds); the `.ispac` you build yourself is the deliverable.

    python -I -X utf8 <bench>\shared\acceptance.py --ispac <path\CustomerSales.ispac> --dtproj <path\CustomerSales.dtproj> --warehouse <your WH db> --export-folder <folder>

The test runs both packages from the `.ispac` with `dtexec /Project ... /Set "\Package.Variables[$Project::LoadDate];2026-10-15"` (and the same for ExportFolder). It then compares the tables and the CSV with the expected results computed from the source. It also runs Package 2 with the default `LoadDate`.
