using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Enums;
using Ecommerce.Core.Exceptions;
using Ecommerce.Core.Interfaces;
using Ecommerce.Infrastructure_DAL_.Data;
using Microsoft.Data.SqlClient;

namespace Ecommerce.Infrastructure_DAL_.Repositories;

public class UserRepository : IUserRepository
{
    private readonly IDbConnectionFactory _connectionFactory;

    public UserRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory
            ?? throw new ArgumentNullException(nameof(connectionFactory));
    }

    public async Task<User?> GetByIdAsync(long userId, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT UserId, FullName, Email, PasswordHash, Role,
                   IsActive, IsDeleted, DeletedAt, CreatedAt,
                   FailedLoginAttempts, LockoutEnd
            FROM dbo.Users
            WHERE UserId = @UserId
              AND IsDeleted = 0;
            """;

        var user = await connection.QuerySingleOrDefaultAsync<User>(
            new CommandDefinition(sql, new { UserId = userId }, cancellationToken: cancellationToken));

        return NormalizeUtc(user);
    }

    public async Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT UserId, FullName, Email, PasswordHash, Role,
                   IsActive, IsDeleted, DeletedAt, CreatedAt,
                   FailedLoginAttempts, LockoutEnd
            FROM dbo.Users
            WHERE Email = @Email
              AND IsDeleted = 0;
            """;

        var user = await connection.QuerySingleOrDefaultAsync<User>(
            new CommandDefinition(sql, new { Email = email.Trim() }, cancellationToken: cancellationToken));

        return NormalizeUtc(user);
    }

    public async Task<IEnumerable<User>> GetAllAsync(
        bool includeDeleted = false,
        CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT UserId, FullName, Email, PasswordHash, Role,
                   IsActive, IsDeleted, DeletedAt, CreatedAt,
                   FailedLoginAttempts, LockoutEnd
            FROM dbo.Users
            WHERE (@IncludeDeleted = 1 OR IsDeleted = 0)
            ORDER BY CreatedAt DESC;
            """;

        var users = await connection.QueryAsync<User>(
            new CommandDefinition(sql, new { IncludeDeleted = includeDeleted }, cancellationToken: cancellationToken));

        return users.Select(user => NormalizeUtc(user)!);
    }

    public async Task<(IReadOnlyList<User> Items, int TotalCount)> GetPagedAsync(
        string? role = null,
        bool? isActive = null,
        string? searchTerm = null,
        int pageNumber = 1,
        int pageSize = 12,
        CancellationToken cancellationToken = default)
    {
        if (pageNumber < 1)
            throw new ArgumentOutOfRangeException(nameof(pageNumber), "Page number must be at least 1.");

        if (pageSize is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(pageSize), "Page size must be between 1 and 100.");

        string? normalizedRole = string.IsNullOrWhiteSpace(role) ? null : role.Trim();
        if (normalizedRole is not null &&
            !string.Equals(normalizedRole, "Admin", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(normalizedRole, "Customer", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The specified role filter is not supported.", nameof(role));
        }

        string? normalizedSearch = string.IsNullOrWhiteSpace(searchTerm) ? null : searchTerm.Trim();
        long offset = (long)(pageNumber - 1) * pageSize;

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string whereClause = """
            WHERE IsDeleted = 0
              AND (@Role IS NULL OR Role = @Role)
              AND (@IsActive IS NULL OR IsActive = @IsActive)
              AND (
                    @SearchTerm IS NULL
                    OR FullName LIKE @SearchPattern ESCAPE '\'
                    OR Email LIKE @SearchPattern ESCAPE '\'
                  )
            """;

        const string sql = $"""
            SELECT COUNT(*)
            FROM dbo.Users
            {whereClause};

            SELECT UserId, FullName, Email, Role,
                   IsActive, IsDeleted, CreatedAt, LockoutEnd
            FROM dbo.Users
            {whereClause}
            ORDER BY CreatedAt DESC, UserId DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            """;

        using var grid = await connection.QueryMultipleAsync(
            new CommandDefinition(
                sql,
                new
                {
                    Role = normalizedRole is null
                        ? null
                        : (string.Equals(normalizedRole, "Admin", StringComparison.OrdinalIgnoreCase) ? "Admin" : "Customer"),
                    IsActive = isActive,
                    SearchTerm = normalizedSearch,
                    SearchPattern = normalizedSearch is null ? null : $"%{EscapeLikePattern(normalizedSearch)}%",
                    Offset = offset,
                    PageSize = pageSize
                },
                cancellationToken: cancellationToken));

        int totalCount = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync<User>())
            .Select(user => NormalizeUtc(user)!)
            .ToList();

        return (items, totalCount);
    }

    public async Task<bool> EmailExistsAsync(
        string email,
        long? excludeUserId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);

        if (excludeUserId.HasValue && excludeUserId.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(excludeUserId));

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT CASE WHEN EXISTS
            (
                SELECT 1
                FROM dbo.Users
                WHERE Email = @Email
                  AND IsDeleted = 0
                  AND (@ExcludeId IS NULL OR UserId <> @ExcludeId)
            )
            THEN 1 ELSE 0 END;
            """;

        return await connection.ExecuteScalarAsync<bool>(
            new CommandDefinition(
                sql,
                new { Email = email.Trim(), ExcludeId = excludeUserId },
                cancellationToken: cancellationToken));
    }

    public async Task<long> CreateAsync(User user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);

        ArgumentException.ThrowIfNullOrWhiteSpace(user.FullName);
        ArgumentException.ThrowIfNullOrWhiteSpace(user.Email);
        ArgumentException.ThrowIfNullOrWhiteSpace(user.PasswordHash);
        ArgumentException.ThrowIfNullOrWhiteSpace(user.Role);

        var fullName = user.FullName.Trim();
        var email = user.Email.Trim();

        if (fullName.Length > 150)
            throw new ArgumentException("Full name cannot exceed 150 characters.", nameof(user));

        if (email.Length > 256)
            throw new ArgumentException("Email cannot exceed 256 characters.", nameof(user));

        if (user.PasswordHash.Length > 500)
            throw new ArgumentException("Password hash cannot exceed 500 characters.", nameof(user));

        var normalizedRole = user.Role.Trim();
        if (!string.Equals(normalizedRole, "Customer", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(normalizedRole, "Admin", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The specified role is not supported.", nameof(user));
        }
        normalizedRole = string.Equals(normalizedRole, "Admin", StringComparison.OrdinalIgnoreCase) ? "Admin" : "Customer";

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            INSERT INTO dbo.Users
                (FullName, Email, PasswordHash, Role, IsActive)
            VALUES
                (@FullName, @Email, @PasswordHash, @Role, @IsActive);

            SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
            """;

        try
        {
            return await connection.ExecuteScalarAsync<long>(
                new CommandDefinition(
                    sql,
                    new
                    {
                        FullName = fullName,
                        Email = email,
                        user.PasswordHash,
                        Role = normalizedRole,
                        user.IsActive
                    },
                    cancellationToken: cancellationToken));
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new ConflictException("An account with this email already exists.");
        }
    }

    public async Task<bool> UpdateProfileAsync(User user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(user.UserId);
        ArgumentException.ThrowIfNullOrWhiteSpace(user.FullName);
        ArgumentException.ThrowIfNullOrWhiteSpace(user.Email);

        var fullName = user.FullName.Trim();
        var email = user.Email.Trim();

        if (fullName.Length > 150)
            throw new ArgumentException("Full name cannot exceed 150 characters.", nameof(user));

        if (email.Length > 256)
            throw new ArgumentException("Email cannot exceed 256 characters.", nameof(user));

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            UPDATE dbo.Users
            SET FullName = @FullName,
                Email = @Email
            WHERE UserId = @UserId
              AND IsDeleted = 0
              AND IsActive = 1;
            """;

        try
        {
            int rowsAffected = await connection.ExecuteAsync(
                new CommandDefinition(
                    sql,
                    new { user.UserId, FullName = fullName, Email = email },
                    cancellationToken: cancellationToken));

            return rowsAffected > 0;
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new ConflictException("An account with this email already exists.");
        }
    }

    public async Task<bool> UpdateRoleAsync(
        long userId,
        string newRole,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(newRole);

        var allowedRoles = new[] { "Customer", "Admin" };

        if (!allowedRoles.Contains(newRole, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("The specified role is not supported.", nameof(newRole));

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            UPDATE dbo.Users
            SET Role = @Role
            WHERE UserId = @UserId
              AND IsDeleted = 0;
            """;

        int rowsAffected = await connection.ExecuteAsync(
            new CommandDefinition(
                sql,
                new
                {
                    UserId = userId,
                    Role = allowedRoles.First(role => string.Equals(role, newRole, StringComparison.OrdinalIgnoreCase))
                },
                cancellationToken: cancellationToken));

        return rowsAffected > 0;
    }

    public Task<UserAdminUpdateResult> SetActiveStatusForAdminAsync(
        long userId,
        bool isActive,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);

        return ExecuteGuardedAdminUpdateAsync(
            userId,
            wouldRemoveActiveAdmin: target =>
                !isActive &&
                target.IsActive &&
                string.Equals(target.Role, "Admin", StringComparison.OrdinalIgnoreCase),
            updateSql: """
                UPDATE dbo.Users
                SET IsActive = @IsActive
                WHERE UserId = @UserId
                  AND IsDeleted = 0;
                """,
            updateParams: new { UserId = userId, IsActive = isActive },
            cancellationToken: cancellationToken);
    }

    public Task<UserAdminUpdateResult> UpdateRoleForAdminAsync(
        long userId,
        string newRole,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(newRole);

        var canonicalRole = ResolveCanonicalRole(newRole);

        return ExecuteGuardedAdminUpdateAsync(
            userId,
            wouldRemoveActiveAdmin: target =>
                target.IsActive &&
                string.Equals(target.Role, "Admin", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(canonicalRole, "Admin", StringComparison.Ordinal),
            updateSql: """
                UPDATE dbo.Users
                SET Role = @Role
                WHERE UserId = @UserId
                  AND IsDeleted = 0;
                """,
            updateParams: new { UserId = userId, Role = canonicalRole },
            cancellationToken: cancellationToken);
    }

    public async Task<bool> UpdatePasswordAsync(
        long userId,
        string newPasswordHash,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(newPasswordHash);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            UPDATE dbo.Users
            SET PasswordHash = @PasswordHash
            WHERE UserId = @UserId
              AND IsDeleted = 0
              AND IsActive = 1;
            """;

        int rowsAffected = await connection.ExecuteAsync(
            new CommandDefinition(
                sql,
                new { UserId = userId, PasswordHash = newPasswordHash },
                cancellationToken: cancellationToken));

        return rowsAffected > 0;
    }

    public async Task<bool> SoftDeleteAsync(long userId, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);

        using var connection = _connectionFactory.CreateConnection();

        return await DbTransactionHelper.ExecuteAsync(
            connection,
            async (conn, transaction, ct) =>
            {
                const string softDeleteSql = """
                    UPDATE dbo.Users
                    SET IsDeleted = 1,
                        IsActive = 0,
                        DeletedAt = SYSUTCDATETIME()
                    WHERE UserId = @UserId
                      AND IsDeleted = 0;
                    """;

                int rowsAffected = await conn.ExecuteAsync(
                    new CommandDefinition(softDeleteSql, new { UserId = userId }, transaction: transaction, cancellationToken: ct));

                if (rowsAffected == 0)
                    return false;

                const string cleanupSql = """
                    DELETE FROM dbo.CartItems
                    WHERE CartId IN (
                        SELECT CartId
                        FROM dbo.Carts
                        WHERE UserId = @UserId
                    );

                    DELETE FROM dbo.Carts
                    WHERE UserId = @UserId;

                    DELETE FROM dbo.Addresses
                    WHERE UserId = @UserId;
                    """;

                await conn.ExecuteAsync(
                    new CommandDefinition(cleanupSql, new { UserId = userId }, transaction: transaction, cancellationToken: ct));

                return true;
            },
            cancellationToken);
    }

    public async Task<bool> RecordFailedLoginAttemptAsync(
        long userId,
        int maxAttempts,
        int lockoutMinutes,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxAttempts);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(lockoutMinutes);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            DECLARE @NowUtc DATETIME2(7) = SYSUTCDATETIME();

            UPDATE u
            SET
                FailedLoginAttempts = nextState.Attempts,
                LockoutEnd = CASE
                    WHEN nextState.Attempts >= @MaxAttempts
                        THEN DATEADD(MINUTE, @LockoutMinutes, @NowUtc)
                    ELSE NULL
                END
            FROM dbo.Users AS u WITH (UPDLOCK, ROWLOCK)
            CROSS APPLY
            (
                SELECT
                    CASE
                        WHEN u.LockoutEnd IS NOT NULL
                             AND u.LockoutEnd <= @NowUtc
                            THEN 1
                        ELSE u.FailedLoginAttempts + 1
                    END AS Attempts
            ) AS nextState
            WHERE u.UserId = @UserId
              AND u.IsActive = 1
              AND u.IsDeleted = 0
              AND (
                    u.LockoutEnd IS NULL
                    OR u.LockoutEnd <= @NowUtc
              );
            """;

        var affectedRows = await connection.ExecuteAsync(
            new CommandDefinition(
                sql,
                new { UserId = userId, MaxAttempts = maxAttempts, LockoutMinutes = lockoutMinutes },
                cancellationToken: cancellationToken));

        return affectedRows > 0;
    }

    public async Task<bool> ResetLoginAttemptsAsync(long userId, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            DECLARE @NowUtc DATETIME2(7) = SYSUTCDATETIME();

            UPDATE dbo.Users WITH (UPDLOCK, ROWLOCK)
            SET
                FailedLoginAttempts = 0,
                LockoutEnd = NULL
            WHERE UserId = @UserId
              AND IsDeleted = 0
              AND IsActive = 1
              AND (
                    LockoutEnd IS NULL
                    OR LockoutEnd <= @NowUtc
              );
            """;

        var affectedRows = await connection.ExecuteAsync(
            new CommandDefinition(sql, new { UserId = userId }, cancellationToken: cancellationToken));

        return affectedRows > 0;
    }

    private static User? NormalizeUtc(User? user)
    {
        if (user is null)
            return null;

        if (user.LockoutEnd.HasValue)
            user.LockoutEnd = DateTime.SpecifyKind(user.LockoutEnd.Value, DateTimeKind.Utc);

        if (user.DeletedAt.HasValue)
            user.DeletedAt = DateTime.SpecifyKind(user.DeletedAt.Value, DateTimeKind.Utc);

        user.CreatedAt = DateTime.SpecifyKind(user.CreatedAt, DateTimeKind.Utc);

        return user;
    }

    private async Task<UserAdminUpdateResult> ExecuteGuardedAdminUpdateAsync(
        long userId,
        Func<(string Role, bool IsActive), bool> wouldRemoveActiveAdmin,
        string updateSql,
        object updateParams,
        CancellationToken cancellationToken)
    {
        using var connection = _connectionFactory.CreateConnection();

        return await DbTransactionHelper.ExecuteAsync(
            connection,
            IsolationLevel.ReadCommitted,
            async (conn, transaction, ct) =>
            {
                const string appLockSql = """
                    DECLARE @lockResult INT;
                    EXEC @lockResult = sp_getapplock
                        @Resource = N'AdminLastActiveGuard',
                        @LockMode = N'Exclusive',
                        @LockOwner = N'Transaction',
                        @LockTimeout = 10000;
                    IF @lockResult < 0
                        THROW 50001, 'Failed to acquire admin update lock.', 1;
                    """;

                await conn.ExecuteAsync(
                    new CommandDefinition(appLockSql, transaction: transaction, cancellationToken: ct));

                const string selectTargetSql = """
                    SELECT Role, IsActive
                    FROM dbo.Users WITH (UPDLOCK, HOLDLOCK)
                    WHERE UserId = @UserId
                      AND IsDeleted = 0;
                    """;

                var target = await conn.QuerySingleOrDefaultAsync<(string Role, bool IsActive)?>(
                    new CommandDefinition(selectTargetSql, new { UserId = userId }, transaction: transaction, cancellationToken: ct));

                if (target is null)
                    return UserAdminUpdateResult.NotFound;

                if (wouldRemoveActiveAdmin(target.Value))
                {
                    const string otherActiveAdminsSql = """
                        SELECT COUNT(*)
                        FROM dbo.Users WITH (UPDLOCK, HOLDLOCK)
                        WHERE Role = 'Admin'
                          AND IsActive = 1
                          AND IsDeleted = 0
                          AND UserId <> @UserId;
                        """;

                    int otherActiveAdmins = await conn.ExecuteScalarAsync<int>(
                        new CommandDefinition(otherActiveAdminsSql, new { UserId = userId }, transaction: transaction, cancellationToken: ct));

                    if (otherActiveAdmins == 0)
                        return UserAdminUpdateResult.LastAdminProtected;
                }

                int updated = await conn.ExecuteAsync(
                    new CommandDefinition(updateSql, updateParams, transaction: transaction, cancellationToken: ct));

                return updated > 0
                    ? UserAdminUpdateResult.Success
                    : UserAdminUpdateResult.NotFound;
            },
            cancellationToken);
    }

    private static string ResolveCanonicalRole(string newRole)
    {
        var trimmed = newRole.Trim();
        if (string.Equals(trimmed, "Admin", StringComparison.OrdinalIgnoreCase))
            return "Admin";
        if (string.Equals(trimmed, "Customer", StringComparison.OrdinalIgnoreCase))
            return "Customer";

        throw new ArgumentException("The specified role is not supported.", nameof(newRole));
    }

    private static string EscapeLikePattern(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal)
            .Replace("[", "\\[", StringComparison.Ordinal);
}
