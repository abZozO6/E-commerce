using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Exceptions;
using Ecommerce.Core.Interfaces;
using Ecommerce.Infrastructure_DAL_.Data;
using Microsoft.Data.SqlClient;

namespace Ecommerce.Infrastructure_DAL_.Repositories;

public class BrandRepository : IBrandRepository
{
    private readonly IDbConnectionFactory _connectionFactory;

    public BrandRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<IEnumerable<Brand>> GetAllActiveAsync(CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT BrandId, Name, Slug, LogoUrl, IsActive, IsDeleted
            FROM dbo.Brands
            WHERE IsActive = 1
              AND IsDeleted = 0
            ORDER BY Name ASC;
            """;

        return await connection.QueryAsync<Brand>(new CommandDefinition(sql, cancellationToken: cancellationToken));
    }

    public async Task<IEnumerable<Brand>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT BrandId, Name, Slug, LogoUrl, IsActive, IsDeleted
            FROM dbo.Brands
            WHERE IsDeleted = 0
            ORDER BY Name ASC;
            """;

        return await connection.QueryAsync<Brand>(new CommandDefinition(sql, cancellationToken: cancellationToken));
    }

    public async Task<Brand?> GetByIdAsync(long brandId, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT BrandId, Name, Slug, LogoUrl, IsActive, IsDeleted
            FROM dbo.Brands
            WHERE BrandId = @BrandId
              AND IsDeleted = 0;
            """;

        return await connection.QuerySingleOrDefaultAsync<Brand>(
            new CommandDefinition(sql, new { BrandId = brandId }, cancellationToken: cancellationToken));
    }

    public async Task<Brand?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT BrandId, Name, Slug, LogoUrl, IsActive, IsDeleted
            FROM dbo.Brands
            WHERE Slug = @Slug
              AND IsActive = 1
              AND IsDeleted = 0;
            """;

        return await connection.QuerySingleOrDefaultAsync<Brand>(
            new CommandDefinition(sql, new { Slug = slug }, cancellationToken: cancellationToken));
    }

    public async Task<bool> ExistsByNameOrSlugAsync(
        string name,
        string slug,
        long? excludeBrandId = null,
        CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT CASE WHEN EXISTS
            (
                SELECT 1
                FROM dbo.Brands
                WHERE (Name = @Name OR Slug = @Slug)
                  AND IsDeleted = 0
                  AND (@ExcludeId IS NULL OR BrandId <> @ExcludeId)
            )
            THEN 1 ELSE 0 END;
            """;

        return await connection.ExecuteScalarAsync<bool>(
            new CommandDefinition(sql, new { Name = name, Slug = slug, ExcludeId = excludeBrandId }, cancellationToken: cancellationToken));
    }

    public async Task<long> CreateAsync(Brand brand, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(brand);
        NormalizeAndValidate(brand);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            INSERT INTO dbo.Brands
                (Name, Slug, LogoUrl, IsActive)
            VALUES
                (@Name, @Slug, @LogoUrl, @IsActive);

            SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
            """;

        try
        {
            return await connection.ExecuteScalarAsync<long>(
                new CommandDefinition(sql, brand, cancellationToken: cancellationToken));
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new ConflictException("A brand with the same name or slug already exists.");
        }
    }

    public async Task<bool> UpdateAsync(Brand brand, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(brand);
        NormalizeAndValidate(brand);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            UPDATE dbo.Brands
            SET Name = @Name,
                Slug = @Slug,
                LogoUrl = @LogoUrl,
                IsActive = @IsActive
            WHERE BrandId = @BrandId
              AND IsDeleted = 0;
            """;

        try
        {
            int rowsAffected = await connection.ExecuteAsync(
                new CommandDefinition(sql, brand, cancellationToken: cancellationToken));

            return rowsAffected > 0;
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new ConflictException("A brand with the same name or slug already exists.");
        }
    }

    private static void NormalizeAndValidate(Brand brand)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brand.Name);
        ArgumentException.ThrowIfNullOrWhiteSpace(brand.Slug);

        brand.Name = brand.Name.Trim();
        brand.Slug = brand.Slug.Trim();
        brand.LogoUrl = string.IsNullOrWhiteSpace(brand.LogoUrl) ? null : brand.LogoUrl.Trim();

        if (brand.Name.Length > 100)
            throw new ArgumentException("Brand name cannot exceed 100 characters.", nameof(brand));

        if (brand.Slug.Length > 120)
            throw new ArgumentException("Brand slug cannot exceed 120 characters.", nameof(brand));

        if (brand.LogoUrl?.Length > 1000)
            throw new ArgumentException("Logo URL cannot exceed 1000 characters.", nameof(brand));
    }

    public async Task<bool> DeleteAsync(long brandId, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            UPDATE dbo.Brands
            SET IsDeleted = 1,
                IsActive = 0
            WHERE BrandId = @BrandId
              AND IsDeleted = 0;
            """;

        int rowsAffected = await connection.ExecuteAsync(
            new CommandDefinition(sql, new { BrandId = brandId }, cancellationToken: cancellationToken));

        return rowsAffected > 0;
    }
}
