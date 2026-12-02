-- Shared fixture for the toolkit-vs-plain comparison. Re-runnable.
SET NOCOUNT ON;
IF DB_ID(N'SsisCmp_Source') IS NOT NULL BEGIN ALTER DATABASE SsisCmp_Source SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE SsisCmp_Source; END
CREATE DATABASE SsisCmp_Source;
GO
USE SsisCmp_Source;
GO
CREATE SCHEMA Person;
GO
CREATE SCHEMA Sales;
GO
CREATE TABLE Person.Person (BusinessEntityID int PRIMARY KEY, FirstName nvarchar(50) NOT NULL, LastName nvarchar(50) NOT NULL);
CREATE TABLE Person.EmailAddress (BusinessEntityID int PRIMARY KEY, EmailAddress nvarchar(50) NULL);
CREATE TABLE Sales.Customer (CustomerID int PRIMARY KEY, PersonID int NULL, StoreID int NULL, TerritoryID int NULL,
  AccountNumber AS ISNULL('AW' + RIGHT('00000000' + CAST(CustomerID AS varchar(8)), 8), ''));
CREATE TABLE Sales.SalesOrderHeader (SalesOrderID int PRIMARY KEY, CustomerID int NOT NULL, OrderDate datetime NOT NULL, TotalDue money NOT NULL);
WITH n AS (SELECT TOP (300) ROW_NUMBER() OVER (ORDER BY (SELECT 1)) i FROM sys.all_objects)
INSERT Person.Person SELECT i,
  CASE WHEN i % 10 = 0 THEN N'  Ann' + CAST(i AS nvarchar(10)) + N'  ' ELSE N'First' + CAST(i AS nvarchar(10)) END,
  CASE WHEN i % 13 = 0 THEN N'smith' + CAST(i AS nvarchar(10)) + N'   ' ELSE N'smith' + CAST(i AS nvarchar(10)) END FROM n;
WITH n AS (SELECT TOP (300) ROW_NUMBER() OVER (ORDER BY (SELECT 1)) i FROM sys.all_objects)
INSERT Person.EmailAddress SELECT i,
  CASE WHEN i % 11 = 0 THEN NULL WHEN i % 3 = 0 THEN N'First' + CAST(i AS nvarchar(10)) + N'@Contoso.COM' ELSE N'first' + CAST(i AS nvarchar(10)) + N'@example.com' END FROM n;
WITH n AS (SELECT TOP (300) ROW_NUMBER() OVER (ORDER BY (SELECT 1)) i FROM sys.all_objects)
INSERT Sales.Customer (CustomerID, PersonID, StoreID, TerritoryID) SELECT 20000 + i, i,
  CASE WHEN i % 4 = 0 THEN i % 30 + 1 END, CASE WHEN i % 9 = 0 THEN NULL ELSE i % 5 + 1 END FROM n;
WITH n AS (SELECT TOP (3000) ROW_NUMBER() OVER (ORDER BY (SELECT 1)) j FROM sys.all_objects a CROSS JOIN sys.all_objects b)
INSERT Sales.SalesOrderHeader SELECT 50000 + j, 20000 + (j * 7 % 300) + 1, DATEADD(day, j % 91, '2026-09-01'),
  CAST((j * 37 % 1000) + 50 + (j % 100) / 100.0 AS money) FROM n;
GO
-- Two identical, empty warehouses: one per arm.
DECLARE @db sysname, @sql nvarchar(max);
DECLARE c CURSOR LOCAL FOR SELECT v FROM (VALUES (N'SsisCmp_WH_Toolkit'), (N'SsisCmp_WH_Plain')) x(v);
OPEN c; FETCH c INTO @db;
WHILE @@FETCH_STATUS = 0 BEGIN
  IF DB_ID(@db) IS NOT NULL BEGIN SET @sql = N'ALTER DATABASE ' + QUOTENAME(@db) + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ' + QUOTENAME(@db); EXEC(@sql); END
  SET @sql = N'CREATE DATABASE ' + QUOTENAME(@db); EXEC(@sql);
  SET @sql = N'USE ' + QUOTENAME(@db) + N';
    EXEC(''CREATE SCHEMA stg''); EXEC(''CREATE SCHEMA etl'');
    CREATE TABLE stg.Customer (CustomerID int NOT NULL PRIMARY KEY, AccountNumber varchar(10) NOT NULL, FullName nvarchar(110) NOT NULL,
      CustomerType nvarchar(10) NOT NULL, TerritoryID int NOT NULL, EmailDomain nvarchar(50) NOT NULL, LoadDate date NOT NULL);
    CREATE TABLE stg.CustomerReject (CustomerID int NOT NULL, RejectReason nvarchar(50) NOT NULL, LoadDate date NOT NULL);
    CREATE TABLE etl.PackageRun (RunID int IDENTITY PRIMARY KEY, PackageName nvarchar(100) NOT NULL, LoadDate date NOT NULL,
      RowsLoaded int NOT NULL, RowsRejected int NOT NULL, LoggedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());';
  EXEC(@sql);
  FETCH c INTO @db;
END
GO
