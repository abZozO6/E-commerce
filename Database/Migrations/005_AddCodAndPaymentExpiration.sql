-- Migration: 005_AddCodAndPaymentExpiration.sql
-- Target:    EcommerceDb
-- Purpose:   Add PaymentMethod to dbo.Orders (supporting Card, Wallet, BankTransfer, CashOnDelivery)
--            and add per-attempt ExpiresAt + filtered index to dbo.Payments.

SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET XACT_ABORT ON;
GO

BEGIN TRANSACTION;

-- ============================================================
-- 1. Add PaymentMethod to dbo.Orders
-- ============================================================
IF NOT EXISTS (
    SELECT 1
    FROM INFORMATION_SCHEMA.COLUMNS
    WHERE TABLE_SCHEMA = 'dbo'
      AND TABLE_NAME = 'Orders'
      AND COLUMN_NAME = 'PaymentMethod'
)
BEGIN
    ALTER TABLE dbo.Orders
        ADD PaymentMethod NVARCHAR(30) NOT NULL
            CONSTRAINT DF_Orders_PaymentMethod DEFAULT 'Card';

    PRINT 'Added PaymentMethod column to dbo.Orders with default Card.';
END;

EXEC sp_executesql N'
IF NOT EXISTS (
    SELECT 1
    FROM sys.check_constraints
    WHERE name = ''CK_Orders_PaymentMethod''
      AND parent_object_id = OBJECT_ID(N''dbo.Orders'')
)
BEGIN
    ALTER TABLE dbo.Orders
        ADD CONSTRAINT CK_Orders_PaymentMethod
        CHECK (PaymentMethod IN (''Card'', ''Wallet'', ''BankTransfer'', ''CashOnDelivery''));
    PRINT ''Added CK_Orders_PaymentMethod constraint.'';
END;';

-- ============================================================
-- 2. Add ExpiresAt to dbo.Payments
-- ============================================================
IF NOT EXISTS (
    SELECT 1
    FROM INFORMATION_SCHEMA.COLUMNS
    WHERE TABLE_SCHEMA = 'dbo'
      AND TABLE_NAME = 'Payments'
      AND COLUMN_NAME = 'ExpiresAt'
)
BEGIN
    ALTER TABLE dbo.Payments
        ADD ExpiresAt DATETIME2(7) NULL;

    PRINT 'Added ExpiresAt column to dbo.Payments.';
END;

EXEC sp_executesql N'
IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = ''IX_Payments_Pending_ExpiresAt''
      AND object_id = OBJECT_ID(N''dbo.Payments'')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_Payments_Pending_ExpiresAt
        ON dbo.Payments (ExpiresAt, PaymentId)
        WHERE Status = ''Pending'' AND ExpiresAt IS NOT NULL;
    PRINT ''Created IX_Payments_Pending_ExpiresAt filtered index.'';
END;';

COMMIT TRANSACTION;
GO
