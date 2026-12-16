using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Interfaces;
using Ecommerce.Infrastructure_DAL_.Data;

namespace Ecommerce.Infrastructure_DAL_.Repositories;

public class InventoryTransactionRepository : IInventoryTransactionRepository
{
    private readonly IDbConnectionFactory _connectionFactory;

    public InventoryTransactionRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<InventoryTransaction?> GetByIdAsync(long transactionId, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT InventoryTransactionId, ProductId, QuantityChange,
                   TransactionType, ReferenceOrderId, CreatedAt, Notes
            FROM dbo.InventoryTransactions
            WHERE InventoryTransactionId = @TransactionId;
            """;

        return await connection.QuerySingleOrDefaultAsync<InventoryTransaction>(
            new CommandDefinition(sql, new { TransactionId = transactionId }, cancellationToken: cancellationToken));
    }

    public async Task<IEnumerable<InventoryTransaction>> GetByProductIdAsync(long productId, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT InventoryTransactionId, ProductId, QuantityChange,
                   TransactionType, ReferenceOrderId, CreatedAt, Notes
            FROM dbo.InventoryTransactions
            WHERE ProductId = @ProductId
            ORDER BY CreatedAt DESC, InventoryTransactionId DESC;
            """;

        return await connection.QueryAsync<InventoryTransaction>(
            new CommandDefinition(sql, new { ProductId = productId }, cancellationToken: cancellationToken));
    }

    public async Task<(IReadOnlyList<InventoryTransaction> Items, int TotalCount)> GetPagedByProductIdAsync(
        long productId,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        if (pageNumber < 1)
            throw new ArgumentOutOfRangeException(nameof(pageNumber), "Page number must be at least 1.");

        if (pageSize is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(pageSize), "Page size must be between 1 and 100.");

        long offset = (long)(pageNumber - 1) * pageSize;

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT COUNT(*)
            FROM dbo.InventoryTransactions
            WHERE ProductId = @ProductId;

            SELECT InventoryTransactionId, ProductId, QuantityChange,
                   TransactionType, ReferenceOrderId, CreatedAt, Notes
            FROM dbo.InventoryTransactions
            WHERE ProductId = @ProductId
            ORDER BY CreatedAt DESC, InventoryTransactionId DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            """;

        using var grid = await connection.QueryMultipleAsync(
            new CommandDefinition(
                sql,
                new { ProductId = productId, Offset = offset, PageSize = pageSize },
                cancellationToken: cancellationToken));

        int totalCount = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync<InventoryTransaction>()).AsList();
        return (items, totalCount);
    }

    public async Task<IEnumerable<InventoryTransaction>> GetByOrderIdAsync(long orderId, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT InventoryTransactionId, ProductId, QuantityChange,
                   TransactionType, ReferenceOrderId, CreatedAt, Notes
            FROM dbo.InventoryTransactions
            WHERE ReferenceOrderId = @OrderId
            ORDER BY CreatedAt DESC, InventoryTransactionId DESC;
            """;

        return await connection.QueryAsync<InventoryTransaction>(
            new CommandDefinition(sql, new { OrderId = orderId }, cancellationToken: cancellationToken));
    }

    public async Task<long> CreateAsync(InventoryTransaction transaction, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transaction);

        if (transaction.ProductId <= 0)
            throw new ArgumentOutOfRangeException(nameof(transaction.ProductId));

        if (transaction.QuantityChange == 0)
            throw new ArgumentException("QuantityChange cannot be zero.", nameof(transaction));

        ArgumentException.ThrowIfNullOrWhiteSpace(transaction.TransactionType);

        var allowedTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "Restock",
            "Sale",
            "Return",
            "Adjustment"
        };

        if (!allowedTypes.Contains(transaction.TransactionType))
            throw new ArgumentException("Invalid transaction type.", nameof(transaction));

        transaction.Notes = string.IsNullOrWhiteSpace(transaction.Notes)
            ? null
            : transaction.Notes.Trim();

        if (transaction.Notes?.Length > 500)
            throw new ArgumentException("Notes cannot exceed 500 characters.", nameof(transaction));

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            INSERT INTO dbo.InventoryTransactions (
                ProductId,
                QuantityChange,
                TransactionType,
                ReferenceOrderId,
                Notes
            )
            VALUES (
                @ProductId,
                @QuantityChange,
                @TransactionType,
                @ReferenceOrderId,
                @Notes
            );

            SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
            """;

        return await connection.ExecuteScalarAsync<long>(
            new CommandDefinition(sql, transaction, cancellationToken: cancellationToken));
    }
}
