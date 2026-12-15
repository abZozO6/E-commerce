using System.Data;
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

    public async Task<User?> GetByIdAsync(long userId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);

        using var connection = _connectionFactory.CreateConnection();

        const string sql = @"
            SELECT UserId, FullName, Email, PasswordHash, Role,
                   IsActive, IsDeleted, DeletedAt, CreatedAt,
                   FailedLoginAttempts, LockoutEnd
            FROM dbo.Users
            WHERE UserId = @UserId
              AND IsDeleted = 0;";

        var user = await connection.QuerySingleOrDefaultAsync<User>(
            sql,
            new { UserId = userId });

        return NormalizeUtc(user);
    }

    public async Task<User?> GetByEmailAsync(string email)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);

        using var connection = _connectionFactory.CreateConnection();

        const string sql = @"
            SELECT UserId, FullName, Email, PasswordHash, Role,
                   IsActive, IsDeleted, DeletedAt, CreatedAt,
                   FailedLoginAttempts, LockoutEnd
            FROM dbo.Users
            WHERE Email = @Email
              AND IsDeleted = 0;";

        var user = await connection.QuerySingleOrDefaultAsync<User>(
            sql,
            new { Email = email.Trim() });

        return NormalizeUtc(user);
    }

    public async Task<IEnumerable<User>> GetAllAsync( bool includeDeleted = false)
    {
        using var connection = _connectionFactory.CreateConnection();

        const string sql = @"
            SELECT UserId, FullName, Email, PasswordHash, Role,
                   IsActive, IsDeleted, DeletedAt, CreatedAt,
                   FailedLoginAttempts, LockoutEnd
            FROM dbo.Users
            WHERE (@IncludeDeleted = 1 OR IsDeleted = 0)
            ORDER BY CreatedAt DESC;";

        var users = await connection.QueryAsync<User>(
            sql,
            new { IncludeDeleted = includeDeleted });

        return users.Select(user => NormalizeUtc(user)!);
    }

    public async Task<(IReadOnlyList<User> Items, int TotalCount)> GetPagedAsync(
        string? role = null,
        bool? isActive = null,
        string? searchTerm = null,
        int pageNumber = 1,
        int pageSize = 12)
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
                   IsActive, IsDeleted, DeletedAt, CreatedAt, LockoutEnd
            FROM dbo.Users
            {whereClause}
            ORDER BY CreatedAt DESC, UserId DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            """;

        using var grid = await connection.QueryMultipleAsync(sql, new
        {
            Role = normalizedRole is null
                ? null
                : (string.Equals(normalizedRole, "Admin", StringComparison.OrdinalIgnoreCase) ? "Admin" : "Customer"),
            IsActive = isActive,
            SearchTerm = normalizedSearch,
            SearchPattern = normalizedSearch is null ? null : $"%{EscapeLikePattern(normalizedSearch)}%",
            Offset = offset,
            PageSize = pageSize
        });

        int totalCount = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync<User>())
            .Select(user => NormalizeUtc(user)!)
            .ToList();

        return (items, totalCount);
    }

    /// <summary>
    /// Checks whether an active, non-deleted account uses the specified email.
    /// An optional user identifier can be excluded during profile updates.
    /// </summary>
    public async Task<bool> EmailExistsAsync(string email,long? excludeUserId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);

        if (excludeUserId.HasValue && excludeUserId.Value <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(excludeUserId));
        }

        using var connection = _connectionFactory.CreateConnection();

        const string sql = @"
            SELECT CASE WHEN EXISTS
            (
                SELECT 1
                FROM dbo.Users
                WHERE Email = @Email
                  AND IsDeleted = 0
                  AND (@ExcludeId IS NULL OR UserId <> @ExcludeId)
            )
            THEN 1 ELSE 0 END;";

        return await connection.ExecuteScalarAsync<bool>(
            sql,
            new
            {
                Email = email.Trim(),
                ExcludeId = excludeUserId
            });
    }

    /// <summary>
    /// Creates a user and returns the generated identifier.
    /// The password must already be securely hashed.
    /// </summary>
    public async Task<long> CreateAsync(User user)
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

        const string sql = @"
            INSERT INTO dbo.Users
                (FullName, Email, PasswordHash, Role, IsActive)
            VALUES
                (@FullName, @Email, @PasswordHash, @Role, @IsActive);

            SELECT CAST(SCOPE_IDENTITY() AS BIGINT);";

        try
        {
            return await connection.ExecuteScalarAsync<long>(
                sql,
                new
                {
                    FullName = fullName,
                    Email = email,
                    user.PasswordHash,
                    Role = normalizedRole,
                    user.IsActive
                });
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new ConflictException("An account with this email already exists.");
        }
    }

    /// <summary>
    /// Updates the basic profile information of a non-deleted user.
    /// This method cannot change the user's role, password, or account status.
    /// </summary>
    public async Task<bool> UpdateProfileAsync(User user)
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

        const string sql = @"
            UPDATE dbo.Users
            SET FullName = @FullName,
                Email = @Email
            WHERE UserId = @UserId
              AND IsDeleted = 0
              AND IsActive = 1;";

        try
        {
            int rowsAffected = await connection.ExecuteAsync(
                sql,
                new
                {
                    user.UserId,
                    FullName = fullName,
                    Email = email
                });

            return rowsAffected > 0;
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new ConflictException("An account with this email already exists.");
        }
    }

    /// <summary>
    /// Updates the role of a non-deleted user.
    /// The caller must verify administrator authorization.
    /// </summary>
    public async Task<bool> UpdateRoleAsync(long userId, string newRole)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(newRole);

        var allowedRoles = new[] { "Customer", "Admin" };

        if (!allowedRoles.Contains(newRole, StringComparer.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "The specified role is not supported.",
                nameof(newRole));
        }

        using var connection = _connectionFactory.CreateConnection();

        const string sql = @"
        UPDATE dbo.Users
        SET Role = @Role
        WHERE UserId = @UserId
          AND IsDeleted = 0;";

        int rowsAffected = await connection.ExecuteAsync(sql, new
        {
            UserId = userId,
            Role = allowedRoles.First(
                role => string.Equals(
                    role,
                    newRole,
                    StringComparison.OrdinalIgnoreCase))
        });

        return rowsAffected > 0;
    }

    public Task<UserAdminUpdateResult> SetActiveStatusForAdminAsync(long userId, bool isActive)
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
            updateParams: new { UserId = userId, IsActive = isActive });
    }

    public Task<UserAdminUpdateResult> UpdateRoleForAdminAsync(long userId, string newRole)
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
            updateParams: new { UserId = userId, Role = canonicalRole });
    }

    /// <summary>
    /// Updates the password hash of a non-deleted, active user.
    /// The supplied password value must already be securely hashed.
    /// </summary>
    public async Task<bool> UpdatePasswordAsync(long userId,string newPasswordHash)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(newPasswordHash);

        using var connection = _connectionFactory.CreateConnection();

        const string sql = @"
            UPDATE dbo.Users
            SET PasswordHash = @PasswordHash
            WHERE UserId = @UserId
              AND IsDeleted = 0
              AND IsActive = 1;";

        int rowsAffected = await connection.ExecuteAsync(
            sql,
            new
            {
                UserId = userId,
                PasswordHash = newPasswordHash
            });

        return rowsAffected > 0;
    }

    /// <summary>
    /// Soft-deletes a user and removes their cart and saved addresses.
    /// All changes are committed together or rolled back on failure.
    /// Historical orders and reviews are preserved.
    /// </summary>
    public async Task<bool> SoftDeleteAsync(long userId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);

        using var connection = _connectionFactory.CreateConnection();
        connection.Open();

        using var transaction = connection.BeginTransaction();

        try
        {
            const string softDeleteSql = @"
                UPDATE dbo.Users
                SET IsDeleted = 1,
                    DeletedAt = SYSUTCDATETIME()
                WHERE UserId = @UserId
                  AND IsDeleted = 0;";

            int rowsAffected = await connection.ExecuteAsync(
                softDeleteSql,
                new { UserId = userId },
                transaction);

            if (rowsAffected == 0)
            {
                transaction.Rollback();
                return false;
            }

            const string cleanupSql = @"
                DELETE FROM dbo.Carts
                WHERE UserId = @UserId;

                DELETE FROM dbo.Addresses
                WHERE UserId = @UserId;";

            await connection.ExecuteAsync(
                cleanupSql,
                new { UserId = userId },
                transaction);

            transaction.Commit();

            return true;
        }
        catch
        {
            transaction.Rollback();
            throw;
        }
    }


    public async Task<bool> RecordFailedLoginAttemptAsync(
    long userId,
    int maxAttempts,
    int lockoutMinutes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxAttempts);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(lockoutMinutes);

        using var connection = _connectionFactory.CreateConnection();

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

        var affectedRows = await connection.ExecuteAsync(sql, new
        {
            UserId = userId,
            MaxAttempts = maxAttempts,
            LockoutMinutes = lockoutMinutes
        });

        return affectedRows > 0;
    }

    public async Task<bool> ResetLoginAttemptsAsync(long userId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);

        using var connection = _connectionFactory.CreateConnection();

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

        var affectedRows = await connection.ExecuteAsync(sql, new
        {
            UserId = userId
        });

        return affectedRows > 0;
    }

    private static User? NormalizeUtc(User? user)
    {
        if (user is null)
            return null;

        if (user.LockoutEnd.HasValue)
        {
            user.LockoutEnd = DateTime.SpecifyKind(
                user.LockoutEnd.Value,
                DateTimeKind.Utc);
        }

        if (user.DeletedAt.HasValue)
        {
            user.DeletedAt = DateTime.SpecifyKind(
                user.DeletedAt.Value,
                DateTimeKind.Utc);
        }

        user.CreatedAt = DateTime.SpecifyKind(
            user.CreatedAt,
            DateTimeKind.Utc);

        return user;
    }

    private async Task<UserAdminUpdateResult> ExecuteGuardedAdminUpdateAsync(
        long userId,
        Func<(string Role, bool IsActive), bool> wouldRemoveActiveAdmin,
        string updateSql,
        object updateParams)
    {
        using var connection = _connectionFactory.CreateConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync();
        }

        using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable);

        try
        {
            const string selectTargetSql = """
                SELECT Role, IsActive
                FROM dbo.Users WITH (UPDLOCK, HOLDLOCK)
                WHERE UserId = @UserId
                  AND IsDeleted = 0;
                """;

            var target = await connection.QuerySingleOrDefaultAsync<(string Role, bool IsActive)?>(
                selectTargetSql,
                new { UserId = userId },
                transaction);

            if (target is null)
            {
                await transaction.RollbackAsync();
                return UserAdminUpdateResult.NotFound;
            }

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

                int otherActiveAdmins = await connection.ExecuteScalarAsync<int>(
                    otherActiveAdminsSql,
                    new { UserId = userId },
                    transaction);

                if (otherActiveAdmins == 0)
                {
                    await transaction.RollbackAsync();
                    return UserAdminUpdateResult.LastAdminProtected;
                }
            }

            int updated = await connection.ExecuteAsync(updateSql, updateParams, transaction);
            await transaction.CommitAsync();

            return updated > 0
                ? UserAdminUpdateResult.Success
                : UserAdminUpdateResult.NotFound;
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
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
