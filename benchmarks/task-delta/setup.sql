-- Warehouse for the OrderDelta task. run.ps1 replaces SsisCmp_WH_Delta with each run's database name.
-- Needs SsisCmp_Source (benchmarks\task\setup.sql). The acceptance test resets the data to the same baseline before it runs.
DECLARE @db sysname = N'SsisCmp_WH_Delta', @sql nvarchar(max);
IF DB_ID(@db) IS NOT NULL BEGIN SET @sql = N'ALTER DATABASE ' + QUOTENAME(@db) + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ' + QUOTENAME(@db); EXEC(@sql); END
SET @sql = N'CREATE DATABASE ' + QUOTENAME(@db); EXEC(@sql);
SET @sql = N'USE ' + QUOTENAME(@db) + N';
  EXEC(''CREATE SCHEMA dw''); EXEC(''CREATE SCHEMA etl''); EXEC(''CREATE SCHEMA stg'');
  CREATE TABLE etl.Watermark (Name varchar(50) NOT NULL PRIMARY KEY, LastID int NOT NULL);
  CREATE TABLE dw.FactOrder (SalesOrderID int NOT NULL PRIMARY KEY, CustomerID int NOT NULL, OrderDate date NOT NULL,
    OrderMonth char(7) NOT NULL, TotalDue decimal(19,4) NOT NULL, SizeClass varchar(6) NOT NULL);
  CREATE TABLE stg.CustomerMonthDelta (CustomerID int NOT NULL, OrderMonth char(7) NOT NULL, Orders int NOT NULL, Total decimal(19,4) NOT NULL);
  CREATE TABLE dw.CustomerMonth (CustomerID int NOT NULL, OrderMonth char(7) NOT NULL, Orders int NOT NULL, Total decimal(19,4) NOT NULL,
    PRIMARY KEY (CustomerID, OrderMonth));
  CREATE TABLE etl.RunLog (RunID int IDENTITY PRIMARY KEY, Status varchar(10) NOT NULL, FromID int NOT NULL, RowsRead int NULL,
    LoggedAt datetime2 NOT NULL DEFAULT SYSDATETIME());
  INSERT etl.Watermark VALUES (''SalesOrder'', 52000);
  INSERT dw.FactOrder SELECT SalesOrderID, CustomerID, CAST(OrderDate AS date), CONVERT(char(7), OrderDate, 126), TotalDue,
    CASE WHEN TotalDue >= 900 THEN ''Large'' WHEN TotalDue >= 300 THEN ''Medium'' ELSE ''Small'' END
    FROM SsisCmp_Source.Sales.SalesOrderHeader WHERE SalesOrderID <= 52000;
  INSERT dw.CustomerMonth SELECT CustomerID, OrderMonth, COUNT(*), SUM(TotalDue) FROM dw.FactOrder GROUP BY CustomerID, OrderMonth;';
EXEC(@sql);
