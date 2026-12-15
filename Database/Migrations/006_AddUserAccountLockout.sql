
-- Migration: 006_AddUserAccountLockout.sql
-- Target:    EcommerceDb
-- Purpose:   Ensure dbo.Users has FailedLoginAttempts (INT NOT NULL DEFAULT 0)
--            and LockoutEnd (DATETIME2(7) NULL) for account lockout protection.
--            Replaces empty/conflicting 005_AddUserAccountLockout.sql.
--            Idempotent: safe to run on existing databases without altering existing data.

SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET XACT_ABORT ON;
GO

BEGIN TRY
    BEGIN TRANSACTION;

    -- Fail explicitly if the Users table does not exist.
    IF OBJECT_ID(N'dbo.Users', N'U') IS NULL
    BEGIN
        THROW 50001,
            'Cannot apply account lockout migration: dbo.Users does not exist.',
            1;
    END;

    -- Add FailedLoginAttempts if it does not exist.
    IF COL_LENGTH(N'dbo.Users', N'FailedLoginAttempts') IS NULL
    BEGIN
        ALTER TABLE dbo.Users
            ADD FailedLoginAttempts INT NOT NULL
                CONSTRAINT DF_Users_FailedLoginAttempts DEFAULT (0);
    END;

    -- Add LockoutEnd if it does not exist.
    IF COL_LENGTH(N'dbo.Users', N'LockoutEnd') IS NULL
    BEGIN
        ALTER TABLE dbo.Users
            ADD LockoutEnd DATETIME2(7) NULL;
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
