using System;
using System.Collections.Generic;
using System.Data;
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

public class ProductSpecificationRepository : IProductSpecificationRepository
{
    private readonly IDbConnectionFactory _connectionFactory;

    public ProductSpecificationRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory
            ?? throw new ArgumentNullException(nameof(connectionFactory));
    }

    public async Task<ProductSpecification?> GetByIdAsync(long specId, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(specId);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT
                SpecificationId,
                ProductId,
                SpecName,
                SpecValue,
                DisplayOrder
            FROM dbo.ProductSpecifications
            WHERE SpecificationId = @SpecId;
            """;

        return await connection.QuerySingleOrDefaultAsync<ProductSpecification>(
            new CommandDefinition(sql, new { SpecId = specId }, cancellationToken: cancellationToken));
    }

    public async Task<IEnumerable<ProductSpecification>> GetByProductIdAsync(
        long productId,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(productId);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT
                SpecificationId,
                ProductId,
                SpecName,
                SpecValue,
                DisplayOrder
            FROM dbo.ProductSpecifications
            WHERE ProductId = @ProductId
            ORDER BY DisplayOrder ASC, SpecificationId ASC;
            """;

        return await connection.QueryAsync<ProductSpecification>(
            new CommandDefinition(sql, new { ProductId = productId }, cancellationToken: cancellationToken));
    }

    /// <summary>
    /// Inserts a specification or updates the existing specification
    /// with the same name for the product.
    /// </summary>
    public async Task<long> UpsertAsync(ProductSpecification spec, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(spec);
        NormalizeAndValidate(spec);

        using var connection = _connectionFactory.CreateConnection();

        return await DbTransactionHelper.ExecuteAsync(
            connection,
            IsolationLevel.Serializable,
            async (conn, transaction, ct) =>
            {
                const string findSql = """
                    SELECT SpecificationId
                    FROM dbo.ProductSpecifications WITH (UPDLOCK, HOLDLOCK)
                    WHERE ProductId = @ProductId
                      AND SpecName = @SpecName;
                    """;

                long? existingSpecId = await conn.QuerySingleOrDefaultAsync<long?>(
                    new CommandDefinition(
                        findSql,
                        new { spec.ProductId, spec.SpecName },
                        transaction: transaction,
                        cancellationToken: ct));

                if (existingSpecId.HasValue)
                {
                    const string updateSql = """
                        UPDATE dbo.ProductSpecifications
                        SET SpecValue = @SpecValue,
                            DisplayOrder = @DisplayOrder
                        WHERE SpecificationId = @SpecificationId;
                        """;

                    await conn.ExecuteAsync(
                        new CommandDefinition(
                            updateSql,
                            new
                            {
                                SpecificationId = existingSpecId.Value,
                                spec.SpecValue,
                                spec.DisplayOrder
                            },
                            transaction: transaction,
                            cancellationToken: ct));

                    return existingSpecId.Value;
                }

                const string insertSql = """
                    INSERT INTO dbo.ProductSpecifications
                    (
                        ProductId,
                        SpecName,
                        SpecValue,
                        DisplayOrder
                    )
                    VALUES
                    (
                        @ProductId,
                        @SpecName,
                        @SpecValue,
                        @DisplayOrder
                    );

                    SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
                    """;

                return await conn.ExecuteScalarAsync<long>(
                    new CommandDefinition(insertSql, spec, transaction: transaction, cancellationToken: ct));
            },
            cancellationToken);
    }

    /// <summary>
    /// Replaces all specifications belonging to a product.
    /// The operation is atomic.
    /// </summary>
    public async Task<bool> ReplaceProductSpecificationsAsync(
        long productId,
        IEnumerable<ProductSpecification> specifications,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(productId);
        ArgumentNullException.ThrowIfNull(specifications);

        var specificationList = specifications.ToList();

        foreach (var spec in specificationList)
        {
            ArgumentNullException.ThrowIfNull(spec);

            spec.ProductId = productId;
            NormalizeAndValidate(spec);
        }

        var hasDuplicateNames = specificationList
            .GroupBy(spec => spec.SpecName, StringComparer.OrdinalIgnoreCase)
            .Any(group => group.Count() > 1);

        if (hasDuplicateNames)
        {
            throw new ArgumentException(
                "Specification names must be unique within a product.",
                nameof(specifications));
        }

        using var connection = _connectionFactory.CreateConnection();

        return await DbTransactionHelper.ExecuteAsync(
            connection,
            IsolationLevel.Serializable,
            async (conn, transaction, ct) =>
            {
                const string deleteSql = """
                    DELETE FROM dbo.ProductSpecifications
                    WHERE ProductId = @ProductId;
                    """;

                await conn.ExecuteAsync(
                    new CommandDefinition(deleteSql, new { ProductId = productId }, transaction: transaction, cancellationToken: ct));

                const string insertSql = """
                    INSERT INTO dbo.ProductSpecifications
                    (
                        ProductId,
                        SpecName,
                        SpecValue,
                        DisplayOrder
                    )
                    VALUES
                    (
                        @ProductId,
                        @SpecName,
                        @SpecValue,
                        @DisplayOrder
                    );
                    """;

                foreach (var spec in specificationList)
                {
                    await conn.ExecuteAsync(
                        new CommandDefinition(insertSql, spec, transaction: transaction, cancellationToken: ct));
                }

                return true;
            },
            cancellationToken);
    }

    public async Task<bool> UpdateAsync(ProductSpecification spec, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(spec.SpecificationId);
        NormalizeAndValidate(spec);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            UPDATE dbo.ProductSpecifications
            SET SpecName = @SpecName,
                SpecValue = @SpecValue,
                DisplayOrder = @DisplayOrder
            WHERE SpecificationId = @SpecificationId
              AND ProductId = @ProductId;
            """;

        try
        {
            int rowsAffected = await connection.ExecuteAsync(
                new CommandDefinition(sql, spec, cancellationToken: cancellationToken));

            return rowsAffected > 0;
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new ConflictException("A specification with the same name already exists for this product.");
        }
    }

    public async Task<bool> DeleteAsync(
        long specId,
        long productId,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(specId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(productId);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            DELETE FROM dbo.ProductSpecifications
            WHERE SpecificationId = @SpecId
              AND ProductId = @ProductId;
            """;

        int rowsAffected = await connection.ExecuteAsync(
            new CommandDefinition(sql, new { SpecId = specId, ProductId = productId }, cancellationToken: cancellationToken));

        return rowsAffected > 0;
    }

    private static void NormalizeAndValidate(ProductSpecification spec)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(spec.ProductId);

        if (string.IsNullOrWhiteSpace(spec.SpecName))
            throw new ArgumentException("Specification name is required.", nameof(spec.SpecName));

        if (string.IsNullOrWhiteSpace(spec.SpecValue))
            throw new ArgumentException("Specification value is required.", nameof(spec.SpecValue));

        spec.SpecName = spec.SpecName.Trim();
        spec.SpecValue = spec.SpecValue.Trim();

        if (spec.SpecName.Length > 100)
            throw new ArgumentException("Specification name cannot exceed 100 characters.");

        if (spec.SpecValue.Length > 500)
            throw new ArgumentException("Specification value cannot exceed 500 characters.");

        if (spec.DisplayOrder < 0)
            throw new ArgumentOutOfRangeException(nameof(spec.DisplayOrder), "Display order cannot be negative.");
    }
}
