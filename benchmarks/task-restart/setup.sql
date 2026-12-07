-- Warehouse for the Restart task. run.ps1 replaces SsisCmp_WH_Restart with each run's database name.
DECLARE @db sysname = N'SsisCmp_WH_Restart', @sql nvarchar(max);
IF DB_ID(@db) IS NOT NULL BEGIN SET @sql = N'ALTER DATABASE ' + QUOTENAME(@db) + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ' + QUOTENAME(@db); EXEC(@sql); END
SET @sql = N'CREATE DATABASE ' + QUOTENAME(@db); EXEC(@sql);
SET @sql = N'USE ' + QUOTENAME(@db) + N';
  EXEC(''CREATE SCHEMA src''); EXEC(''CREATE SCHEMA stage''); EXEC(''CREATE SCHEMA dw''); EXEC(''CREATE SCHEMA etl'');
  CREATE TABLE src.Orders (OrderID int NOT NULL PRIMARY KEY, Customer nvarchar(40) NOT NULL, Amount decimal(12,2) NOT NULL);
  CREATE TABLE stage.Orders (OrderID int NOT NULL PRIMARY KEY, Customer nvarchar(40) NOT NULL, Amount decimal(12,2) NOT NULL);
  CREATE TABLE dw.Orders (OrderID int NOT NULL PRIMARY KEY, Customer nvarchar(40) NOT NULL, Amount decimal(12,2) NOT NULL, RunTag varchar(20) NOT NULL);
  CREATE TABLE etl.StepLog (LogID int IDENTITY PRIMARY KEY, RunTag varchar(20) NOT NULL, Step varchar(20) NOT NULL, LoggedAt datetime2 NOT NULL DEFAULT SYSDATETIME());
  CREATE TABLE etl.Switch (Name varchar(20) NOT NULL PRIMARY KEY, FailNow bit NOT NULL);
  INSERT etl.Switch VALUES (''Publish'', 0);
  WITH n AS (SELECT TOP 50 ROW_NUMBER() OVER (ORDER BY (SELECT 1)) i FROM sys.all_objects)
  INSERT src.Orders SELECT 7000 + i, N''Customer '' + CAST(i % 12 AS nvarchar(5)), CAST((i * 29) % 400 + 0.5 AS decimal(12,2)) FROM n;';
EXEC(@sql);
SET @sql = N'USE ' + QUOTENAME(@db) + N'; EXEC(''
CREATE PROCEDURE etl.usp_Publish @RunTag varchar(20) AS
BEGIN
  SET NOCOUNT ON;
  IF EXISTS (SELECT 1 FROM etl.Switch WHERE Name = ''''Publish'''' AND FailNow = 1) THROW 50001, ''''Publish is switched off (etl.Switch)'''', 1;
  BEGIN TRAN;
  DELETE dw.Orders;
  INSERT dw.Orders (OrderID, Customer, Amount, RunTag) SELECT OrderID, Customer, Amount, @RunTag FROM stage.Orders;
  INSERT etl.StepLog (RunTag, Step) VALUES (@RunTag, ''''Publish'''');
  COMMIT;
END'')';
EXEC(@sql);
