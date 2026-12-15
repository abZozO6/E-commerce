-- Migration: 008_AddUsersDirectoryIndex.sql
-- Target:    EcommerceDb
-- Purpose:   Add a filtered covering index on dbo.Users to support paginated Admin
--            user directory queries (WHERE IsDeleted = 0 ORDER BY CreatedAt DESC, UserId DESC)
--            without key lookups or exposing PasswordHash.
--            Idempotent: safe to run repeatedly without altering existing data.

SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET XACT_ABORT ON;
GO

BEGIN TRY
    BEGIN TRANSACTION;

    IF OBJECT_ID(N'dbo.Users', N'U') IS NULL
    BEGIN
        THROW 50001,
            'Cannot apply Users directory index migration: dbo.Users does not exist.',
            1;
    END;

    IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_Users_NotDeleted_CreatedAt'
          AND object_id = OBJECT_ID(N'dbo.Users')
    )
    BEGIN
        CREATE NONCLUSTERED INDEX IX_Users_NotDeleted_CreatedAt
            ON dbo.Users (CreatedAt DESC, UserId DESC)
            INCLUDE (FullName, Email, Role, IsActive, LockoutEnd)
            WHERE IsDeleted = 0;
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
