-- Migration: 010_PerformanceIndexesStep5.sql
-- Target:    EcommerceDb
-- Purpose:   Audit Step 5 (PERF-02) performance index additions and covering upgrades:
--            1. IX_OrderItems_ProductId for purchase-verification review checks
--            2. IX_InventoryTransactions_ProductId upgrade with chronological sort + covering columns
--            3. IX_Payments_Status_CreatedAt and IX_Payments_CreatedAt covering indexes
--            4. IX_ProductReviews_ProductId covering upgrade (INCLUDE Rating)
--            5. UX_ProductImages_OnePrimaryPerProduct covering upgrade (INCLUDE ImageUrl, DisplayOrder)
--            Fully idempotent: safe to run repeatedly.

SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET XACT_ABORT ON;
GO

BEGIN TRY
    BEGIN TRANSACTION;

    -- 1. OrderItems: ProductId covering OrderId (avoids PK_OrderItems Clustered Index Scan)
    IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_OrderItems_ProductId'
          AND object_id = OBJECT_ID(N'dbo.OrderItems')
    )
    BEGIN
        CREATE NONCLUSTERED INDEX IX_OrderItems_ProductId
            ON dbo.OrderItems (ProductId)
            INCLUDE (OrderId);
    END;

    -- 2. InventoryTransactions: upgrade IX_InventoryTransactions_ProductId with CreatedAt DESC, InventoryTransactionId DESC + covering columns
    IF EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_InventoryTransactions_ProductId'
          AND object_id = OBJECT_ID(N'dbo.InventoryTransactions')
    )
    AND NOT EXISTS (
        SELECT 1
        FROM sys.index_columns ic
        JOIN sys.indexes i ON ic.object_id = i.object_id AND ic.index_id = i.index_id
        WHERE i.object_id = OBJECT_ID(N'dbo.InventoryTransactions')
          AND i.name = N'IX_InventoryTransactions_ProductId'
          AND COL_NAME(ic.object_id, ic.column_id) = N'CreatedAt'
          AND ic.is_included_column = 0
    )
    BEGIN
        DROP INDEX IX_InventoryTransactions_ProductId ON dbo.InventoryTransactions;
    END;

    IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_InventoryTransactions_ProductId'
          AND object_id = OBJECT_ID(N'dbo.InventoryTransactions')
    )
    BEGIN
        CREATE NONCLUSTERED INDEX IX_InventoryTransactions_ProductId
            ON dbo.InventoryTransactions (ProductId, CreatedAt DESC, InventoryTransactionId DESC)
            INCLUDE (QuantityChange, TransactionType, ReferenceOrderId, Notes);
    END;

    -- 3. Payments: covering indexes for status-filtered and unfiltered ordered history
    IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_Payments_Status_CreatedAt'
          AND object_id = OBJECT_ID(N'dbo.Payments')
    )
    BEGIN
        CREATE NONCLUSTERED INDEX IX_Payments_Status_CreatedAt
            ON dbo.Payments (Status, CreatedAt DESC, PaymentId DESC)
            INCLUDE (OrderId, Provider, ProviderReference, Amount, PaidAt, ExpiresAt);
    END;

    IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_Payments_CreatedAt'
          AND object_id = OBJECT_ID(N'dbo.Payments')
    )
    BEGIN
        CREATE NONCLUSTERED INDEX IX_Payments_CreatedAt
            ON dbo.Payments (CreatedAt DESC, PaymentId DESC)
            INCLUDE (OrderId, Provider, ProviderReference, Amount, Status, PaidAt, ExpiresAt);
    END;

    -- 4. ProductReviews: upgrade IX_ProductReviews_ProductId to INCLUDE (Rating)
    IF EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_ProductReviews_ProductId'
          AND object_id = OBJECT_ID(N'dbo.ProductReviews')
    )
    AND NOT EXISTS (
        SELECT 1
        FROM sys.index_columns ic
        JOIN sys.indexes i ON ic.object_id = i.object_id AND ic.index_id = i.index_id
        WHERE i.object_id = OBJECT_ID(N'dbo.ProductReviews')
          AND i.name = N'IX_ProductReviews_ProductId'
          AND COL_NAME(ic.object_id, ic.column_id) = N'Rating'
          AND ic.is_included_column = 1
    )
    BEGIN
        DROP INDEX IX_ProductReviews_ProductId ON dbo.ProductReviews;
    END;

    IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_ProductReviews_ProductId'
          AND object_id = OBJECT_ID(N'dbo.ProductReviews')
    )
    BEGIN
        CREATE NONCLUSTERED INDEX IX_ProductReviews_ProductId
            ON dbo.ProductReviews (ProductId)
            INCLUDE (Rating);
    END;

    -- 5. ProductImages: upgrade UX_ProductImages_OnePrimaryPerProduct to INCLUDE (ImageUrl, DisplayOrder)
    IF EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'UX_ProductImages_OnePrimaryPerProduct'
          AND object_id = OBJECT_ID(N'dbo.ProductImages')
    )
    AND NOT EXISTS (
        SELECT 1
        FROM sys.index_columns ic
        JOIN sys.indexes i ON ic.object_id = i.object_id AND ic.index_id = i.index_id
        WHERE i.object_id = OBJECT_ID(N'dbo.ProductImages')
          AND i.name = N'UX_ProductImages_OnePrimaryPerProduct'
          AND COL_NAME(ic.object_id, ic.column_id) = N'ImageUrl'
          AND ic.is_included_column = 1
    )
    BEGIN
        DROP INDEX UX_ProductImages_OnePrimaryPerProduct ON dbo.ProductImages;
    END;

    IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'UX_ProductImages_OnePrimaryPerProduct'
          AND object_id = OBJECT_ID(N'dbo.ProductImages')
    )
    BEGIN
        CREATE UNIQUE NONCLUSTERED INDEX UX_ProductImages_OnePrimaryPerProduct
            ON dbo.ProductImages (ProductId)
            INCLUDE (ImageUrl, DisplayOrder)
            WHERE IsPrimary = 1;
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
