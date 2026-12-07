-- Warehouse for the Dimension task. run.ps1 replaces SsisCmp_WH_Dimension with each run's database name.
-- The source table lives in this database (src schema) so the acceptance test can change it between loads.
DECLARE @db sysname = N'SsisCmp_WH_Dimension', @sql nvarchar(max);
IF DB_ID(@db) IS NOT NULL BEGIN SET @sql = N'ALTER DATABASE ' + QUOTENAME(@db) + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ' + QUOTENAME(@db); EXEC(@sql); END
SET @sql = N'CREATE DATABASE ' + QUOTENAME(@db); EXEC(@sql);
SET @sql = N'USE ' + QUOTENAME(@db) + N';
  EXEC(''CREATE SCHEMA src''); EXEC(''CREATE SCHEMA dw''); EXEC(''CREATE SCHEMA etl''); EXEC(''CREATE SCHEMA work'');
  CREATE TABLE src.Customer (CustomerID int NOT NULL PRIMARY KEY, Name nvarchar(60) NOT NULL, City nvarchar(40) NOT NULL,
    Segment varchar(10) NOT NULL, Email nvarchar(80) NULL);
  CREATE TABLE dw.DimCustomer (CustomerKey int IDENTITY PRIMARY KEY, CustomerID int NOT NULL, Name nvarchar(60) NOT NULL,
    City nvarchar(40) NOT NULL, Segment varchar(10) NOT NULL, Email nvarchar(80) NULL, ValidFrom date NOT NULL, ValidTo date NULL,
    IsCurrent bit NOT NULL);
  CREATE TABLE etl.LoadLog (LoadID int IDENTITY PRIMARY KEY, LoadDate date NOT NULL, Inserted int NOT NULL, NewVersions int NOT NULL,
    Updated int NOT NULL, Closed int NOT NULL, LoggedAt datetime2 NOT NULL DEFAULT SYSDATETIME());
  WITH n AS (SELECT TOP 200 ROW_NUMBER() OVER (ORDER BY (SELECT 1)) i FROM sys.all_objects)
  INSERT src.Customer SELECT 1000 + i,
    CASE i % 25 WHEN 0 THEN N''Zo''+NCHAR(235)+N'' '' WHEN 7 THEN N''Jos''+NCHAR(233)+N'' '' ELSE N''Customer '' END + CAST(i AS nvarchar(10)),
    CHOOSE(i % 8 + 1, N''London'', N''Paris'', N''Malm''+NCHAR(246)+N'''', N''S''+NCHAR(227)+N''o Paulo'', N''Berlin'', N''Sofia'', N''Toronto'', N''Krak''+NCHAR(243)+N''w''),
    CHOOSE(i % 3 + 1, ''Retail'', ''Wholesale'', ''Online''),
    CASE WHEN i % 10 = 0 THEN NULL ELSE N''c'' + CAST(i AS nvarchar(10)) + N''@example.com'' END
  FROM n;';
EXEC(@sql);
