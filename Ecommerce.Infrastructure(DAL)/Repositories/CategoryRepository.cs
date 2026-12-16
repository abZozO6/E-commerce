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

public class CategoryRepository : ICategoryRepository
{
    private readonly IDbConnectionFactory _connectionFactory;

    public CategoryRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<IEnumerable<Category>> GetAllActiveAsync(CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT CategoryId, Name, Slug, ParentCategoryId,
                   IsActive, IsDeleted
            FROM dbo.Categories
            WHERE IsActive = 1
              AND IsDeleted = 0
            ORDER BY Name ASC;
            """;

        return await connection.QueryAsync<Category>(new CommandDefinition(sql, cancellationToken: cancellationToken));
    }

    public async Task<IEnumerable<Category>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT CategoryId, Name, Slug, ParentCategoryId,
                   IsActive, IsDeleted
            FROM dbo.Categories
            WHERE IsDeleted = 0
            ORDER BY ParentCategoryId ASC, Name ASC;
            """;

        return await connection.QueryAsync<Category>(new CommandDefinition(sql, cancellationToken: cancellationToken));
    }

    public async Task<IEnumerable<Category>> GetRootCategoriesAsync(CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT CategoryId, Name, Slug, ParentCategoryId,
                   IsActive, IsDeleted
            FROM dbo.Categories
            WHERE ParentCategoryId IS NULL
              AND IsActive = 1
              AND IsDeleted = 0
            ORDER BY Name ASC;
            """;

        return await connection.QueryAsync<Category>(new CommandDefinition(sql, cancellationToken: cancellationToken));
    }

    public async Task<IEnumerable<Category>> GetSubCategoriesAsync(
        long parentCategoryId,
        CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT CategoryId, Name, Slug, ParentCategoryId,
                   IsActive, IsDeleted
            FROM dbo.Categories
            WHERE ParentCategoryId = @ParentCategoryId
              AND IsActive = 1
              AND IsDeleted = 0
            ORDER BY Name ASC;
            """;

        return await connection.QueryAsync<Category>(
            new CommandDefinition(sql, new { ParentCategoryId = parentCategoryId }, cancellationToken: cancellationToken));
    }

    public async Task<Category?> GetByIdAsync(long categoryId, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT CategoryId, Name, Slug, ParentCategoryId,
                   IsActive, IsDeleted
            FROM dbo.Categories
            WHERE CategoryId = @CategoryId
              AND IsDeleted = 0;
            """;

        return await connection.QuerySingleOrDefaultAsync<Category>(
            new CommandDefinition(sql, new { CategoryId = categoryId }, cancellationToken: cancellationToken));
    }

    public async Task<Category?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT CategoryId, Name, Slug, ParentCategoryId,
                   IsActive, IsDeleted
            FROM dbo.Categories
            WHERE Slug = @Slug
              AND IsActive = 1
              AND IsDeleted = 0;
            """;

        return await connection.QuerySingleOrDefaultAsync<Category>(
            new CommandDefinition(sql, new { Slug = slug }, cancellationToken: cancellationToken));
    }

    public async Task<bool> ExistsBySlugAsync(
        string slug,
        long? excludeCategoryId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT CAST(
                CASE WHEN EXISTS (
                    SELECT 1
                    FROM dbo.Categories
                    WHERE Slug = @Slug
                      AND IsDeleted = 0
                      AND (@ExcludeCategoryId IS NULL
                           OR CategoryId <> @ExcludeCategoryId)
                )
                THEN 1 ELSE 0 END
            AS BIT);
            """;

        return await connection.ExecuteScalarAsync<bool>(
            new CommandDefinition(sql, new { Slug = slug, ExcludeCategoryId = excludeCategoryId }, cancellationToken: cancellationToken));
    }

    public async Task<long> CreateAsync(Category category, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(category);
        NormalizeAndValidate(category);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            INSERT INTO dbo.Categories
                (Name, Slug, ParentCategoryId, IsActive, IsDeleted)
            VALUES
                (@Name, @Slug, @ParentCategoryId, @IsActive, 0);

            SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
            """;

        try
        {
            return await connection.ExecuteScalarAsync<long>(
                new CommandDefinition(sql, category, cancellationToken: cancellationToken));
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new ConflictException("A category with the same slug already exists.");
        }
    }

    public async Task<bool> UpdateAsync(Category category, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(category);
        NormalizeAndValidate(category);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            UPDATE dbo.Categories
            SET Name = @Name,
                Slug = @Slug,
                ParentCategoryId = @ParentCategoryId,
                IsActive = @IsActive
            WHERE CategoryId = @CategoryId
              AND IsDeleted = 0;
            """;

        try
        {
            var rowsAffected = await connection.ExecuteAsync(
                new CommandDefinition(sql, category, cancellationToken: cancellationToken));

            return rowsAffected > 0;
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new ConflictException("A category with the same slug already exists.");
        }
    }

    private static void NormalizeAndValidate(Category category)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(category.Name);
        ArgumentException.ThrowIfNullOrWhiteSpace(category.Slug);

        category.Name = category.Name.Trim();
        category.Slug = category.Slug.Trim();

        if (category.Name.Length > 100)
            throw new ArgumentException("Category name cannot exceed 100 characters.", nameof(category));

        if (category.Slug.Length > 120)
            throw new ArgumentException("Category slug cannot exceed 120 characters.", nameof(category));
    }

    public async Task<bool> DeleteAsync(long categoryId, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            UPDATE dbo.Categories
            SET IsDeleted = 1,
                IsActive = 0
            WHERE CategoryId = @CategoryId
              AND IsDeleted = 0;
            """;

        var rowsAffected = await connection.ExecuteAsync(
            new CommandDefinition(sql, new { CategoryId = categoryId }, cancellationToken: cancellationToken));

        return rowsAffected > 0;
    }
}
