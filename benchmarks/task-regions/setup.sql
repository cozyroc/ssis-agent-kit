-- Warehouse for the Regions task. run.ps1 replaces SsisCmp_WH_Regions with each run's database name.
DECLARE @db sysname = N'SsisCmp_WH_Regions', @sql nvarchar(max);
IF DB_ID(@db) IS NOT NULL BEGIN SET @sql = N'ALTER DATABASE ' + QUOTENAME(@db) + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ' + QUOTENAME(@db); EXEC(@sql); END
SET @sql = N'CREATE DATABASE ' + QUOTENAME(@db); EXEC(@sql);
SET @sql = N'USE ' + QUOTENAME(@db) + N';
  EXEC(''CREATE SCHEMA src''); EXEC(''CREATE SCHEMA dim''); EXEC(''CREATE SCHEMA dw''); EXEC(''CREATE SCHEMA etl'');
  CREATE TABLE etl.Region (RegionCode char(2) NOT NULL PRIMARY KEY, RegionName nvarchar(30) NOT NULL, Active bit NOT NULL, LastLoadedRows int NULL);
  CREATE TABLE dim.Product (ProductKey int NOT NULL PRIMARY KEY, ProductCode varchar(10) NOT NULL UNIQUE, Category nvarchar(30) NOT NULL);
  CREATE TABLE src.Sale (SaleID int NOT NULL PRIMARY KEY, RegionCode char(2) NOT NULL, ProductCode varchar(10) NOT NULL, Qty int NOT NULL,
    UnitPrice decimal(10,2) NOT NULL, SaleDate date NOT NULL);
  CREATE TABLE dw.FactSale (SaleID int NOT NULL PRIMARY KEY, RegionCode char(2) NOT NULL, ProductKey int NOT NULL, Amount decimal(12,2) NOT NULL,
    SaleDate date NOT NULL);
  CREATE TABLE dw.SaleReject (SaleID int NOT NULL, RegionCode char(2) NOT NULL, ProductCode varchar(10) NOT NULL);
  CREATE TABLE etl.RegionRun (RunID int IDENTITY PRIMARY KEY, RegionCode char(2) NOT NULL, RowsLoaded int NOT NULL, RowsRejected int NOT NULL,
    LoggedAt datetime2 NOT NULL DEFAULT SYSDATETIME());
  INSERT etl.Region VALUES (''A1'', N''North'', 1, NULL), (''B2'', N''South'', 1, NULL), (''C3'', N''East'', 1, NULL), (''D4'', N''West'', 0, NULL),
    (''E5'', N''Central'', 0, NULL);
  WITH n AS (SELECT TOP 40 ROW_NUMBER() OVER (ORDER BY (SELECT 1)) i FROM sys.all_objects)
  INSERT dim.Product SELECT 100 + i, ''P'' + RIGHT(''00'' + CAST(i AS varchar(3)), 3), CHOOSE(i % 4 + 1, N''Bikes'', N''Parts'', N''Clothing'', N''Accessories'') FROM n;
  WITH n AS (SELECT TOP 600 ROW_NUMBER() OVER (ORDER BY (SELECT 1)) i FROM sys.all_objects)
  INSERT src.Sale SELECT 500000 + i, CHOOSE(i % 5 + 1, ''A1'', ''B2'', ''C3'', ''D4'', ''E5''),
    ''P'' + RIGHT(''00'' + CAST((i * 7) % 45 + 1 AS varchar(3)), 3), i % 9 + 1, CAST((i * 13) % 200 + 9.99 AS decimal(10,2)),
    DATEADD(day, i % 60, ''2026-10-01'')
  FROM n;';
EXEC(@sql);
