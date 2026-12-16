using System;
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Interfaces;
using Ecommerce.Infrastructure_DAL_.Data;

namespace Ecommerce.Infrastructure_DAL_.Repositories;

public class ProductImageRepository : IProductImageRepository
{
    private readonly IDbConnectionFactory _connectionFactory;

    public ProductImageRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<ProductImage?> GetByIdAsync(long imageId, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT ProductImageId, ProductId, ImageUrl, AltText, DisplayOrder, IsPrimary
            FROM dbo.ProductImages
            WHERE ProductImageId = @ProductImageId;
            """;

        return await connection.QuerySingleOrDefaultAsync<ProductImage>(
            new CommandDefinition(sql, new { ProductImageId = imageId }, cancellationToken: cancellationToken));
    }

    public async Task<IEnumerable<ProductImage>> GetByProductIdAsync(
        long productId,
        CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT ProductImageId, ProductId, ImageUrl, AltText, DisplayOrder, IsPrimary
            FROM dbo.ProductImages
            WHERE ProductId = @ProductId
            ORDER BY IsPrimary DESC, DisplayOrder ASC, ProductImageId ASC;
            """;

        return await connection.QueryAsync<ProductImage>(
            new CommandDefinition(sql, new { ProductId = productId }, cancellationToken: cancellationToken));
    }

