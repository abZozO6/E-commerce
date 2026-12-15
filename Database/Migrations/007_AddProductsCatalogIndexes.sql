-- Migration: 007_AddProductsCatalogIndexes.sql
-- Target:    EcommerceDb
-- Purpose:   Add non-redundant, filtered covering indexes on dbo.Products tailored
--            to high-frequency public catalog pagination, category filtering, and
--            price filtering/sorting without duplicating existing BrandId/Slug/SKU indexes.
--            Idempotent: safe to run repeatedly without altering data.

SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET XACT_ABORT ON;
GO

BEGIN TRY
    BEGIN TRANSACTION;

    IF OBJECT_ID(N'dbo.Products', N'U') IS NULL
    BEGIN
        THROW 50001,
            'Cannot apply Products catalog index migration: dbo.Products does not exist.',
            1;
    END;

    -- 1. Default catalog browsing and counting (WHERE IsActive = 1 ORDER BY CreatedAt DESC, ProductId DESC)
    IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_Products_Active_CreatedAt'
          AND object_id = OBJECT_ID(N'dbo.Products')
    )
    BEGIN
        CREATE NONCLUSTERED INDEX IX_Products_Active_CreatedAt
            ON dbo.Products (CreatedAt DESC, ProductId DESC)
            INCLUDE (CategoryId, BrandId, Name, Slug, Price, StockQuantity)
            WHERE IsActive = 1;
    END;

    -- 2. Primary storefront category browse with default newest ordering
    --    (existing IX_Products_CategoryId is unfiltered and unsorted)
    IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_Products_Active_Category_CreatedAt'
          AND object_id = OBJECT_ID(N'dbo.Products')
    )
    BEGIN
        CREATE NONCLUSTERED INDEX IX_Products_Active_Category_CreatedAt
            ON dbo.Products (CategoryId, CreatedAt DESC, ProductId DESC)
            INCLUDE (BrandId, Name, Slug, Price, StockQuantity)
            WHERE IsActive = 1;
    END;

    -- 3. Price range filtering + bidirectional price sorting:
    --    (Price ASC, ProductId ASC) supports forward scans for price_asc and backward scans for price_desc
    IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_Products_Active_Price'
          AND object_id = OBJECT_ID(N'dbo.Products')
    )
    BEGIN
        CREATE NONCLUSTERED INDEX IX_Products_Active_Price
            ON dbo.Products (Price ASC, ProductId ASC)
            INCLUDE (CategoryId, BrandId, Name, Slug, StockQuantity, CreatedAt)
            WHERE IsActive = 1;
    END;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0
    BEGIN
        ROLLBACK TRANSACTION;
    END;

    THROW;
END CATCH;
GO
