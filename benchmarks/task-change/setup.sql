-- Warehouse for the Change task. run.ps1 replaces SsisCmp_WH_Change with each run's database name (also in start\).
DECLARE @db sysname = N'SsisCmp_WH_Change', @sql nvarchar(max);
IF DB_ID(@db) IS NOT NULL BEGIN SET @sql = N'ALTER DATABASE ' + QUOTENAME(@db) + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ' + QUOTENAME(@db); EXEC(@sql); END
SET @sql = N'CREATE DATABASE ' + QUOTENAME(@db); EXEC(@sql);
SET @sql = N'USE ' + QUOTENAME(@db) + N';
  EXEC(''CREATE SCHEMA src''); EXEC(''CREATE SCHEMA dw''); EXEC(''CREATE SCHEMA etl'');
  CREATE TABLE src.Orders (OrderID int NOT NULL PRIMARY KEY, CustomerID int NOT NULL, OrderDate datetime NOT NULL, Amount money NOT NULL,
    ChannelCode char(1) NULL);
  CREATE TABLE dw.FactSales (OrderID int NOT NULL PRIMARY KEY, CustomerID int NOT NULL, OrderDate date NOT NULL, Amount decimal(19,4) NOT NULL,
    Channel varchar(10) NULL);
  CREATE TABLE etl.RunLog (RunID int IDENTITY PRIMARY KEY, PackageName nvarchar(100) NOT NULL, RowsLoaded int NOT NULL, RowsSkipped int NULL,
    LoggedAt datetime2 NOT NULL DEFAULT SYSDATETIME());
  WITH n AS (SELECT TOP 500 ROW_NUMBER() OVER (ORDER BY (SELECT 1)) i FROM sys.all_objects)
  INSERT src.Orders SELECT 70000 + i, 300 + i % 40, DATEADD(minute, i * 37, DATEADD(day, i % 30, ''2026-11-01'')),
    CAST((i * 53) % 900 + (i % 4) * 0.25 + 5 AS money), CASE i % 9 WHEN 0 THEN NULL WHEN 1 THEN ''X'' ELSE SUBSTRING(''WSP'', i % 3 + 1, 1) END
  FROM n;';
EXEC(@sql);
