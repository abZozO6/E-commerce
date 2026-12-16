using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Enums;
using Ecommerce.Core.Helpers;
using Ecommerce.Core.Interfaces;
using Ecommerce.Infrastructure_DAL_.Data;

namespace Ecommerce.Infrastructure_DAL_.Repositories;

public class OrderRepository : IOrderRepository
{
    private readonly IDbConnectionFactory _connectionFactory;

    public OrderRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory
            ?? throw new ArgumentNullException(nameof(connectionFactory));
    }

    public async Task<Order?> GetByIdAsync(long orderId, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(orderId);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT OrderId, OrderNumber, UserId, CouponId,
                   Status, PaymentStatus, PaymentMethod, Subtotal,
                   DiscountAmount, ShippingCost, TotalAmount,
                   ShippingFullName, ShippingPhone, ShippingCity,
                   ShippingStreet, ShippingBuildingDetails, CreatedAt
            FROM dbo.Orders
            WHERE OrderId = @OrderId;
            """;

        return await connection.QuerySingleOrDefaultAsync<Order>(
            new CommandDefinition(sql, new { OrderId = orderId }, cancellationToken: cancellationToken));
    }

    public async Task<IEnumerable<Order>> GetByUserIdAsync(
        long userId,
        CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT OrderId, OrderNumber, UserId, CouponId,
                   Status, PaymentStatus, PaymentMethod, Subtotal,
                   DiscountAmount, ShippingCost, TotalAmount,
                   ShippingFullName, ShippingPhone, ShippingCity,
                   ShippingStreet, ShippingBuildingDetails, CreatedAt
            FROM dbo.Orders
            WHERE UserId = @UserId
            ORDER BY CreatedAt DESC;
            """;

        return await connection.QueryAsync<Order>(
            new CommandDefinition(sql, new { UserId = userId }, cancellationToken: cancellationToken));
    }

    public async Task<(IReadOnlyList<Order> Items, int TotalCount)> GetPagedByUserIdAsync(
        long userId,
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
            FROM dbo.Orders
            WHERE UserId = @UserId;

            SELECT OrderId, OrderNumber, UserId, CouponId,
                   Status, PaymentStatus, PaymentMethod, Subtotal,
                   DiscountAmount, ShippingCost, TotalAmount,
                   ShippingFullName, ShippingPhone, ShippingCity,
                   ShippingStreet, ShippingBuildingDetails, CreatedAt
            FROM dbo.Orders
            WHERE UserId = @UserId
            ORDER BY CreatedAt DESC, OrderId DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            """;

        using var grid = await connection.QueryMultipleAsync(
            new CommandDefinition(
                sql,
                new { UserId = userId, Offset = offset, PageSize = pageSize },
                cancellationToken: cancellationToken));

        int totalCount = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync<Order>()).AsList();
        return (items, totalCount);
    }

    public async Task<IEnumerable<Order>> GetAllAsync(
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        var normalizedStatus = NormalizeOptionalStatusFilter(status);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        if (normalizedStatus is null)
        {
            const string unfilteredSql = """
                SELECT OrderId, OrderNumber, UserId, CouponId,
                       Status, PaymentStatus, PaymentMethod, Subtotal,
                       DiscountAmount, ShippingCost, TotalAmount,
                       ShippingFullName, ShippingPhone, ShippingCity,
                       ShippingStreet, ShippingBuildingDetails, CreatedAt
                FROM dbo.Orders
                ORDER BY CreatedAt DESC, OrderId DESC;
                """;

            return await connection.QueryAsync<Order>(
                new CommandDefinition(unfilteredSql, cancellationToken: cancellationToken));
        }

        const string filteredSql = """
            SELECT OrderId, OrderNumber, UserId, CouponId,
                   Status, PaymentStatus, PaymentMethod, Subtotal,
                   DiscountAmount, ShippingCost, TotalAmount,
                   ShippingFullName, ShippingPhone, ShippingCity,
                   ShippingStreet, ShippingBuildingDetails, CreatedAt
            FROM dbo.Orders
            WHERE Status = @Status
            ORDER BY CreatedAt DESC, OrderId DESC;
            """;

        return await connection.QueryAsync<Order>(
            new CommandDefinition(filteredSql, new { Status = normalizedStatus }, cancellationToken: cancellationToken));
    }

    public async Task<(IReadOnlyList<Order> Items, int TotalCount)> GetPagedAllAsync(
        string? status,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        if (pageNumber < 1)
            throw new ArgumentOutOfRangeException(nameof(pageNumber), "Page number must be at least 1.");

        if (pageSize is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(pageSize), "Page size must be between 1 and 100.");

        var normalizedStatus = NormalizeOptionalStatusFilter(status);
        long offset = (long)(pageNumber - 1) * pageSize;

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        string sql = normalizedStatus is null
            ? """
              SELECT COUNT(*)
              FROM dbo.Orders;

              SELECT OrderId, OrderNumber, UserId, CouponId,
                     Status, PaymentStatus, PaymentMethod, Subtotal,
                     DiscountAmount, ShippingCost, TotalAmount,
                     ShippingFullName, ShippingPhone, ShippingCity,
                     ShippingStreet, ShippingBuildingDetails, CreatedAt
              FROM dbo.Orders
              ORDER BY CreatedAt DESC, OrderId DESC
              OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
              """
            : """
              SELECT COUNT(*)
              FROM dbo.Orders
              WHERE Status = @Status;

              SELECT OrderId, OrderNumber, UserId, CouponId,
                     Status, PaymentStatus, PaymentMethod, Subtotal,
                     DiscountAmount, ShippingCost, TotalAmount,
                     ShippingFullName, ShippingPhone, ShippingCity,
                     ShippingStreet, ShippingBuildingDetails, CreatedAt
              FROM dbo.Orders
              WHERE Status = @Status
              ORDER BY CreatedAt DESC, OrderId DESC
              OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
              """;

        using var grid = await connection.QueryMultipleAsync(
            new CommandDefinition(
                sql,
                new { Status = normalizedStatus, Offset = offset, PageSize = pageSize },
                cancellationToken: cancellationToken));

        int totalCount = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync<Order>()).AsList();
        return (items, totalCount);
    }

    private static string? NormalizeOptionalStatusFilter(string? status)
    {
        var normalizedStatus = string.IsNullOrWhiteSpace(status)
            ? null
            : NormalizeStatus(status);

        if (normalizedStatus is not null && !IsAllowedStatus(normalizedStatus))
            throw new ArgumentException("Unsupported order status.", nameof(status));

        return normalizedStatus;
    }

    public async Task<long> CreateAsync(Order order, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(order);
        ValidateOrderHeader(order);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            INSERT INTO dbo.Orders (
                UserId, CouponId, Status, PaymentMethod, Subtotal, DiscountAmount,
                ShippingCost, TotalAmount, ShippingFullName, ShippingPhone,
                ShippingCity, ShippingStreet, ShippingBuildingDetails
            )
            VALUES (
                @UserId, @CouponId, @Status, @PaymentMethod, @Subtotal, @DiscountAmount,
                @ShippingCost, @TotalAmount, @ShippingFullName, @ShippingPhone,
                @ShippingCity, @ShippingStreet, @ShippingBuildingDetails
            );

            SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
            """;

        return await connection.ExecuteScalarAsync<long>(
            new CommandDefinition(sql, order, cancellationToken: cancellationToken));
    }

    public async Task<long> CreateOrderWithTransactionAsync(
        Order order,
        IEnumerable<OrderItem> items,
        IDictionary<long, byte[]> productRowVersions,
        long? cartIdToClear = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(productRowVersions);

        var requestedItems = items.ToList();

        ValidateOrderHeader(order);

        if (requestedItems.Count == 0)
            throw new ArgumentException("An order must contain at least one item.", nameof(items));

        if (requestedItems.Any(x => x is null))
            throw new ArgumentException("Order items cannot contain null entries.", nameof(items));

        if (requestedItems.Any(x => x.Quantity <= 0))
            throw new ArgumentException("Every item quantity must be greater than zero.", nameof(items));

        if (requestedItems.Select(x => x.ProductId).Distinct().Count() != requestedItems.Count)
            throw new ArgumentException(
                "Each product must appear only once. Combine quantities for duplicate products.",
                nameof(items));

        using var connection = _connectionFactory.CreateConnection();

        return await DbTransactionHelper.ExecuteAsync(
            connection,
            async (conn, transaction, ct) =>
            {
                if (cartIdToClear.HasValue)
                {
                    const string cartSql = """
                        SELECT CartId
                        FROM dbo.Carts WITH (UPDLOCK, HOLDLOCK)
                        WHERE CartId = @CartId AND UserId = @UserId;
                        """;

                    var ownedCartId = await conn.QuerySingleOrDefaultAsync<long?>(
                        new CommandDefinition(
                            cartSql,
                            new { CartId = cartIdToClear.Value, UserId = order.UserId },
                            transaction: transaction,
                            cancellationToken: ct));

                    if (!ownedCartId.HasValue)
                        throw new InvalidOperationException(
                            "The cart does not exist or does not belong to the order user.");

                    const string cartItemsSql = """
                        SELECT ProductId, Quantity
                        FROM dbo.CartItems WITH (UPDLOCK, HOLDLOCK)
                        WHERE CartId = @CartId;
                        """;

                    var cartItems = (await conn.QueryAsync<CartItemSnapshot>(
                        new CommandDefinition(
                            cartItemsSql,
                            new { CartId = cartIdToClear.Value },
                            transaction: transaction,
                            cancellationToken: ct))).ToDictionary(x => x.ProductId, x => x.Quantity);

                    var requestedQuantities = requestedItems.ToDictionary(x => x.ProductId, x => x.Quantity);

                    if (cartItems.Count != requestedQuantities.Count ||
                        cartItems.Any(x => !requestedQuantities.TryGetValue(x.Key, out var quantity)
                                           || quantity != x.Value))
                    {
                        throw new InvalidOperationException(
                            "The cart contents changed or do not match the requested order items. Refresh the cart and try again.");
                    }
                }

                var verifiedItems = new List<VerifiedOrderItem>(requestedItems.Count);
                var orderedRequests = requestedItems.OrderBy(x => x.ProductId).ToList();
                var requestedProductIds = orderedRequests.Select(x => x.ProductId).ToArray();

                const string batchProductSql = """
                    SELECT p.ProductId, p.Name AS ProductName, p.SKU, p.Price AS UnitPrice,
                           p.StockQuantity, p.IsActive, p.RowVersion,
                           CAST(CASE
                               WHEN c.IsDeleted = 0
                                AND c.IsActive = 1
                                AND (p.BrandId IS NULL OR (b.IsDeleted = 0 AND b.IsActive = 1))
                               THEN 1 ELSE 0 END AS BIT) AS IsCatalogVisible
                    FROM dbo.Products p WITH (UPDLOCK, HOLDLOCK)
                    INNER JOIN dbo.Categories c
                        ON p.CategoryId = c.CategoryId
                    LEFT JOIN dbo.Brands b
                        ON p.BrandId = b.BrandId
                    WHERE p.ProductId IN @ProductIds
                    ORDER BY p.ProductId ASC;
                    """;

                var snapshotsById = (await conn.QueryAsync<ProductSnapshot>(
                    new CommandDefinition(
                        batchProductSql,
                        new { ProductIds = requestedProductIds },
                        transaction: transaction,
                        cancellationToken: ct))).ToDictionary(p => p.ProductId);

                foreach (var requested in orderedRequests)
                {
                    if (!snapshotsById.TryGetValue(requested.ProductId, out var product))
                        throw new InvalidOperationException($"Product {requested.ProductId} does not exist.");

                    if (!product.IsActive || !product.IsCatalogVisible)
                        throw new InvalidOperationException($"Product '{product.ProductName}' is not available for purchase.");

                    if (product.StockQuantity < requested.Quantity)
                        throw new InvalidOperationException($"Insufficient stock for product '{product.ProductName}'.");

                    if (!productRowVersions.TryGetValue(product.ProductId, out var expectedVersion) ||
                        expectedVersion is null ||
                        !expectedVersion.SequenceEqual(product.RowVersion))
                    {
                        throw new InvalidOperationException(
                            $"Product '{product.ProductName}' changed after it was read. Refresh the product data and retry.");
                    }

                    verifiedItems.Add(new VerifiedOrderItem(
                        product.ProductId,
                        product.ProductName,
                        product.SKU,
                        product.UnitPrice,
                        requested.Quantity));
                }

                var subtotal = verifiedItems.Sum(x => x.UnitPrice * x.Quantity);

                if (order.ShippingCost < 0)
                    throw new InvalidOperationException("Shipping cost cannot be negative.");

                decimal discountAmount = 0m;

                if (order.CouponId.HasValue)
                {
                    const string couponSql = """
                        SELECT
                            CouponId,
                            DiscountType,
                            DiscountValue,
                            MinOrderAmount,
                            MaxDiscountAmount,
                            StartsAt,
                            ExpiresAt,
                            UsageLimit,
                            IsActive
                        FROM dbo.Coupons WITH (UPDLOCK, HOLDLOCK)
                        WHERE CouponId = @CouponId;
                        """;

                    var coupon = await conn.QuerySingleOrDefaultAsync<CouponSnapshot>(
                        new CommandDefinition(
                            couponSql,
                            new { CouponId = order.CouponId.Value },
                            transaction: transaction,
                            cancellationToken: ct));

                    if (coupon is null || !coupon.IsActive ||
                        !CouponDiscountCalculator.IsWithinValidityWindow(coupon.StartsAt, coupon.ExpiresAt) ||
                        subtotal < coupon.MinOrderAmount)
                        throw new InvalidOperationException("This coupon is invalid or cannot be applied.");

                    const string usageCountSql = """
                        SELECT COUNT_BIG(*)
                        FROM dbo.Orders
                        WHERE CouponId = @CouponId
                          AND Status <> 'Cancelled';
                        """;

                    var usageCount = await conn.ExecuteScalarAsync<long>(
                        new CommandDefinition(
                            usageCountSql,
                            new { CouponId = coupon.CouponId },
                            transaction: transaction,
                            cancellationToken: ct));

                    if (coupon.UsageLimit.HasValue && usageCount >= coupon.UsageLimit.Value)
                        throw new InvalidOperationException("This coupon is invalid or cannot be applied.");

                    discountAmount = CouponDiscountCalculator.CalculateDiscount(
                        coupon.DiscountType,
                        coupon.DiscountValue,
                        coupon.MaxDiscountAmount,
                        subtotal);
                }

                order.Subtotal = subtotal;
                order.DiscountAmount = discountAmount;
                order.TotalAmount = subtotal - discountAmount + order.ShippingCost;
                order.Status = "Pending";
                order.PaymentStatus = "Pending";

                if (Order.IsCashOnDelivery(order.PaymentMethod) && order.TotalAmount <= 0)
                    throw new InvalidOperationException(
                        "Cash on Delivery requires an order total greater than zero.");

                const string insertOrderSql = """
                    INSERT INTO dbo.Orders (
                        UserId, CouponId, Status, PaymentStatus, PaymentMethod, Subtotal, DiscountAmount,
                        ShippingCost, TotalAmount, ShippingFullName, ShippingPhone,
                        ShippingCity, ShippingStreet, ShippingBuildingDetails
                    )
                    VALUES (
                        @UserId, @CouponId, @Status, @PaymentStatus, @PaymentMethod, @Subtotal, @DiscountAmount,
                        @ShippingCost, @TotalAmount, @ShippingFullName, @ShippingPhone,
                        @ShippingCity, @ShippingStreet, @ShippingBuildingDetails
                    );

                    SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
                    """;

                var orderId = await conn.ExecuteScalarAsync<long>(
                    new CommandDefinition(insertOrderSql, order, transaction: transaction, cancellationToken: ct));

                const string insertItemSql = """
                    INSERT INTO dbo.OrderItems (
                        OrderId, ProductId, ProductName, SKU,
                        UnitPrice, Quantity, LineTotal
                    )
                    VALUES (
                        @OrderId, @ProductId, @ProductName, @SKU,
                        @UnitPrice, @Quantity, @LineTotal
                    );
                    """;

                var orderItemParams = verifiedItems.Select(item => new
                {
                    OrderId = orderId,
                    item.ProductId,
                    item.ProductName,
                    item.SKU,
                    item.UnitPrice,
                    item.Quantity,
                    LineTotal = item.UnitPrice * item.Quantity
                }).ToList();

                await conn.ExecuteAsync(
                    new CommandDefinition(
                        insertItemSql,
                        orderItemParams,
                        transaction: transaction,
                        cancellationToken: ct));

                const string deductStockSql = """
                    UPDATE dbo.Products
                    SET StockQuantity = StockQuantity - @Quantity
                    WHERE ProductId = @ProductId
                      AND IsActive = 1
                      AND StockQuantity >= @Quantity
                      AND RowVersion = @RowVersion;
                    """;

                foreach (var item in verifiedItems)
                {
                    var rowsUpdated = await conn.ExecuteAsync(
                        new CommandDefinition(
                            deductStockSql,
                            new
                            {
                                item.ProductId,
                                item.Quantity,
                                RowVersion = productRowVersions[item.ProductId]
                            },
                            transaction: transaction,
                            cancellationToken: ct));

                    if (rowsUpdated != 1)
                        throw new InvalidOperationException(
                            $"Could not reserve stock for product '{item.ProductName}'. Retry the checkout.");
                }

                const string insertInventorySql = """
                    INSERT INTO dbo.InventoryTransactions (
                        ProductId, ReferenceOrderId, QuantityChange,
                        TransactionType, Notes
                    )
                    VALUES (
                        @ProductId, @OrderId, @QuantityChange,
                        'Sale', @Notes
                    );
                    """;

                var inventoryParams = verifiedItems.Select(item => new
                {
                    item.ProductId,
                    OrderId = orderId,
                    QuantityChange = -item.Quantity,
                    Notes = $"Stock deducted for order {orderId}."
                }).ToList();

                await conn.ExecuteAsync(
                    new CommandDefinition(
                        insertInventorySql,
                        inventoryParams,
                        transaction: transaction,
                        cancellationToken: ct));

                if (cartIdToClear.HasValue)
                {
                    const string clearCartSql = """
                        DELETE FROM dbo.CartItems
                        WHERE CartId = @CartId;

                        UPDATE dbo.Carts
                        SET UpdatedAt = SYSUTCDATETIME()
                        WHERE CartId = @CartId AND UserId = @UserId;
                        """;

                    await conn.ExecuteAsync(
                        new CommandDefinition(
                            clearCartSql,
                            new { CartId = cartIdToClear.Value, UserId = order.UserId },
                            transaction: transaction,
                            cancellationToken: ct));
                }

                if (Order.IsCashOnDelivery(order.PaymentMethod))
                {
                    const string insertCodPaymentSql = """
                        INSERT INTO dbo.Payments
                            (OrderId, Provider, ProviderReference, Amount, Status, PaidAt, ExpiresAt)
                        VALUES
                            (@OrderId, 'CashOnDelivery', NULL, @Amount, 'Pending', NULL, NULL);
                        """;

                    await conn.ExecuteAsync(
                        new CommandDefinition(
                            insertCodPaymentSql,
                            new { OrderId = orderId, Amount = order.TotalAmount },
                            transaction: transaction,
                            cancellationToken: ct));
                }

                return orderId;
            },
            cancellationToken);
    }

    public async Task<OrderCancellationResult> CancelOrderWithTransactionAsync(
        long orderId,
        long userId,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(orderId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);

        using var connection = _connectionFactory.CreateConnection();

        return await DbTransactionHelper.ExecuteAsync(
            connection,
            async (conn, transaction, ct) =>
            {
                const string findOrderSql = """
                    SELECT OrderId, Status, PaymentStatus, PaymentMethod
                    FROM dbo.Orders WITH (UPDLOCK, HOLDLOCK)
                    WHERE OrderId = @OrderId
                      AND UserId = @UserId;
                    """;

                var snapshot = await conn.QuerySingleOrDefaultAsync<OrderSnapshot>(
                    new CommandDefinition(
                        findOrderSql,
                        new { OrderId = orderId, UserId = userId },
                        transaction: transaction,
                        cancellationToken: ct));

                if (snapshot is null)
                    return OrderCancellationResult.NotFound;

                bool isCancellablePayment =
                    string.Equals(snapshot.PaymentStatus, "Pending", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(snapshot.PaymentStatus, "Failed", StringComparison.OrdinalIgnoreCase);

                if (!string.Equals(snapshot.Status, "Pending", StringComparison.OrdinalIgnoreCase) ||
                    !isCancellablePayment)
                {
                    return OrderCancellationResult.NotCancellable;
                }

                const string cancelOrderSql = """
                    UPDATE dbo.Orders
                    SET Status = 'Cancelled'
                    WHERE OrderId = @OrderId
                      AND UserId = @UserId
                      AND Status = 'Pending'
                      AND PaymentStatus IN ('Pending', 'Failed');
                    """;

                var rowsAffected = await conn.ExecuteAsync(
                    new CommandDefinition(
                        cancelOrderSql,
                        new { OrderId = orderId, UserId = userId },
                        transaction: transaction,
                        cancellationToken: ct));

                if (rowsAffected != 1)
                    return OrderCancellationResult.NotCancellable;

                await RestoreStockForOrderAsync(
                    conn,
                    transaction,
                    orderId,
                    $"Stock restored after cancellation of order {orderId}.",
                    ct);

                await CancelPendingPaymentsForOrderAsync(
                    conn,
                    transaction,
                    orderId,
                    adminUserId: null,
                    reason: "Payment cancelled due to customer order cancellation.",
                    cancellationToken: ct);

                const string auditSql = """
                    INSERT INTO dbo.OrderStatusAuditLogs
                        (OrderId, AdminUserId, CustomerUserId, OldStatus, NewStatus, Reason)
                    VALUES
                        (@OrderId, NULL, @CustomerUserId, 'Pending', 'Cancelled', @Reason);
                    """;

                await conn.ExecuteAsync(
                    new CommandDefinition(
                        auditSql,
                        new
                        {
                            OrderId = orderId,
                            CustomerUserId = userId,
                            Reason = "Cancelled by customer."
                        },
                        transaction: transaction,
                        cancellationToken: ct));

                return OrderCancellationResult.Cancelled;
            },
            cancellationToken);
    }

    private static async Task RestoreStockForOrderAsync(
        IDbConnection connection,
        IDbTransaction transaction,
        long orderId,
        string notes,
        CancellationToken cancellationToken)
    {
        const string alreadyRestoredSql = """
            SELECT COUNT(1)
            FROM dbo.InventoryTransactions WITH (UPDLOCK, HOLDLOCK)
            WHERE ReferenceOrderId = @OrderId
              AND TransactionType = 'Return';
            """;

        int existingReturns = await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(
                alreadyRestoredSql,
                new { OrderId = orderId },
                transaction: transaction,
                cancellationToken: cancellationToken));

        if (existingReturns > 0)
            return;

        // Lock and restore product rows in deterministic ascending ProductId order
        // matching CreateOrderWithTransactionAsync to prevent multi-item deadlock cycles.
        const string selectItemsSql = """
            SELECT ProductId, Quantity
            FROM dbo.OrderItems
            WHERE OrderId = @OrderId
            ORDER BY ProductId ASC;
            """;

        var itemsToRestore = (await connection.QueryAsync<(long ProductId, int Quantity)>(
            new CommandDefinition(
                selectItemsSql,
                new { OrderId = orderId },
                transaction: transaction,
                cancellationToken: cancellationToken))).AsList();

        const string restoreProductSql = """
            UPDATE dbo.Products
            SET StockQuantity = StockQuantity + @Quantity
            WHERE ProductId = @ProductId;
            """;

        foreach (var (productId, quantity) in itemsToRestore)
        {
            await connection.ExecuteAsync(
                new CommandDefinition(
                    restoreProductSql,
                    new { ProductId = productId, Quantity = quantity },
                    transaction: transaction,
                    cancellationToken: cancellationToken));
        }

        const string insertInventorySql = """
            INSERT INTO dbo.InventoryTransactions (
                ProductId, ReferenceOrderId, QuantityChange,
                TransactionType, Notes
            )
            SELECT
                ProductId, OrderId, Quantity,
                'Return', @Notes
            FROM dbo.OrderItems
            WHERE OrderId = @OrderId;
            """;

        await connection.ExecuteAsync(
            new CommandDefinition(
                insertInventorySql,
                new
                {
                    OrderId = orderId,
                    Notes = notes
                },
                transaction: transaction,
                cancellationToken: cancellationToken));
    }

    private static async Task CancelPendingPaymentsForOrderAsync(
        IDbConnection connection,
        IDbTransaction transaction,
        long orderId,
        long? adminUserId,
        string reason,
        CancellationToken cancellationToken)
    {
        const string findPendingSql = """
            SELECT PaymentId
            FROM dbo.Payments WITH (UPDLOCK, HOLDLOCK)
            WHERE OrderId = @OrderId
              AND Status = 'Pending';
            """;

        var pendingPaymentIds = (await connection.QueryAsync<long>(
            new CommandDefinition(
                findPendingSql,
                new { OrderId = orderId },
                transaction: transaction,
                cancellationToken: cancellationToken))).AsList();

        if (pendingPaymentIds.Count == 0)
            return;

        const string cancelPaymentsSql = """
            UPDATE dbo.Payments
            SET Status = 'Cancelled'
            WHERE OrderId = @OrderId
              AND Status = 'Pending';
            """;

        await connection.ExecuteAsync(
            new CommandDefinition(
                cancelPaymentsSql,
                new { OrderId = orderId },
                transaction: transaction,
                cancellationToken: cancellationToken));

        const string insertAuditSql = """
            INSERT INTO dbo.PaymentStatusAuditLogs
                (PaymentId, AdminUserId, OldStatus, NewStatus,
                 TransactionReference, Reason, ChangedAt)
            VALUES
                (@PaymentId, @AdminUserId, 'Pending', 'Cancelled',
                 NULL, @Reason, SYSUTCDATETIME());
            """;

        foreach (var paymentId in pendingPaymentIds)
        {
            await connection.ExecuteAsync(
                new CommandDefinition(
                    insertAuditSql,
                    new
                    {
                        PaymentId = paymentId,
                        AdminUserId = adminUserId,
                        Reason = reason
                    },
                    transaction: transaction,
                    cancellationToken: cancellationToken));
        }
    }

    private static void ValidateOrderHeader(Order order)
    {
        if (order.UserId <= 0)
            throw new ArgumentOutOfRangeException(nameof(order.UserId));

        if (order.DiscountAmount < 0)
            throw new ArgumentOutOfRangeException(nameof(order.DiscountAmount));

        if (order.ShippingCost < 0)
            throw new ArgumentOutOfRangeException(nameof(order.ShippingCost));

        if (string.IsNullOrWhiteSpace(order.ShippingFullName))
            throw new ArgumentException("Shipping name is required.");

        if (string.IsNullOrWhiteSpace(order.ShippingPhone))
            throw new ArgumentException("Shipping phone is required.");

        if (string.IsNullOrWhiteSpace(order.ShippingCity))
            throw new ArgumentException("Shipping city is required.");

        if (string.IsNullOrWhiteSpace(order.ShippingStreet))
            throw new ArgumentException("Shipping street is required.");

        order.PaymentMethod = Order.NormalizePaymentMethod(order.PaymentMethod);
        if (!Order.IsAllowedPaymentMethod(order.PaymentMethod))
            throw new ArgumentException(
                "Unsupported payment method. Supported values: Card, Wallet, BankTransfer, CashOnDelivery.");
    }

    public static string NormalizeStatus(string status) => Order.NormalizeStatus(status);

    private static bool IsAllowedStatus(string status) => Order.IsAllowedStatus(status);

    private sealed class ProductSnapshot
    {
        public long ProductId { get; init; }
        public string ProductName { get; init; } = string.Empty;
        public string SKU { get; init; } = string.Empty;
        public decimal UnitPrice { get; init; }
        public int StockQuantity { get; init; }
        public bool IsActive { get; init; }
        public bool IsCatalogVisible { get; init; }
        public byte[] RowVersion { get; init; } = [];
    }

    private sealed class CartItemSnapshot
    {
        public long ProductId { get; init; }
        public int Quantity { get; init; }
    }

    private sealed record VerifiedOrderItem(
        long ProductId,
        string ProductName,
        string SKU,
        decimal UnitPrice,
        int Quantity);

    private sealed class CouponSnapshot
    {
        public long CouponId { get; init; }
        public string DiscountType { get; init; } = string.Empty;
        public decimal DiscountValue { get; init; }
        public decimal MinOrderAmount { get; init; }
        public decimal? MaxDiscountAmount { get; init; }
        public DateTime StartsAt { get; init; }
        public DateTime ExpiresAt { get; init; }
        public int? UsageLimit { get; init; }
        public bool IsActive { get; init; }
    }

    private static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> AllowedTransitions =
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Pending"] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Confirmed", "Cancelled" },
            ["Confirmed"] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Processing", "Cancelled" },
            ["Processing"] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Shipped", "Cancelled" },
            ["Shipped"] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Delivered", "Returned" },
            ["Delivered"] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Returned" },
            ["Cancelled"] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { },
            ["Returned"] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { },
        };

    private static readonly IReadOnlySet<string> PaymentRequiredTargets =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Confirmed", "Processing", "Shipped", "Delivered"
        };

    public async Task<OrderStatusUpdateResult> AdminUpdateStatusAsync(
        long orderId,
        string newStatus,
        string reason,
        long adminUserId,
        CancellationToken cancellationToken = default)
    {
        if (orderId <= 0)
            throw new ArgumentOutOfRangeException(nameof(orderId));

        if (string.IsNullOrWhiteSpace(newStatus))
            throw new ArgumentException("New status is required.", nameof(newStatus));

        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("Reason is required.", nameof(reason));

        var trimmedReason = reason.Trim();
        if (trimmedReason.Length > 500)
            throw new ArgumentException("Reason cannot exceed 500 characters.", nameof(reason));

        if (adminUserId <= 0)
            throw new ArgumentOutOfRangeException(nameof(adminUserId));

        var normalizedNew = NormalizeStatus(newStatus);

        if (!IsAllowedStatus(normalizedNew))
            throw new ArgumentException("Unsupported order status.", nameof(newStatus));

        using var connection = _connectionFactory.CreateConnection();

        return await DbTransactionHelper.ExecuteAsync(
            connection,
            async (conn, transaction, ct) =>
            {
                const string selectSql = """
                    SELECT OrderId, Status, PaymentStatus, PaymentMethod
                    FROM dbo.Orders WITH (UPDLOCK, HOLDLOCK)
                    WHERE OrderId = @OrderId;
                    """;

                var snapshot = await conn.QuerySingleOrDefaultAsync<OrderSnapshot>(
                    new CommandDefinition(selectSql, new { OrderId = orderId }, transaction: transaction, cancellationToken: ct));

                if (snapshot is null)
                    return OrderStatusUpdateResult.NotFound;

                var currentStatus = snapshot.Status;
                var paymentStatus = snapshot.PaymentStatus;
                var isCod = Order.IsCashOnDelivery(snapshot.PaymentMethod);

                if (string.Equals(currentStatus, normalizedNew, StringComparison.OrdinalIgnoreCase))
                    return OrderStatusUpdateResult.NoChange;

                if (!AllowedTransitions.TryGetValue(currentStatus, out var allowed) ||
                    !allowed.Contains(normalizedNew))
                    return OrderStatusUpdateResult.InvalidTransition;

                var requiresPaid = isCod
                    ? string.Equals(normalizedNew, "Delivered", StringComparison.OrdinalIgnoreCase)
                    : PaymentRequiredTargets.Contains(normalizedNew);

                if (requiresPaid &&
                    !string.Equals(paymentStatus, "Paid", StringComparison.OrdinalIgnoreCase))
                    return OrderStatusUpdateResult.PaymentRequired;

                if (string.Equals(normalizedNew, "Cancelled", StringComparison.OrdinalIgnoreCase) &&
                    (string.Equals(paymentStatus, "Paid", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(paymentStatus, "PartiallyRefunded", StringComparison.OrdinalIgnoreCase)))
                    return OrderStatusUpdateResult.RefundRequired;

                if (string.Equals(normalizedNew, "Cancelled", StringComparison.OrdinalIgnoreCase))
                {
                    await RestoreStockForOrderAsync(
                        conn,
                        transaction,
                        orderId,
                        $"Stock restored after cancellation of order {orderId}.",
                        ct);

                    await CancelPendingPaymentsForOrderAsync(
                        conn,
                        transaction,
                        orderId,
                        adminUserId,
                        $"Payment cancelled due to admin order cancellation: {trimmedReason}",
                        ct);
                }
                else if (string.Equals(normalizedNew, "Returned", StringComparison.OrdinalIgnoreCase))
                {
                    await RestoreStockForOrderAsync(
                        conn,
                        transaction,
                        orderId,
                        $"Stock restored after return of order {orderId}.",
                        ct);
                }

                const string updateSql = """
                    UPDATE dbo.Orders
                    SET Status = @NewStatus
                    WHERE OrderId = @OrderId;
                    """;

                await conn.ExecuteAsync(
                    new CommandDefinition(
                        updateSql,
                        new { NewStatus = normalizedNew, OrderId = orderId },
                        transaction: transaction,
                        cancellationToken: ct));

                const string auditSql = """
                    INSERT INTO dbo.OrderStatusAuditLogs
                        (OrderId, AdminUserId, CustomerUserId, OldStatus, NewStatus, Reason)
                    VALUES
                        (@OrderId, @AdminUserId, NULL, @OldStatus, @NewStatus, @Reason);
                    """;

                await conn.ExecuteAsync(
                    new CommandDefinition(
                        auditSql,
                        new
                        {
                            OrderId = orderId,
                            AdminUserId = adminUserId,
                            OldStatus = currentStatus,
                            NewStatus = normalizedNew,
                            Reason = trimmedReason
                        },
                        transaction: transaction,
                        cancellationToken: ct));

                return OrderStatusUpdateResult.Updated;
            },
            cancellationToken);
    }

    private sealed class OrderSnapshot
    {
        public long OrderId { get; init; }
        public string Status { get; init; } = string.Empty;
        public string PaymentStatus { get; init; } = string.Empty;
        public string PaymentMethod { get; init; } = string.Empty;
    }
}
