-- Warehouse for the WideReport task. run.ps1 replaces SsisCmp_WH_WideReport with each run's database name.
DECLARE @db sysname = N'SsisCmp_WH_WideReport', @sql nvarchar(max);
IF DB_ID(@db) IS NOT NULL BEGIN SET @sql = N'ALTER DATABASE ' + QUOTENAME(@db) + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ' + QUOTENAME(@db); EXEC(@sql); END
SET @sql = N'CREATE DATABASE ' + QUOTENAME(@db); EXEC(@sql);
SET @sql = N'USE ' + QUOTENAME(@db) + N';
  EXEC(''CREATE SCHEMA src''); EXEC(''CREATE SCHEMA rpt''); EXEC(''CREATE SCHEMA work'');
  CREATE TABLE src.SaleLine (LineID int NOT NULL PRIMARY KEY, ProductCode varchar(10) NOT NULL, SaleYear smallint NOT NULL, Amount decimal(12,2) NOT NULL);
  CREATE TABLE rpt.ProductYear (ProductCode varchar(10) NOT NULL PRIMARY KEY, Y2022 decimal(14,2) NULL, Y2023 decimal(14,2) NULL,
    Y2024 decimal(14,2) NULL, Y2025 decimal(14,2) NULL, Y2026 decimal(14,2) NULL, Total decimal(14,2) NOT NULL);
  WITH n AS (SELECT TOP 420 ROW_NUMBER() OVER (ORDER BY (SELECT 1)) i FROM sys.all_objects),
  r AS (SELECT i, i % 30 + 1 AS p, 2021 + ((i / 30) * 5 + i / 7) % 6 AS y FROM n)
  INSERT src.SaleLine SELECT i, ''W'' + RIGHT(''0'' + CAST(p AS varchar(2)), 2), y,
    CAST((i * 37) % 500 - 40 AS decimal(12,2)) + 0.25 * (i % 4)
  FROM r WHERE (p + y) % 7 <> 0;
  INSERT src.SaleLine VALUES (1001, ''W31'', 2021, 100.00), (1002, ''W31'', 2021, 50.50);';
EXEC(@sql);
