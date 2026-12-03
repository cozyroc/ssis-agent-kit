-- Demo data for the examples: a small retail chain (stores, products, sales). Re-runnable.
--   sqlcmd -S localhost -E -i examples\setup.sql
-- Creates SsisKitDemo_Src (source, read only for the examples) and an empty SsisKitDemo_DW (the examples create their own tables there).
SET NOCOUNT ON;
IF DB_ID(N'SsisKitDemo_Src') IS NOT NULL BEGIN ALTER DATABASE SsisKitDemo_Src SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE SsisKitDemo_Src; END
CREATE DATABASE SsisKitDemo_Src;
IF DB_ID(N'SsisKitDemo_DW') IS NOT NULL BEGIN ALTER DATABASE SsisKitDemo_DW SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE SsisKitDemo_DW; END
CREATE DATABASE SsisKitDemo_DW;
GO
USE SsisKitDemo_Src;
GO
CREATE SCHEMA shop;
GO
CREATE TABLE shop.Store (StoreID int PRIMARY KEY, StoreCode varchar(8) NOT NULL, City nvarchar(40) NOT NULL, Region nvarchar(20) NULL, OpenedOn date NOT NULL);
CREATE TABLE shop.Product (ProductID int PRIMARY KEY, Sku varchar(12) NOT NULL, Name nvarchar(60) NOT NULL, Category nvarchar(30) NOT NULL,
  ListPrice decimal(10,2) NOT NULL, Discontinued bit NOT NULL);
CREATE TABLE shop.Sale (SaleID int PRIMARY KEY, StoreID int NOT NULL, ProductID int NOT NULL, SoldAt datetime2(0) NOT NULL,
  Quantity int NOT NULL, UnitPrice decimal(10,2) NOT NULL, Discount decimal(4,2) NULL);
WITH n AS (SELECT TOP (20) ROW_NUMBER() OVER (ORDER BY (SELECT 1)) i FROM sys.all_objects)
INSERT shop.Store SELECT i, 'ST' + RIGHT('000' + CAST(i AS varchar(3)), 3),
  CHOOSE(i % 5 + 1, N'Lyon', N'Graz', N'Porto', N'Malm' + NCHAR(246), N'Brno') + N' ' + CAST(i AS nvarchar(3)),
  CASE WHEN i % 7 = 0 THEN NULL ELSE CHOOSE(i % 3 + 1, N'North', N'South', N'West') END, DATEADD(month, -i * 5, '2025-01-01') FROM n;
WITH n AS (SELECT TOP (120) ROW_NUMBER() OVER (ORDER BY (SELECT 1)) i FROM sys.all_objects)
INSERT shop.Product SELECT i, 'SKU-' + RIGHT('00000' + CAST(i * 37 AS varchar(6)), 5),
  CASE WHEN i % 9 = 0 THEN N'  ' ELSE N'' END + CHOOSE(i % 4 + 1, N'Kettle ', N'Lamp ', N'Chair ', N'Mug ') + CAST(i AS nvarchar(4)) + CASE WHEN i % 6 = 0 THEN N' ' ELSE N'' END,
  CHOOSE(i % 4 + 1, N'Kitchen', N'Lighting', N'Furniture', N'Tableware'), CAST(4.5 + (i * 13 % 200) + (i % 4) * 0.25 AS decimal(10,2)),
  CASE WHEN i % 15 = 0 THEN 1 ELSE 0 END FROM n;
WITH n AS (SELECT TOP (6000) ROW_NUMBER() OVER (ORDER BY (SELECT 1)) j FROM sys.all_objects a CROSS JOIN sys.all_objects b)
INSERT shop.Sale SELECT 100000 + j, j % 20 + 1, (j * 11) % 120 + 1, DATEADD(minute, j * 43 % 1440, DATEADD(day, j % 181, CAST('2025-01-01' AS datetime2(0)))),
  j % 5 + 1, CAST(4.5 + ((j * 11) % 120 + 1) * 13 % 200 + (j % 3) * 0.5 AS decimal(10,2)), CASE WHEN j % 8 = 0 THEN 0.10 WHEN j % 13 = 0 THEN 0.25 END FROM n;
GO
