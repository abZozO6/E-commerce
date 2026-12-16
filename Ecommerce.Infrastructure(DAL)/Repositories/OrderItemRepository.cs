using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Interfaces;
using Ecommerce.Infrastructure_DAL_.Data;

namespace Ecommerce.Infrastructure_DAL_.Repositories;

public class OrderItemRepository : IOrderItemRepository
{
    private readonly IDbConnectionFactory _connectionFactory;

    public OrderItemRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<OrderItem?> GetByIdAsync(long orderItemId, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT OrderItemId, OrderId, ProductId, ProductName,
                   SKU, UnitPrice, Quantity, LineTotal
            FROM dbo.OrderItems
            WHERE OrderItemId = @OrderItemId;
            """;

        return await connection.QuerySingleOrDefaultAsync<OrderItem>(
            new CommandDefinition(sql, new { OrderItemId = orderItemId }, cancellationToken: cancellationToken));
    }

    public async Task<IEnumerable<OrderItem>> GetByOrderIdAsync(long orderId, CancellationToken cancellationToken = default)
    {
        if (orderId <= 0)
            throw new ArgumentOutOfRangeException(nameof(orderId));

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT OrderItemId, OrderId, ProductId, ProductName,
                   SKU, UnitPrice, Quantity, LineTotal
            FROM dbo.OrderItems
            WHERE OrderId = @OrderId
            ORDER BY OrderItemId ASC;
            """;

        return await connection.QueryAsync<OrderItem>(
            new CommandDefinition(sql, new { OrderId = orderId }, cancellationToken: cancellationToken));
    }

    public async Task<IEnumerable<OrderItem>> GetByOrderIdsAsync(
        IEnumerable<long> orderIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(orderIds);

        var distinctIds = orderIds.Distinct().ToList();
        if (distinctIds.Count == 0)
            return [];

        if (distinctIds.Any(id => id <= 0))
            throw new ArgumentOutOfRangeException(nameof(orderIds), "All order IDs must be greater than zero.");

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT OrderItemId, OrderId, ProductId, ProductName,
                   SKU, UnitPrice, Quantity, LineTotal
            FROM dbo.OrderItems
            WHERE OrderId IN @OrderIds
            ORDER BY OrderId ASC, OrderItemId ASC;
            """;

        if (distinctIds.Count <= 1000)
        {
            return await connection.QueryAsync<OrderItem>(
                new CommandDefinition(sql, new { OrderIds = distinctIds }, cancellationToken: cancellationToken));
        }

        var items = new List<OrderItem>();
        foreach (var chunk in distinctIds.Chunk(1000))
        {
            var chunkItems = await connection.QueryAsync<OrderItem>(
                new CommandDefinition(sql, new { OrderIds = chunk }, cancellationToken: cancellationToken));
            items.AddRange(chunkItems);
        }

        return items;
    }

    public async Task<long> CreateAsync(OrderItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (item.Quantity <= 0)
            throw new ArgumentOutOfRangeException(nameof(item.Quantity), "Quantity must be greater than zero.");

        if (item.UnitPrice < 0)
            throw new ArgumentOutOfRangeException(nameof(item.UnitPrice), "Unit price cannot be negative.");

        item.LineTotal = item.UnitPrice * item.Quantity;

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            INSERT INTO dbo.OrderItems (
                OrderId, ProductId, ProductName, SKU,
                UnitPrice, Quantity, LineTotal
            )
            VALUES (
                @OrderId, @ProductId, @ProductName, @SKU,
                @UnitPrice, @Quantity, @LineTotal
            );

            SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
            """;

        return await connection.ExecuteScalarAsync<long>(
            new CommandDefinition(sql, item, cancellationToken: cancellationToken));
    }

    public async Task<bool> HasUserPurchasedProductAsync(
        long userId,
        long productId,
        CancellationToken cancellationToken = default)
    {
        if (userId <= 0)
            throw new ArgumentOutOfRangeException(nameof(userId));

        if (productId <= 0)
            throw new ArgumentOutOfRangeException(nameof(productId));

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT CAST(
                CASE WHEN EXISTS (
                    SELECT 1
                    FROM dbo.OrderItems oi
                    INNER JOIN dbo.Orders o ON oi.OrderId = o.OrderId
                    WHERE o.UserId = @UserId
                      AND oi.ProductId = @ProductId
                      AND (
                            o.Status = 'Delivered'
                            OR (
                                o.PaymentStatus = 'Paid'
                                AND o.Status NOT IN ('Cancelled', 'Returned')
                            )
                          )
                )
                THEN 1 ELSE 0 END
            AS BIT);
            """;

        return await connection.ExecuteScalarAsync<bool>(
            new CommandDefinition(sql, new { UserId = userId, ProductId = productId }, cancellationToken: cancellationToken));
    }
}
