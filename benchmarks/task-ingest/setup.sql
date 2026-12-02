-- Warehouse for the OrderIngest task. run.ps1 replaces SsisCmp_WH_Ingest with each run's database name.
-- Needs SsisCmp_Source (benchmarks\task\setup.sql).
DECLARE @db sysname = N'SsisCmp_WH_Ingest', @sql nvarchar(max);
IF DB_ID(@db) IS NOT NULL BEGIN SET @sql = N'ALTER DATABASE ' + QUOTENAME(@db) + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ' + QUOTENAME(@db); EXEC(@sql); END
SET @sql = N'CREATE DATABASE ' + QUOTENAME(@db); EXEC(@sql);
SET @sql = N'USE ' + QUOTENAME(@db) + N';
  CREATE TABLE dbo.Orders (OrderID int NOT NULL, CustomerName nvarchar(60) NOT NULL, Amount decimal(18,2) NOT NULL, OrderDate date NOT NULL, SourceFile nvarchar(260) NOT NULL);
  CREATE TABLE dbo.OrderErrors (ErrorCode int NOT NULL, ErrorColumn int NULL, RawRecord varchar(max) NOT NULL);
  CREATE TABLE dbo.CustomerAdo (CustomerID int NOT NULL, AccountNumber varchar(10) NOT NULL, TerritoryID int NULL);
  CREATE TABLE dbo.CustomerOdbc (CustomerID int NOT NULL, AccountNumber varchar(10) NOT NULL, TerritoryID int NULL);
  CREATE TABLE dbo.BatchLog (BatchNo int NOT NULL, Kind varchar(10) NOT NULL);';
EXEC(@sql);
