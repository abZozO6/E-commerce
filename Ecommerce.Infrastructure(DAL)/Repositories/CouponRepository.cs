using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Exceptions;
using Ecommerce.Core.Interfaces;
using Ecommerce.Infrastructure_DAL_.Data;
using Microsoft.Data.SqlClient;

namespace Ecommerce.Infrastructure_DAL_.Repositories;

public class CouponRepository : ICouponRepository
{
    private readonly IDbConnectionFactory _connectionFactory;

    public CouponRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<Coupon?> GetByIdAsync(long couponId, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT CouponId, Code, DiscountType, DiscountValue, MinOrderAmount,
                   MaxDiscountAmount, StartsAt, ExpiresAt, UsageLimit, IsActive
            FROM dbo.Coupons
            WHERE CouponId = @CouponId;
            """;

        var coupon = await connection.QuerySingleOrDefaultAsync<Coupon>(
            new CommandDefinition(sql, new { CouponId = couponId }, cancellationToken: cancellationToken));

        return NormalizeUtc(coupon);
    }

    public async Task<Coupon?> GetByCodeAsync(string code, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT CouponId, Code, DiscountType, DiscountValue, MinOrderAmount,
                   MaxDiscountAmount, StartsAt, ExpiresAt, UsageLimit, IsActive
            FROM dbo.Coupons
            WHERE Code = @Code;
            """;

        var coupon = await connection.QuerySingleOrDefaultAsync<Coupon>(
            new CommandDefinition(sql, new { Code = code.Trim() }, cancellationToken: cancellationToken));

        return NormalizeUtc(coupon);
    }

    public async Task<IEnumerable<Coupon>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT CouponId, Code, DiscountType, DiscountValue, MinOrderAmount,
                   MaxDiscountAmount, StartsAt, ExpiresAt, UsageLimit, IsActive
            FROM dbo.Coupons
            ORDER BY CouponId DESC;
            """;

        var coupons = await connection.QueryAsync<Coupon>(
            new CommandDefinition(sql, cancellationToken: cancellationToken));

        return coupons.Select(coupon => NormalizeUtc(coupon)!);
    }

    public async Task<int> GetUsageCountAsync(long couponId, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT COUNT(1)
            FROM dbo.Orders
            WHERE CouponId = @CouponId
              AND Status <> 'Cancelled';
            """;

        return await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(sql, new { CouponId = couponId }, cancellationToken: cancellationToken));
    }

    public async Task<bool> ExistsByCodeAsync(
        string code,
        long? excludeCouponId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT CAST(
                CASE WHEN EXISTS (
                    SELECT 1
                    FROM dbo.Coupons
                    WHERE Code = @Code
                      AND (@ExcludeCouponId IS NULL
                           OR CouponId <> @ExcludeCouponId)
                )
                THEN 1 ELSE 0 END
            AS BIT);
            """;

        return await connection.ExecuteScalarAsync<bool>(
            new CommandDefinition(sql, new { Code = code.Trim(), ExcludeCouponId = excludeCouponId }, cancellationToken: cancellationToken));
    }

    public async Task<long> CreateAsync(Coupon coupon, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(coupon);
        ArgumentException.ThrowIfNullOrWhiteSpace(coupon.Code);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            INSERT INTO dbo.Coupons (
                Code, DiscountType, DiscountValue, MinOrderAmount,
                MaxDiscountAmount, StartsAt, ExpiresAt, UsageLimit, IsActive
            )
            VALUES (
                @Code, @DiscountType, @DiscountValue, @MinOrderAmount,
                @MaxDiscountAmount, @StartsAt, @ExpiresAt, @UsageLimit, @IsActive
            );

            SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
            """;

        coupon.Code = coupon.Code.Trim();
        EnsureUtc(coupon);

        try
        {
            return await connection.ExecuteScalarAsync<long>(
                new CommandDefinition(sql, coupon, cancellationToken: cancellationToken));
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new ConflictException("A coupon with this code already exists.");
        }
    }

    public async Task<bool> UpdateAsync(Coupon coupon, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(coupon);
        ArgumentException.ThrowIfNullOrWhiteSpace(coupon.Code);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            UPDATE dbo.Coupons
            SET Code = @Code,
                DiscountType = @DiscountType,
                DiscountValue = @DiscountValue,
                MinOrderAmount = @MinOrderAmount,
                MaxDiscountAmount = @MaxDiscountAmount,
                StartsAt = @StartsAt,
                ExpiresAt = @ExpiresAt,
                UsageLimit = @UsageLimit,
                IsActive = @IsActive
            WHERE CouponId = @CouponId;
            """;

        coupon.Code = coupon.Code.Trim();
        EnsureUtc(coupon);

        try
        {
            var rowsAffected = await connection.ExecuteAsync(
                new CommandDefinition(sql, coupon, cancellationToken: cancellationToken));

            return rowsAffected > 0;
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new ConflictException("A coupon with this code already exists.");
        }
    }

    public async Task<bool> DeleteAsync(long couponId, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            DELETE FROM dbo.Coupons
            WHERE CouponId = @CouponId
            AND NOT EXISTS (
                SELECT 1
                FROM dbo.Orders
                WHERE CouponId = @CouponId
            );
            """;

        var rowsAffected = await connection.ExecuteAsync(
            new CommandDefinition(sql, new { CouponId = couponId }, cancellationToken: cancellationToken));

        return rowsAffected > 0;
    }

    private static Coupon? NormalizeUtc(Coupon? coupon)
    {
        if (coupon is null)
            return null;

        coupon.StartsAt = DateTime.SpecifyKind(
            coupon.StartsAt,
            DateTimeKind.Utc);

        coupon.ExpiresAt = DateTime.SpecifyKind(
            coupon.ExpiresAt,
            DateTimeKind.Utc);

        return coupon;
    }

    private static void EnsureUtc(Coupon coupon)
    {
        if (coupon.StartsAt.Kind != DateTimeKind.Utc ||
            coupon.ExpiresAt.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "Coupon dates must be provided in UTC.");
        }
    }
}
