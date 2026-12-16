using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Enums;
using Ecommerce.Core.Interfaces;
using Ecommerce.Infrastructure_DAL_.Data;
using Microsoft.Data.SqlClient;

namespace Ecommerce.Infrastructure_DAL_.Repositories;

public class PaymentRepository : IPaymentRepository
{
    private readonly IDbConnectionFactory _connectionFactory;

    private static readonly IReadOnlyDictionary<string, HashSet<string>> AllowedTransitions =
        new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Pending"] = new(StringComparer.OrdinalIgnoreCase)
            {
                "Succeeded", "Failed", "Cancelled"
            },
            ["Failed"] = new(StringComparer.OrdinalIgnoreCase)
            {
                "Cancelled"
            },
            ["Succeeded"] = new(StringComparer.OrdinalIgnoreCase)
            {
                "Refunded"
            },
            ["Cancelled"] = new(StringComparer.OrdinalIgnoreCase),
            ["Refunded"] = new(StringComparer.OrdinalIgnoreCase)
        };

    public PaymentRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<Payment?> GetByIdAsync(long paymentId, CancellationToken cancellationToken = default)
    {
        if (paymentId <= 0)
            throw new ArgumentOutOfRangeException(nameof(paymentId));

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT PaymentId, OrderId, Provider, ProviderReference,
                   Amount, Status, PaidAt, ExpiresAt, CreatedAt
            FROM dbo.Payments
            WHERE PaymentId = @PaymentId;
            """;

        return await connection.QuerySingleOrDefaultAsync<Payment>(
            new CommandDefinition(sql, new { PaymentId = paymentId }, cancellationToken: cancellationToken));
    }

    public async Task<IEnumerable<Payment>> GetByOrderIdAsync(
        long orderId,
        CancellationToken cancellationToken = default)
    {
        if (orderId <= 0)
            throw new ArgumentOutOfRangeException(nameof(orderId));

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT PaymentId, OrderId, Provider, ProviderReference,
                   Amount, Status, PaidAt, ExpiresAt, CreatedAt
            FROM dbo.Payments
            WHERE OrderId = @OrderId
            ORDER BY CreatedAt DESC, PaymentId DESC;
            """;

        return await connection.QueryAsync<Payment>(
            new CommandDefinition(sql, new { OrderId = orderId }, cancellationToken: cancellationToken));
    }

    public async Task<Payment?> GetByTransactionReferenceAsync(
        string transactionReference,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(transactionReference);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT TOP (2)
                   PaymentId, OrderId, Provider, ProviderReference,
                   Amount, Status, PaidAt, ExpiresAt, CreatedAt
            FROM dbo.Payments
            WHERE ProviderReference = @ProviderReference
            ORDER BY CreatedAt DESC, PaymentId DESC;
            """;

        var matches = (await connection.QueryAsync<Payment>(
            new CommandDefinition(
                sql,
                new { ProviderReference = transactionReference.Trim() },
                cancellationToken: cancellationToken))).AsList();

        if (matches.Count > 1)
            throw new InvalidOperationException(
                "Transaction reference is ambiguous. Look it up using both Provider and ProviderReference.");

        return matches.SingleOrDefault();
    }

    public async Task<IEnumerable<Payment>> GetAllAsync(
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        var normalizedStatus = NormalizeOptionalStatusFilter(status);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        if (normalizedStatus is null)
        {
            const string unfilteredSql = """
                SELECT PaymentId, OrderId, Provider, ProviderReference,
                       Amount, Status, PaidAt, ExpiresAt, CreatedAt
                FROM dbo.Payments
                ORDER BY CreatedAt DESC, PaymentId DESC;
                """;

            return await connection.QueryAsync<Payment>(
                new CommandDefinition(unfilteredSql, cancellationToken: cancellationToken));
        }

        const string filteredSql = """
            SELECT PaymentId, OrderId, Provider, ProviderReference,
                   Amount, Status, PaidAt, ExpiresAt, CreatedAt
            FROM dbo.Payments
            WHERE Status = @Status
            ORDER BY CreatedAt DESC, PaymentId DESC;
            """;

        return await connection.QueryAsync<Payment>(
            new CommandDefinition(
                filteredSql,
                new { Status = normalizedStatus },
                cancellationToken: cancellationToken));
    }

    public async Task<(IReadOnlyList<Payment> Items, int TotalCount)> GetPagedAsync(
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
              FROM dbo.Payments;

              SELECT PaymentId, OrderId, Provider, ProviderReference,
                     Amount, Status, PaidAt, ExpiresAt, CreatedAt
              FROM dbo.Payments
              ORDER BY CreatedAt DESC, PaymentId DESC
              OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
              """
            : """
              SELECT COUNT(*)
              FROM dbo.Payments
              WHERE Status = @Status;

              SELECT PaymentId, OrderId, Provider, ProviderReference,
                     Amount, Status, PaidAt, ExpiresAt, CreatedAt
              FROM dbo.Payments
              WHERE Status = @Status
              ORDER BY CreatedAt DESC, PaymentId DESC
              OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
              """;

        using var grid = await connection.QueryMultipleAsync(
            new CommandDefinition(
                sql,
                new { Status = normalizedStatus, Offset = offset, PageSize = pageSize },
                cancellationToken: cancellationToken));

        int totalCount = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync<Payment>()).AsList();
        return (items, totalCount);
    }

    private static string? NormalizeOptionalStatusFilter(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
            return null;

        var trimmed = status.Trim();
        if (!IsKnownStatus(trimmed))
            throw new ArgumentException("Invalid payment status.", nameof(status));

        return NormalizeStatus(trimmed);
    }

    public Task<long> CreateAsync(Payment payment, CancellationToken cancellationToken = default) =>
        CreateInternalAsync(payment, replaceExpiredPending: false, cancellationToken);

    public Task<long> CreateRetryAsync(Payment payment, CancellationToken cancellationToken = default) =>
        CreateInternalAsync(payment, replaceExpiredPending: true, cancellationToken);

    private async Task<long> CreateInternalAsync(
        Payment payment,
        bool replaceExpiredPending,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(payment);

        if (payment.OrderId <= 0)
            throw new ArgumentOutOfRangeException(nameof(payment.OrderId));

        ArgumentException.ThrowIfNullOrWhiteSpace(payment.Provider);
        payment.Provider = payment.Provider.Trim();

        if (payment.Provider.Length > 50)
            throw new ArgumentException("Provider cannot exceed 50 characters.", nameof(payment));

        payment.ProviderReference = string.IsNullOrWhiteSpace(payment.ProviderReference)
            ? null
            : payment.ProviderReference.Trim();

        if (payment.ProviderReference?.Length > 200)
            throw new ArgumentException("Provider reference cannot exceed 200 characters.", nameof(payment));

        if (payment.Amount <= 0)
            throw new ArgumentOutOfRangeException(
                nameof(payment.Amount), "Payment amount must be greater than zero.");

        payment.Status = "Pending";
        payment.PaidAt = null;

        using var connection = _connectionFactory.CreateConnection();

        try
        {
            return await DbTransactionHelper.ExecuteAsync(
                connection,
                async (conn, transaction, ct) =>
                {
                    const string orderSql = """
                        SELECT OrderId, Status, PaymentStatus, PaymentMethod, TotalAmount
                        FROM dbo.Orders WITH (UPDLOCK, HOLDLOCK)
                        WHERE OrderId = @OrderId;
                        """;

                    var order = await conn.QuerySingleOrDefaultAsync<OrderPaymentCreationSnapshot>(
                        new CommandDefinition(orderSql, new { payment.OrderId }, transaction: transaction, cancellationToken: ct));

                    if (order is null)
                        throw new InvalidOperationException("Order was not found.");

                    EnsureOrderCanAcceptPayment(order.Status, order.PaymentStatus);

                    var isCodOrder = Order.IsCashOnDelivery(order.PaymentMethod);
                    var isCodProvider = string.Equals(
                        payment.Provider,
                        Order.CashOnDeliveryMethod,
                        StringComparison.OrdinalIgnoreCase);

                    if (isCodOrder && !isCodProvider)
                        throw new InvalidOperationException(
                            "Online payment cannot be initiated for a Cash on Delivery order.");

                    if (!isCodOrder && isCodProvider)
                        throw new InvalidOperationException(
                            "Cash on Delivery payment cannot be created for an online payment order.");

                    if (isCodProvider)
                    {
                        payment.Provider = Order.CashOnDeliveryMethod;
                        payment.ProviderReference = null;
                        payment.ExpiresAt = null;
                    }
                    else if (payment.ExpiresAt.HasValue)
                    {
                        payment.ExpiresAt = NormalizeUtc(payment.ExpiresAt.Value);
                    }

                    if (order.TotalAmount <= 0 || payment.Amount != order.TotalAmount)
                        throw new InvalidOperationException("Payment amount does not match the order total.");

                    const string pendingPaymentSql = """
                        SELECT PaymentId, Provider, ExpiresAt
                        FROM dbo.Payments WITH (UPDLOCK, HOLDLOCK)
                        WHERE OrderId = @OrderId
                          AND Status = 'Pending';
                        """;

                    var pendingPayments = (await conn.QueryAsync<PendingPaymentSnapshot>(
                        new CommandDefinition(pendingPaymentSql, new { payment.OrderId }, transaction: transaction, cancellationToken: ct))).AsList();

                    if (pendingPayments.Count > 0)
                    {
                        var utcNow = DateTime.UtcNow;

                        foreach (var pending in pendingPayments)
                        {
                            var isPendingOnlineExpired =
                                replaceExpiredPending &&
                                !string.Equals(pending.Provider, Order.CashOnDeliveryMethod, StringComparison.OrdinalIgnoreCase) &&
                                pending.ExpiresAt.HasValue &&
                                NormalizeUtc(pending.ExpiresAt.Value) <= utcNow;

                            if (!isPendingOnlineExpired)
                                throw new InvalidOperationException("This order already has an active pending payment.");

                            const string expirePendingSql = """
                                UPDATE dbo.Payments
                                SET Status = 'Cancelled'
                                WHERE PaymentId = @PaymentId
                                  AND Status = 'Pending';

                                INSERT INTO dbo.PaymentStatusAuditLogs
                                    (PaymentId, AdminUserId, OldStatus, NewStatus,
                                     TransactionReference, Reason, ChangedAt)
                                VALUES
                                    (@PaymentId, NULL, 'Pending', 'Cancelled',
                                     NULL, @Reason, SYSUTCDATETIME());
                                """;

                            await conn.ExecuteAsync(
                                new CommandDefinition(
                                    expirePendingSql,
                                    new
                                    {
                                        pending.PaymentId,
                                        Reason = "Expired pending online payment attempt closed prior to retry."
                                    },
                                    transaction: transaction,
                                    cancellationToken: ct));
                        }
                    }

                    const string insertSql = """
                        INSERT INTO dbo.Payments
                            (OrderId, Provider, ProviderReference, Amount, Status, PaidAt, ExpiresAt)
                        VALUES
                            (@OrderId, @Provider, @ProviderReference, @Amount, 'Pending', NULL, @ExpiresAt);

                        SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
                        """;

                    return await conn.ExecuteScalarAsync<long>(
                        new CommandDefinition(insertSql, payment, transaction: transaction, cancellationToken: ct));
                },
                cancellationToken);
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new InvalidOperationException(
                "A conflicting payment already exists for this order or transaction reference.", ex);
        }
    }

    public async Task<bool> UpdateStatusAsync(
        long paymentId,
        string newStatus,
        string? transactionReference = null,
        CancellationToken cancellationToken = default)
    {
        ValidateStatusUpdateArguments(paymentId, newStatus, transactionReference);

        var result = await ApplyStatusUpdateAsync(
            paymentId,
            NormalizeStatus(newStatus),
            NormalizeReference(transactionReference),
            adminUserId: null,
            reason: null,
            origin: UpdateOrigin.ProviderCallback,
            cancellationToken: cancellationToken);

        return result != PaymentStatusUpdateResult.NotFound;
    }

    public async Task<PaymentStatusUpdateResult> AdminUpdateStatusAsync(
        long paymentId,
        string newStatus,
        string? transactionReference,
        long adminUserId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        ValidateStatusUpdateArguments(paymentId, newStatus, transactionReference);

        if (adminUserId <= 0)
            throw new ArgumentOutOfRangeException(nameof(adminUserId));

        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        reason = reason.Trim();

        if (reason.Length > 500)
            throw new ArgumentException("Reason cannot exceed 500 characters.", nameof(reason));

        return await ApplyStatusUpdateAsync(
            paymentId,
            NormalizeStatus(newStatus),
            NormalizeReference(transactionReference),
            adminUserId,
            reason,
            origin: UpdateOrigin.AdminUpdate,
            cancellationToken: cancellationToken);
    }

    public async Task<PaymentStatusUpdateResult> CollectCodPaymentAsync(
        long orderId,
        long adminUserId,
        string reason,
        string? collectionReference = null,
        CancellationToken cancellationToken = default)
    {
        if (orderId <= 0)
            throw new ArgumentOutOfRangeException(nameof(orderId));

        if (adminUserId <= 0)
            throw new ArgumentOutOfRangeException(nameof(adminUserId));

        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        reason = reason.Trim();

        if (reason.Length > 500)
            throw new ArgumentException("Reason cannot exceed 500 characters.", nameof(reason));

        var normalizedRef = NormalizeReference(collectionReference);
        if (normalizedRef?.Length > 200)
            throw new ArgumentException(
                "Collection reference cannot exceed 200 characters.",
                nameof(collectionReference));

        using var connection = _connectionFactory.CreateConnection();

        return await DbTransactionHelper.ExecuteAsync(
            connection,
            async (conn, transaction, ct) =>
            {
                const string orderSql = """
                    SELECT OrderId, Status AS OrderStatus, PaymentStatus AS OrderPaymentStatus,
                           PaymentMethod, TotalAmount
                    FROM dbo.Orders WITH (UPDLOCK, HOLDLOCK)
                    WHERE OrderId = @OrderId;
                    """;

                var order = await conn.QuerySingleOrDefaultAsync<OrderPaymentStatusSnapshot>(
                    new CommandDefinition(orderSql, new { OrderId = orderId }, transaction: transaction, cancellationToken: ct));

                if (order is null)
                    return PaymentStatusUpdateResult.NotFound;

                if (!Order.IsCashOnDelivery(order.PaymentMethod))
                    return PaymentStatusUpdateResult.IncompatiblePaymentMethod;

                if (string.Equals(order.OrderStatus, "Cancelled", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(order.OrderStatus, "Returned", StringComparison.OrdinalIgnoreCase))
                    return PaymentStatusUpdateResult.InvalidState;

                if (string.Equals(order.OrderPaymentStatus, "Refunded", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(order.OrderPaymentStatus, "PartiallyRefunded", StringComparison.OrdinalIgnoreCase))
                    return PaymentStatusUpdateResult.InvalidState;

                const string paymentSql = """
                    SELECT TOP (1)
                           PaymentId, OrderId, Provider, ProviderReference, Status, Amount, ExpiresAt
                    FROM dbo.Payments WITH (UPDLOCK, HOLDLOCK)
                    WHERE OrderId = @OrderId
                      AND Provider = 'CashOnDelivery'
                    ORDER BY CreatedAt DESC, PaymentId DESC;
                    """;

                var payment = await conn.QuerySingleOrDefaultAsync<PaymentStatusSnapshot>(
                    new CommandDefinition(paymentSql, new { OrderId = orderId }, transaction: transaction, cancellationToken: ct));

                if (payment is null)
                    return PaymentStatusUpdateResult.NotFound;

                if (string.Equals(order.OrderPaymentStatus, "Paid", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(payment.Status, "Succeeded", StringComparison.OrdinalIgnoreCase))
                    return PaymentStatusUpdateResult.AlreadyPaid;

                if (!string.Equals(payment.Status, "Pending", StringComparison.OrdinalIgnoreCase))
                    return PaymentStatusUpdateResult.InvalidState;

                if (order.TotalAmount <= 0 || payment.Amount != order.TotalAmount)
                    throw new InvalidOperationException("COD payment amount does not match the order total.");

                const string updatePaymentSql = """
                    UPDATE dbo.Payments
                    SET Status = 'Succeeded',
                        PaidAt = COALESCE(PaidAt, SYSUTCDATETIME())
                    WHERE PaymentId = @PaymentId
                      AND Status = 'Pending';
                    """;

                var affectedPayments = await conn.ExecuteAsync(
                    new CommandDefinition(updatePaymentSql, new { payment.PaymentId }, transaction: transaction, cancellationToken: ct));

                if (affectedPayments != 1)
                    throw new InvalidOperationException("COD payment status could not be updated.");

                const string updateOrderSql = """
                    UPDATE dbo.Orders
                    SET PaymentStatus = 'Paid'
                    WHERE OrderId = @OrderId
                      AND PaymentStatus <> 'Paid';
                    """;

                var affectedOrders = await conn.ExecuteAsync(
                    new CommandDefinition(updateOrderSql, new { OrderId = orderId }, transaction: transaction, cancellationToken: ct));

                if (affectedOrders != 1)
                    throw new InvalidOperationException("Order payment status could not be updated.");

                const string insertAuditSql = """
                    INSERT INTO dbo.PaymentStatusAuditLogs
                        (PaymentId, AdminUserId, OldStatus, NewStatus,
                         TransactionReference, Reason, ChangedAt)
                    VALUES
                        (@PaymentId, @AdminUserId, @OldStatus, 'Succeeded',
                         @TransactionReference, @Reason, SYSUTCDATETIME());
                    """;

                await conn.ExecuteAsync(
                    new CommandDefinition(
                        insertAuditSql,
                        new
                        {
                            payment.PaymentId,
                            AdminUserId = adminUserId,
                            OldStatus = payment.Status,
                            TransactionReference = normalizedRef,
                            Reason = reason
                        },
                        transaction: transaction,
                        cancellationToken: ct));

                return PaymentStatusUpdateResult.Updated;
            },
            cancellationToken);
    }

    public async Task<IReadOnlyList<long>> GetExpiredPendingOnlinePaymentIdsAsync(
        int batchSize,
        CancellationToken cancellationToken = default)
    {
        if (batchSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(batchSize));

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT TOP (@BatchSize) p.PaymentId
            FROM dbo.Payments AS p WITH (READPAST)
            INNER JOIN dbo.Orders AS o
                ON o.OrderId = p.OrderId
            WHERE p.Status = 'Pending'
              AND p.ExpiresAt IS NOT NULL
              AND p.ExpiresAt <= SYSUTCDATETIME()
              AND p.Provider <> 'CashOnDelivery'
              AND o.PaymentMethod <> 'CashOnDelivery'
            ORDER BY p.ExpiresAt ASC, p.PaymentId ASC;
            """;

        var command = new CommandDefinition(
            sql,
            new { BatchSize = batchSize },
            cancellationToken: cancellationToken);

        var ids = await connection.QueryAsync<long>(command);
        return ids.AsList();
    }

    public async Task<T> ExecuteWithRefundLockAsync<T>(
        long paymentId,
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default)
    {
        if (paymentId <= 0)
            throw new ArgumentOutOfRangeException(nameof(paymentId));

        ArgumentNullException.ThrowIfNull(operation);

        using var connection = _connectionFactory.CreateConnection();

        return await DbTransactionHelper.ExecuteAsync(
            connection,
            async (conn, transaction, ct) =>
            {
                const string lockSql = """
                    DECLARE @lockResult INT;
                    EXEC @lockResult = sp_getapplock
                        @Resource = @ResourceName,
                        @LockMode = N'Exclusive',
                        @LockOwner = N'Transaction',
                        @LockTimeout = 10000;
                    SELECT @lockResult;
                    """;

                var lockResult = await conn.ExecuteScalarAsync<int>(
                    new CommandDefinition(
                        lockSql,
                        new { ResourceName = $"PaymentRefund:{paymentId}" },
                        transaction: transaction,
                        cancellationToken: ct));

                if (lockResult < 0)
                    throw new InvalidOperationException("A refund is already in progress for this payment.");

                return await operation(ct);
            },
            cancellationToken);
    }

    public async Task<PaymentStatusUpdateResult> ExpirePaymentAsync(
        long paymentId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        if (paymentId <= 0)
            throw new ArgumentOutOfRangeException(nameof(paymentId));

        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        reason = reason.Trim();

        if (reason.Length > 500)
            throw new ArgumentException("Reason cannot exceed 500 characters.", nameof(reason));

        return await ApplyStatusUpdateAsync(
            paymentId,
            newStatus: "Cancelled",
            normalizedReference: null,
            adminUserId: null,
            reason: reason,
            origin: UpdateOrigin.SystemExpiration,
            cancellationToken: cancellationToken);
    }

    private async Task<PaymentStatusUpdateResult> ApplyStatusUpdateAsync(
        long paymentId,
        string newStatus,
        string? normalizedReference,
        long? adminUserId,
        string? reason,
        UpdateOrigin origin,
        CancellationToken cancellationToken)
    {
        using var connection = _connectionFactory.CreateConnection();

        try
        {
            return await DbTransactionHelper.ExecuteAsync(
                connection,
                async (conn, transaction, ct) =>
                {
                    const string findOrderIdSql = """
                        SELECT OrderId
                        FROM dbo.Payments
                        WHERE PaymentId = @PaymentId;
                        """;

                    var orderId = await conn.QuerySingleOrDefaultAsync<long?>(
                        new CommandDefinition(findOrderIdSql, new { PaymentId = paymentId }, transaction: transaction, cancellationToken: ct));

                    if (!orderId.HasValue)
                        return PaymentStatusUpdateResult.NotFound;

                    const string orderSql = """
                        SELECT OrderId, Status AS OrderStatus, PaymentStatus AS OrderPaymentStatus,
                               PaymentMethod, TotalAmount
                        FROM dbo.Orders WITH (UPDLOCK, HOLDLOCK)
                        WHERE OrderId = @OrderId;
                        """;

                    var order = await conn.QuerySingleOrDefaultAsync<OrderPaymentStatusSnapshot>(
                        new CommandDefinition(orderSql, new { OrderId = orderId.Value }, transaction: transaction, cancellationToken: ct));

                    if (order is null)
                        throw new InvalidOperationException("The order associated with this payment was not found.");

                    const string paymentSql = """
                        SELECT PaymentId, OrderId, Provider, ProviderReference, Status, Amount, ExpiresAt
                        FROM dbo.Payments WITH (UPDLOCK, HOLDLOCK)
                        WHERE PaymentId = @PaymentId AND OrderId = @OrderId;
                        """;

                    var payment = await conn.QuerySingleOrDefaultAsync<PaymentStatusSnapshot>(
                        new CommandDefinition(
                            paymentSql,
                            new { PaymentId = paymentId, OrderId = orderId.Value },
                            transaction: transaction,
                            cancellationToken: ct));

                    if (payment is null)
                        return PaymentStatusUpdateResult.NotFound;

                    var isCodPayment = Order.IsCashOnDelivery(order.PaymentMethod) ||
                                       string.Equals(payment.Provider, Order.CashOnDeliveryMethod, StringComparison.OrdinalIgnoreCase);

                    if (origin == UpdateOrigin.ProviderCallback && isCodPayment)
                        throw new InvalidOperationException(
                            "Cash on Delivery payments cannot be modified through online provider callbacks.");

                    if (origin == UpdateOrigin.SystemExpiration)
                    {
                        if (isCodPayment)
                            throw new InvalidOperationException("Cash on Delivery payments cannot be expired.");

                        if (payment.ExpiresAt.HasValue && NormalizeUtc(payment.ExpiresAt.Value) > DateTime.UtcNow)
                            throw new InvalidOperationException("Cannot expire a payment before its expiration timestamp.");
                    }

                    if (normalizedReference is not null)
                    {
                        const string duplicateReferenceSql = """
                            SELECT TOP (1) PaymentId
                            FROM dbo.Payments WITH (UPDLOCK, HOLDLOCK)
                            WHERE Provider = @Provider
                              AND ProviderReference = @ProviderReference
                              AND PaymentId <> @PaymentId;
                            """;

                        var duplicatePaymentId = await conn.QuerySingleOrDefaultAsync<long?>(
                            new CommandDefinition(
                                duplicateReferenceSql,
                                new
                                {
                                    payment.Provider,
                                    ProviderReference = normalizedReference,
                                    PaymentId = paymentId
                                },
                                transaction: transaction,
                                cancellationToken: ct));

                        if (duplicatePaymentId.HasValue)
                            throw new InvalidOperationException(
                                "Transaction reference is already associated with another payment.");
                    }

                    if (string.Equals(payment.Status, newStatus, StringComparison.OrdinalIgnoreCase))
                    {
                        if (normalizedReference is not null &&
                            payment.ProviderReference is not null &&
                            !string.Equals(payment.ProviderReference, normalizedReference,
                                StringComparison.OrdinalIgnoreCase))
                        {
                            throw new InvalidOperationException(
                                "Payment has already been finalized with a different transaction reference.");
                        }

                        if (normalizedReference is not null && payment.ProviderReference is null)
                        {
                            const string attachReferenceSql = """
                                UPDATE dbo.Payments
                                SET ProviderReference = @ProviderReference
                                WHERE PaymentId = @PaymentId
                                  AND ProviderReference IS NULL;
                                """;

                            await conn.ExecuteAsync(
                                new CommandDefinition(
                                    attachReferenceSql,
                                    new { PaymentId = paymentId, ProviderReference = normalizedReference },
                                    transaction: transaction,
                                    cancellationToken: ct));
                        }

                        return PaymentStatusUpdateResult.NoChange;
                    }

                    if (!AllowedTransitions.TryGetValue(payment.Status, out var allowed) ||
                        !allowed.Contains(newStatus))
                    {
                        throw new InvalidOperationException(
                            $"Payment cannot transition from '{payment.Status}' to '{newStatus}'.");
                    }

                    if (string.Equals(newStatus, "Succeeded", StringComparison.OrdinalIgnoreCase))
                    {
                        EnsureOrderCanBeMarkedPaid(order.OrderStatus, order.OrderPaymentStatus);

                        const string succeededPaymentSql = """
                            SELECT TOP (1) PaymentId
                            FROM dbo.Payments WITH (UPDLOCK, HOLDLOCK)
                            WHERE OrderId = @OrderId
                              AND Status = 'Succeeded'
                              AND PaymentId <> @PaymentId;
                            """;

                        var succeededPaymentId = await conn.QuerySingleOrDefaultAsync<long?>(
                            new CommandDefinition(
                                succeededPaymentSql,
                                new { OrderId = payment.OrderId, PaymentId = paymentId },
                                transaction: transaction,
                                cancellationToken: ct));

                        if (succeededPaymentId.HasValue)
                            throw new InvalidOperationException(
                                "Another payment has already succeeded for this order.");
                    }

                    const string updatePaymentSql = """
                        UPDATE dbo.Payments
                        SET Status = @NewStatus,
                            ProviderReference = COALESCE(@ProviderReference, ProviderReference),
                            PaidAt = CASE
                                WHEN @NewStatus = 'Succeeded' THEN COALESCE(PaidAt, SYSUTCDATETIME())
                                ELSE PaidAt
                            END
                        WHERE PaymentId = @PaymentId;
                        """;

                    var affectedPayments = await conn.ExecuteAsync(
                        new CommandDefinition(
                            updatePaymentSql,
                            new
                            {
                                PaymentId = paymentId,
                                NewStatus = newStatus,
                                ProviderReference = normalizedReference
                            },
                            transaction: transaction,
                            cancellationToken: ct));

                    if (affectedPayments != 1)
                        throw new InvalidOperationException("Payment status could not be updated.");

                    var targetOrderPaymentStatus = ResolveOrderPaymentStatus(
                        newStatus, order.OrderPaymentStatus);

                    if (!string.Equals(targetOrderPaymentStatus, order.OrderPaymentStatus,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        const string updateOrderSql = """
                            UPDATE dbo.Orders
                            SET PaymentStatus = @PaymentStatus
                            WHERE OrderId = @OrderId;
                            """;

                        var affectedOrders = await conn.ExecuteAsync(
                            new CommandDefinition(
                                updateOrderSql,
                                new
                                {
                                    OrderId = order.OrderId,
                                    PaymentStatus = targetOrderPaymentStatus
                                },
                                transaction: transaction,
                                cancellationToken: ct));

                        if (affectedOrders != 1)
                            throw new InvalidOperationException("Order payment status could not be updated.");
                    }

                    if (adminUserId.HasValue || !string.IsNullOrWhiteSpace(reason))
                    {
                        const string insertAuditSql = """
                            INSERT INTO dbo.PaymentStatusAuditLogs
                                (PaymentId, AdminUserId, OldStatus, NewStatus,
                                 TransactionReference, Reason, ChangedAt)
                            VALUES
                                (@PaymentId, @AdminUserId, @OldStatus, @NewStatus,
                                 @TransactionReference, @Reason, SYSUTCDATETIME());
                            """;

                        await conn.ExecuteAsync(
                            new CommandDefinition(
                                insertAuditSql,
                                new
                                {
                                    PaymentId = paymentId,
                                    AdminUserId = adminUserId,
                                    OldStatus = payment.Status,
                                    NewStatus = newStatus,
                                    TransactionReference = normalizedReference,
                                    Reason = reason ?? "Status update"
                                },
                                transaction: transaction,
                                cancellationToken: ct));
                    }

                    return PaymentStatusUpdateResult.Updated;
                },
                cancellationToken);
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new InvalidOperationException(
                "A duplicate payment transaction reference or active payment was detected.", ex);
        }
    }

    private static void EnsureOrderCanAcceptPayment(string orderStatus, string orderPaymentStatus)
    {
        if (string.Equals(orderStatus, "Cancelled", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Cannot create a payment for a cancelled order.");

        if (string.Equals(orderPaymentStatus, "Paid", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(orderPaymentStatus, "Refunded", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(orderPaymentStatus, "PartiallyRefunded", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("This order cannot accept another payment.");
        }
    }

    private static void EnsureOrderCanBeMarkedPaid(string orderStatus, string orderPaymentStatus)
    {
        if (string.Equals(orderStatus, "Cancelled", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Cannot mark a cancelled order as paid.");

        if (string.Equals(orderPaymentStatus, "Paid", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("This order has already been paid by another payment.");

        if (string.Equals(orderPaymentStatus, "Refunded", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(orderPaymentStatus, "PartiallyRefunded", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Cannot mark a refunded order as paid.");
        }
    }

    private static void ValidateStatusUpdateArguments(
        long paymentId, string newStatus, string? transactionReference)
    {
        if (paymentId <= 0)
            throw new ArgumentOutOfRangeException(nameof(paymentId));

        ArgumentException.ThrowIfNullOrWhiteSpace(newStatus);
        var normalizedStatus = NormalizeStatus(newStatus);

        if (!IsKnownStatus(normalizedStatus))
            throw new ArgumentException("Invalid payment status.", nameof(newStatus));

        var normalizedReference = NormalizeReference(transactionReference);
        if (normalizedReference?.Length > 200)
            throw new ArgumentException(
                "Transaction reference cannot exceed 200 characters.",
                nameof(transactionReference));
    }

    private static string? NormalizeReference(string? reference) =>
        string.IsNullOrWhiteSpace(reference) ? null : reference.Trim();

    private static bool IsKnownStatus(string status) =>
        status.Equals("Pending", StringComparison.OrdinalIgnoreCase) ||
        status.Equals("Succeeded", StringComparison.OrdinalIgnoreCase) ||
        status.Equals("Failed", StringComparison.OrdinalIgnoreCase) ||
        status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase) ||
        status.Equals("Refunded", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeStatus(string status)
    {
        var normalized = status.Trim();

        return normalized.ToLowerInvariant() switch
        {
            "pending" => "Pending",
            "succeeded" => "Succeeded",
            "failed" => "Failed",
            "cancelled" => "Cancelled",
            "refunded" => "Refunded",
            _ => normalized
        };
    }

    private static string ResolveOrderPaymentStatus(
        string newPaymentStatus,
        string currentOrderPaymentStatus)
    {
        if (string.Equals(newPaymentStatus, "Succeeded", StringComparison.OrdinalIgnoreCase))
            return "Paid";

        if (string.Equals(newPaymentStatus, "Refunded", StringComparison.OrdinalIgnoreCase))
            return "Refunded";

        if (string.Equals(newPaymentStatus, "Failed", StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(currentOrderPaymentStatus, "Paid", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(currentOrderPaymentStatus, "Refunded", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(currentOrderPaymentStatus, "PartiallyRefunded", StringComparison.OrdinalIgnoreCase))
            {
                return currentOrderPaymentStatus;
            }

            return "Failed";
        }

        return currentOrderPaymentStatus;
    }

    private static DateTime NormalizeUtc(DateTime value) =>
        value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };

    private enum UpdateOrigin
    {
        ProviderCallback,
        AdminUpdate,
        SystemExpiration
    }

    private sealed class PaymentStatusSnapshot
    {
        public long PaymentId { get; set; }
        public long OrderId { get; set; }
        public string Provider { get; set; } = string.Empty;
        public string? ProviderReference { get; set; }
        public string Status { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public DateTime? ExpiresAt { get; set; }
    }

    private sealed class OrderPaymentStatusSnapshot
    {
        public long OrderId { get; set; }
        public string OrderStatus { get; set; } = string.Empty;
        public string OrderPaymentStatus { get; set; } = string.Empty;
        public string PaymentMethod { get; set; } = string.Empty;
        public decimal TotalAmount { get; set; }
    }

    private sealed class OrderPaymentCreationSnapshot
    {
        public long OrderId { get; set; }
        public string Status { get; set; } = string.Empty;
        public string PaymentStatus { get; set; } = string.Empty;
        public string PaymentMethod { get; set; } = string.Empty;
        public decimal TotalAmount { get; set; }
    }

    private sealed class PendingPaymentSnapshot
    {
        public long PaymentId { get; set; }
        public string Provider { get; set; } = string.Empty;
        public DateTime? ExpiresAt { get; set; }
    }
}
