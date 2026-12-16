-- Migration: 009_OptimizeIndexesAndCleanupDuplicates.sql
-- Target:    EcommerceDb
-- Purpose:   HIGH-01, MED-01, MED-02, HIGH-02, LOW-04:
--            1. Add missing operational indexes on Orders, InventoryTransactions, and Payments.
--            2. Drop duplicate unique indexes on Payments, ProductImages, ProductReviews, ProductSpecifications.
--            3. Upgrade covering indexes on Products (007), OrderStatusAuditLogs (003), and PaymentStatusAuditLogs (002).
--            4. Ensure strict XOR CK_OrderStatusAuditLogs_Actor and audit status CHECK constraints.

SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET XACT_ABORT ON;
GO

BEGIN TRY
    BEGIN TRANSACTION;

    -- ============================================================
    -- 1. Missing operational indexes
    -- ============================================================
    IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_Orders_CouponId'
          AND object_id = OBJECT_ID(N'dbo.Orders')
    )
    BEGIN
        CREATE NONCLUSTERED INDEX IX_Orders_CouponId
            ON dbo.Orders (CouponId)
            INCLUDE (Status)
            WHERE CouponId IS NOT NULL;
    END;

    IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_Orders_Status_CreatedAt'
          AND object_id = OBJECT_ID(N'dbo.Orders')
    )
    BEGIN
        CREATE NONCLUSTERED INDEX IX_Orders_Status_CreatedAt
            ON dbo.Orders (Status, CreatedAt DESC);
    END;

    IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_Orders_CreatedAt'
          AND object_id = OBJECT_ID(N'dbo.Orders')
    )
    BEGIN
        CREATE NONCLUSTERED INDEX IX_Orders_CreatedAt
            ON dbo.Orders (CreatedAt DESC);
    END;

    IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_InventoryTransactions_ReferenceOrderId'
          AND object_id = OBJECT_ID(N'dbo.InventoryTransactions')
    )
    BEGIN
        CREATE NONCLUSTERED INDEX IX_InventoryTransactions_ReferenceOrderId
            ON dbo.InventoryTransactions (ReferenceOrderId, CreatedAt DESC, InventoryTransactionId DESC)
            WHERE ReferenceOrderId IS NOT NULL;
    END;

    IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_Payments_ProviderReference'
          AND object_id = OBJECT_ID(N'dbo.Payments')
    )
    BEGIN
        CREATE NONCLUSTERED INDEX IX_Payments_ProviderReference
            ON dbo.Payments (ProviderReference)
            WHERE ProviderReference IS NOT NULL;
    END;

    -- ============================================================
    -- 2. Drop duplicate unique indexes while guaranteeing canonical ones exist
    -- ============================================================
    IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'UX_Payments_Provider_ProviderReference'
          AND object_id = OBJECT_ID(N'dbo.Payments')
    )
    BEGIN
        CREATE UNIQUE NONCLUSTERED INDEX UX_Payments_Provider_ProviderReference
            ON dbo.Payments (Provider, ProviderReference)
            WHERE ProviderReference IS NOT NULL;
    END;

    IF EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'UX_Payments_ProviderReference'
          AND object_id = OBJECT_ID(N'dbo.Payments')
    )
    BEGIN
        DROP INDEX UX_Payments_ProviderReference ON dbo.Payments;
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
            WHERE IsPrimary = 1;
    END;

    IF EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'UX_ProductImages_Primary'
          AND object_id = OBJECT_ID(N'dbo.ProductImages')
    )
    BEGIN
        DROP INDEX UX_ProductImages_Primary ON dbo.ProductImages;
    END;

    IF EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'UX_ProductReviews_ProductId_UserId'
          AND object_id = OBJECT_ID(N'dbo.ProductReviews')
    )
    BEGIN
        DROP INDEX UX_ProductReviews_ProductId_UserId ON dbo.ProductReviews;
    END;

    IF EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'UX_ProductSpecifications_ProductId_SpecName'
          AND object_id = OBJECT_ID(N'dbo.ProductSpecifications')
    )
    BEGIN
        DROP INDEX UX_ProductSpecifications_ProductId_SpecName ON dbo.ProductSpecifications;
    END;

    -- ============================================================
    -- 3. Upgrade covering indexes (Products 007 + Name sort, Audit Logs)
    -- ============================================================
    IF EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_Products_Active_CreatedAt'
          AND object_id = OBJECT_ID(N'dbo.Products')
    )
    AND NOT EXISTS (
        SELECT 1
        FROM sys.index_columns ic
        JOIN sys.indexes i ON ic.object_id = i.object_id AND ic.index_id = i.index_id
        WHERE i.object_id = OBJECT_ID(N'dbo.Products')
          AND i.name = N'IX_Products_Active_CreatedAt'
          AND COL_NAME(ic.object_id, ic.column_id) = N'SKU'
    )
    BEGIN
        DROP INDEX IX_Products_Active_CreatedAt ON dbo.Products;
    END;

    IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_Products_Active_CreatedAt'
          AND object_id = OBJECT_ID(N'dbo.Products')
    )
    BEGIN
        CREATE NONCLUSTERED INDEX IX_Products_Active_CreatedAt
            ON dbo.Products (CreatedAt DESC, ProductId DESC)
            INCLUDE (CategoryId, BrandId, Name, Slug, SKU, Price, StockQuantity)
            WHERE IsActive = 1;
    END;

    IF EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_Products_Active_Category_CreatedAt'
          AND object_id = OBJECT_ID(N'dbo.Products')
    )
    AND NOT EXISTS (
        SELECT 1
        FROM sys.index_columns ic
        JOIN sys.indexes i ON ic.object_id = i.object_id AND ic.index_id = i.index_id
        WHERE i.object_id = OBJECT_ID(N'dbo.Products')
          AND i.name = N'IX_Products_Active_Category_CreatedAt'
          AND COL_NAME(ic.object_id, ic.column_id) = N'SKU'
    )
    BEGIN
        DROP INDEX IX_Products_Active_Category_CreatedAt ON dbo.Products;
    END;

    IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_Products_Active_Category_CreatedAt'
          AND object_id = OBJECT_ID(N'dbo.Products')
    )
    BEGIN
        CREATE NONCLUSTERED INDEX IX_Products_Active_Category_CreatedAt
            ON dbo.Products (CategoryId, CreatedAt DESC, ProductId DESC)
            INCLUDE (BrandId, Name, Slug, SKU, Price, StockQuantity)
            WHERE IsActive = 1;
    END;

    IF EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_Products_Active_Price'
          AND object_id = OBJECT_ID(N'dbo.Products')
    )
    AND NOT EXISTS (
        SELECT 1
        FROM sys.index_columns ic
        JOIN sys.indexes i ON ic.object_id = i.object_id AND ic.index_id = i.index_id
        WHERE i.object_id = OBJECT_ID(N'dbo.Products')
          AND i.name = N'IX_Products_Active_Price'
          AND COL_NAME(ic.object_id, ic.column_id) = N'SKU'
    )
    BEGIN
        DROP INDEX IX_Products_Active_Price ON dbo.Products;
    END;

    IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_Products_Active_Price'
          AND object_id = OBJECT_ID(N'dbo.Products')
    )
    BEGIN
        CREATE NONCLUSTERED INDEX IX_Products_Active_Price
            ON dbo.Products (Price ASC, ProductId ASC)
            INCLUDE (CategoryId, BrandId, Name, Slug, SKU, StockQuantity, CreatedAt)
            WHERE IsActive = 1;
    END;

    IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_Products_Active_Name'
          AND object_id = OBJECT_ID(N'dbo.Products')
    )
    BEGIN
        CREATE NONCLUSTERED INDEX IX_Products_Active_Name
            ON dbo.Products (Name ASC, ProductId ASC)
            INCLUDE (CategoryId, BrandId, Slug, SKU, Price, StockQuantity, CreatedAt)
            WHERE IsActive = 1;
    END;

    IF EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_OrderStatusAuditLogs_OrderId'
          AND object_id = OBJECT_ID(N'dbo.OrderStatusAuditLogs')
    )
    AND NOT EXISTS (
        SELECT 1
        FROM sys.index_columns ic
        JOIN sys.indexes i ON ic.object_id = i.object_id AND ic.index_id = i.index_id
        WHERE i.object_id = OBJECT_ID(N'dbo.OrderStatusAuditLogs')
          AND i.name = N'IX_OrderStatusAuditLogs_OrderId'
          AND COL_NAME(ic.object_id, ic.column_id) = N'Reason'
    )
    BEGIN
        DROP INDEX IX_OrderStatusAuditLogs_OrderId ON dbo.OrderStatusAuditLogs;
    END;

    IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_OrderStatusAuditLogs_OrderId'
          AND object_id = OBJECT_ID(N'dbo.OrderStatusAuditLogs')
    )
    BEGIN
        CREATE NONCLUSTERED INDEX IX_OrderStatusAuditLogs_OrderId
            ON dbo.OrderStatusAuditLogs (OrderId)
            INCLUDE (ChangedAt, OldStatus, NewStatus, AdminUserId, CustomerUserId, Reason);
    END;

    IF EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_PaymentStatusAuditLogs_PaymentId'
          AND object_id = OBJECT_ID(N'dbo.PaymentStatusAuditLogs')
    )
    AND NOT EXISTS (
        SELECT 1
        FROM sys.index_columns ic
        JOIN sys.indexes i ON ic.object_id = i.object_id AND ic.index_id = i.index_id
        WHERE i.object_id = OBJECT_ID(N'dbo.PaymentStatusAuditLogs')
          AND i.name = N'IX_PaymentStatusAuditLogs_PaymentId'
          AND COL_NAME(ic.object_id, ic.column_id) = N'Reason'
    )
    BEGIN
        DROP INDEX IX_PaymentStatusAuditLogs_PaymentId ON dbo.PaymentStatusAuditLogs;
    END;

    IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_PaymentStatusAuditLogs_PaymentId'
          AND object_id = OBJECT_ID(N'dbo.PaymentStatusAuditLogs')
    )
    BEGIN
        CREATE NONCLUSTERED INDEX IX_PaymentStatusAuditLogs_PaymentId
            ON dbo.PaymentStatusAuditLogs (PaymentId)
            INCLUDE (ChangedAt, OldStatus, NewStatus, AdminUserId, TransactionReference, Reason);
    END;

    -- ============================================================
    -- 4. Enforce strict XOR CK_OrderStatusAuditLogs_Actor
    -- ============================================================
    IF EXISTS (
        SELECT 1
        FROM sys.check_constraints
        WHERE name = N'CK_OrderStatusAuditLogs_Actor'
          AND parent_object_id = OBJECT_ID(N'dbo.OrderStatusAuditLogs')
          AND definition NOT LIKE N'%IS NULL%'
    )
    BEGIN
        ALTER TABLE dbo.OrderStatusAuditLogs DROP CONSTRAINT CK_OrderStatusAuditLogs_Actor;
    END;

    IF NOT EXISTS (
        SELECT 1
        FROM sys.check_constraints
        WHERE name = N'CK_OrderStatusAuditLogs_Actor'
          AND parent_object_id = OBJECT_ID(N'dbo.OrderStatusAuditLogs')
    )
    BEGIN
        ALTER TABLE dbo.OrderStatusAuditLogs ADD CONSTRAINT CK_OrderStatusAuditLogs_Actor
            CHECK (
                (AdminUserId IS NOT NULL AND CustomerUserId IS NULL)
                OR (AdminUserId IS NULL AND CustomerUserId IS NOT NULL)
            );
    END;

    -- ============================================================
    -- 5. Add audit log status CHECK constraints (LOW-04)
    -- ============================================================
    IF NOT EXISTS (
        SELECT 1
        FROM sys.check_constraints
        WHERE name = N'CK_OrderStatusAuditLogs_OldStatus'
          AND parent_object_id = OBJECT_ID(N'dbo.OrderStatusAuditLogs')
    )
    BEGIN
        ALTER TABLE dbo.OrderStatusAuditLogs ADD CONSTRAINT CK_OrderStatusAuditLogs_OldStatus
            CHECK (OldStatus IN ('Pending', 'Confirmed', 'Processing', 'Shipped', 'Delivered', 'Cancelled', 'Returned'));
    END;

    IF NOT EXISTS (
        SELECT 1
        FROM sys.check_constraints
        WHERE name = N'CK_OrderStatusAuditLogs_NewStatus'
          AND parent_object_id = OBJECT_ID(N'dbo.OrderStatusAuditLogs')
    )
    BEGIN
        ALTER TABLE dbo.OrderStatusAuditLogs ADD CONSTRAINT CK_OrderStatusAuditLogs_NewStatus
            CHECK (NewStatus IN ('Pending', 'Confirmed', 'Processing', 'Shipped', 'Delivered', 'Cancelled', 'Returned'));
    END;

    IF NOT EXISTS (
        SELECT 1
        FROM sys.check_constraints
        WHERE name = N'CK_PaymentStatusAuditLogs_OldStatus'
          AND parent_object_id = OBJECT_ID(N'dbo.PaymentStatusAuditLogs')
    )
    BEGIN
        ALTER TABLE dbo.PaymentStatusAuditLogs ADD CONSTRAINT CK_PaymentStatusAuditLogs_OldStatus
            CHECK (OldStatus IN ('Pending', 'Succeeded', 'Failed', 'Cancelled', 'Refunded'));
    END;

    IF NOT EXISTS (
        SELECT 1
        FROM sys.check_constraints
        WHERE name = N'CK_PaymentStatusAuditLogs_NewStatus'
          AND parent_object_id = OBJECT_ID(N'dbo.PaymentStatusAuditLogs')
    )
    BEGIN
        ALTER TABLE dbo.PaymentStatusAuditLogs ADD CONSTRAINT CK_PaymentStatusAuditLogs_NewStatus
            CHECK (NewStatus IN ('Pending', 'Succeeded', 'Failed', 'Cancelled', 'Refunded'));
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