    public async Task<ProductImage?> GetMainImageByProductIdAsync(
        long productId,
        CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT ProductImageId, ProductId, ImageUrl, AltText, DisplayOrder, IsPrimary
            FROM dbo.ProductImages
            WHERE ProductId = @ProductId AND IsPrimary = 1;
            """;

        return await connection.QuerySingleOrDefaultAsync<ProductImage>(
            new CommandDefinition(sql, new { ProductId = productId }, cancellationToken: cancellationToken));
    }

    public async Task<long> CreateAsync(ProductImage image, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(image);

        if (image.ProductId <= 0)
            throw new ArgumentOutOfRangeException(nameof(image.ProductId), "Product ID must be positive.");

        if (string.IsNullOrWhiteSpace(image.ImageUrl))
            throw new ArgumentException("Image URL is required.", nameof(image));

        using var connection = _connectionFactory.CreateConnection();

        const string insertSql = """
            INSERT INTO dbo.ProductImages
                (ProductId, ImageUrl, AltText, DisplayOrder, IsPrimary)
            VALUES
                (@ProductId, @ImageUrl, @AltText, @DisplayOrder, @IsPrimary);

            SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
            """;

        if (!image.IsPrimary)
        {
            await connection.OpenAsync(cancellationToken);
            return await connection.ExecuteScalarAsync<long>(
                new CommandDefinition(insertSql, image, cancellationToken: cancellationToken));
        }

        return await DbTransactionHelper.ExecuteAsync(
            connection,
            IsolationLevel.Serializable,
            async (conn, transaction, ct) =>
            {
                const string clearPrimarySql = """
                    UPDATE dbo.ProductImages
                    SET IsPrimary = 0
                    WHERE ProductId = @ProductId AND IsPrimary = 1;
                    """;

                await conn.ExecuteAsync(
                    new CommandDefinition(clearPrimarySql, new { image.ProductId }, transaction: transaction, cancellationToken: ct));

                return await conn.ExecuteScalarAsync<long>(
                    new CommandDefinition(insertSql, image, transaction: transaction, cancellationToken: ct));
            },
            cancellationToken);
    }

    public async Task<bool> SetMainImageAsync(
        long imageId,
        long productId,
        CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();

        return await DbTransactionHelper.ExecuteAsync(
            connection,
            IsolationLevel.Serializable,
            async (conn, transaction, ct) =>
            {
                const string verifySql = """
                    SELECT ProductImageId
                    FROM dbo.ProductImages WITH (UPDLOCK, HOLDLOCK)
                    WHERE ProductImageId = @ProductImageId
                      AND ProductId = @ProductId;
                    """;

                var existingImage = await conn.QuerySingleOrDefaultAsync<long?>(
                    new CommandDefinition(
                        verifySql,
                        new { ProductImageId = imageId, ProductId = productId },
                        transaction: transaction,
                        cancellationToken: ct));

                if (existingImage is null)
                    return false;

                const string clearPrimarySql = """
                    UPDATE dbo.ProductImages
                    SET IsPrimary = 0
                    WHERE ProductId = @ProductId AND IsPrimary = 1;
                    """;

                await conn.ExecuteAsync(
                    new CommandDefinition(clearPrimarySql, new { ProductId = productId }, transaction: transaction, cancellationToken: ct));

                const string setPrimarySql = """
                    UPDATE dbo.ProductImages
                    SET IsPrimary = 1
                    WHERE ProductImageId = @ProductImageId
                      AND ProductId = @ProductId;
                    """;

                int rowsAffected = await conn.ExecuteAsync(
                    new CommandDefinition(
                        setPrimarySql,
                        new { ProductImageId = imageId, ProductId = productId },
                        transaction: transaction,
                        cancellationToken: ct));

                return rowsAffected > 0;
            },
            cancellationToken);
    }

    public async Task<bool> UpdateAsync(ProductImage image, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(image);

        if (image.ProductImageId <= 0 || image.ProductId <= 0)
            throw new ArgumentOutOfRangeException(nameof(image), "Image ID and product ID must be positive.");

        if (string.IsNullOrWhiteSpace(image.ImageUrl))
            throw new ArgumentException("Image URL is required.", nameof(image));

        using var connection = _connectionFactory.CreateConnection();

        const string updateSql = """
            UPDATE dbo.ProductImages
            SET ImageUrl = @ImageUrl,
                AltText = @AltText,
                DisplayOrder = @DisplayOrder,
                IsPrimary = @IsPrimary
            WHERE ProductImageId = @ProductImageId
              AND ProductId = @ProductId;
            """;

        if (!image.IsPrimary)
        {
            await connection.OpenAsync(cancellationToken);
            int rowsAffected = await connection.ExecuteAsync(
                new CommandDefinition(updateSql, image, cancellationToken: cancellationToken));

            return rowsAffected > 0;
        }

        return await DbTransactionHelper.ExecuteAsync(
            connection,
            IsolationLevel.Serializable,
            async (conn, transaction, ct) =>
            {
                const string verifySql = """
                    SELECT ProductImageId
                    FROM dbo.ProductImages WITH (UPDLOCK, HOLDLOCK)
                    WHERE ProductImageId = @ProductImageId
                      AND ProductId = @ProductId;
                    """;

                var existingImage = await conn.QuerySingleOrDefaultAsync<long?>(
                    new CommandDefinition(
                        verifySql,
                        new { image.ProductImageId, image.ProductId },
                        transaction: transaction,
                        cancellationToken: ct));

                if (existingImage is null)
                    return false;

                const string clearPrimarySql = """
                    UPDATE dbo.ProductImages
                    SET IsPrimary = 0
                    WHERE ProductId = @ProductId
                      AND IsPrimary = 1
                      AND ProductImageId <> @ProductImageId;
                    """;

                await conn.ExecuteAsync(
                    new CommandDefinition(
                        clearPrimarySql,
                        new { image.ProductId, image.ProductImageId },
                        transaction: transaction,
                        cancellationToken: ct));

                int rowsAffected = await conn.ExecuteAsync(
                    new CommandDefinition(updateSql, image, transaction: transaction, cancellationToken: ct));

                return rowsAffected > 0;
            },
            cancellationToken);
    }

    public async Task<bool> DeleteAsync(
        long imageId,
        long productId,
        CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();

        return await DbTransactionHelper.ExecuteAsync(
            connection,
            IsolationLevel.Serializable,
            async (conn, transaction, ct) =>
            {
                const string deleteSql = """
                    DELETE FROM dbo.ProductImages
                    WHERE ProductImageId = @ProductImageId
                      AND ProductId = @ProductId
                      AND IsPrimary = 1;

                    IF @@ROWCOUNT > 0
                    BEGIN
                        DECLARE @NextImageId BIGINT;

                        SELECT TOP 1 @NextImageId = ProductImageId
                        FROM dbo.ProductImages
                        WHERE ProductId = @ProductId
                        ORDER BY DisplayOrder ASC, ProductImageId ASC;

                        IF @NextImageId IS NOT NULL
                        BEGIN
                            UPDATE dbo.ProductImages
                            SET IsPrimary = 1
                            WHERE ProductImageId = @NextImageId;
                        END
                    END
                    """;

                const string deleteAnySql = """
                    DELETE FROM dbo.ProductImages
                    WHERE ProductImageId = @ProductImageId
                      AND ProductId = @ProductId;
                    """;

                int rowsAffected = await conn.ExecuteAsync(
                    new CommandDefinition(
                        deleteSql,
                        new { ProductImageId = imageId, ProductId = productId },
                        transaction: transaction,
                        cancellationToken: ct));

                if (rowsAffected == 0)
                {
                    rowsAffected = await conn.ExecuteAsync(
                        new CommandDefinition(
                            deleteAnySql,
                            new { ProductImageId = imageId, ProductId = productId },
                            transaction: transaction,
                            cancellationToken: ct));
                }

                return rowsAffected > 0;
            },
            cancellationToken);
    }
}
