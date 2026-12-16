using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Application_BAL_.DTOs.Common;
using Ecommerce.Application_BAL_.DTOs.Payments;
using Ecommerce.Application_BAL_.Helpers;
using Ecommerce.Application_BAL_.Interfaces;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Enums;
using Ecommerce.Core.Exceptions;
using Ecommerce.Core.Interfaces;
using Ecommerce.Core.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Ecommerce.Application_BAL_.Services;

public class PaymentService : IPaymentService
{
    private static readonly IReadOnlyDictionary<string, HashSet<string>> CompatibleOnlineProviders =
        new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Card"]         = new(StringComparer.OrdinalIgnoreCase) { "Simulator", "Card", "Stripe" },
            ["Wallet"]       = new(StringComparer.OrdinalIgnoreCase) { "Simulator", "Wallet", "PayPal", "ApplePay", "GooglePay" },
            ["BankTransfer"] = new(StringComparer.OrdinalIgnoreCase) { "Simulator", "BankTransfer" }
        };

    private readonly IPaymentRepository _paymentRepository;
    private readonly IOrderRepository _orderRepository;
    private readonly IPaymentStatusAuditRepository _auditRepository;
    private readonly IPaymentProvider _paymentProvider;
    private readonly PaymentExpirationOptions _expirationOptions;
    private readonly ILogger<PaymentService> _logger;

    public PaymentService(
        IPaymentRepository paymentRepository,
        IOrderRepository orderRepository,
        IPaymentStatusAuditRepository auditRepository,
        IPaymentProvider paymentProvider,
        IOptions<PaymentExpirationOptions> expirationOptions,
        ILogger<PaymentService>? logger = null)
    {
        _paymentRepository = paymentRepository;
        _orderRepository = orderRepository;
        _auditRepository = auditRepository;
        _paymentProvider = paymentProvider;
        _expirationOptions = (expirationOptions ?? throw new ArgumentNullException(nameof(expirationOptions))).Value;
        _logger = logger ?? NullLogger<PaymentService>.Instance;
    }

    public async Task<PaymentDto?> GetMyPaymentByIdAsync(
        long paymentId,
        long userId,
        CancellationToken cancellationToken = default)
    {
        ValidateId(paymentId, nameof(paymentId));
        ValidateId(userId, nameof(userId));

        var payment = await _paymentRepository.GetByIdAsync(paymentId, cancellationToken);

        if (payment is null)
            return null;

        var order = await _orderRepository.GetByIdAsync(payment.OrderId, cancellationToken);

        if (order is null || order.UserId != userId)
            return null;

        return MapToDto(payment);
    }

    public async Task<IEnumerable<PaymentDto>> GetMyPaymentsByOrderIdAsync(
        long orderId,
        long userId,
        CancellationToken cancellationToken = default)
    {
        ValidateId(orderId, nameof(orderId));
        ValidateId(userId, nameof(userId));

        var order = await _orderRepository.GetByIdAsync(orderId, cancellationToken);

        if (order is null || order.UserId != userId)
            throw new KeyNotFoundException($"Order with ID {orderId} was not found.");

        var payments = await _paymentRepository.GetByOrderIdAsync(orderId, cancellationToken);

        return payments.Select(MapToDto);
    }

    public async Task<IEnumerable<PaymentDto>> GetAllAsync(
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        var payments = await _paymentRepository.GetAllAsync(status, cancellationToken);
        return payments.Select(MapToDto);
    }

    public async Task<PagedResult<PaymentDto>> GetPagedAsync(
        string? status = null,
        int pageNumber = PaginationHelper.DefaultPageNumber,
        int pageSize = PaginationHelper.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        PaginationHelper.Validate(pageNumber, pageSize);

        var (items, totalCount) = await _paymentRepository.GetPagedAsync(
            status, pageNumber, pageSize, cancellationToken);
        return PaginationHelper.ToPagedResult(items.Select(MapToDto).ToList(), totalCount, pageNumber, pageSize);
    }

    public Task<InitiatePaymentResult> InitiatePaymentAsync(
        long orderId,
        long userId,
        CreatePaymentDto dto,
        CancellationToken cancellationToken = default) =>
        CreateOnlinePaymentAttemptAsync(orderId, userId, dto, isRetry: false, cancellationToken);

    public Task<InitiatePaymentResult> RetryPaymentAsync(
        long orderId,
        long userId,
        CreatePaymentDto dto,
        CancellationToken cancellationToken = default) =>
        CreateOnlinePaymentAttemptAsync(orderId, userId, dto, isRetry: true, cancellationToken);

    private async Task<InitiatePaymentResult> CreateOnlinePaymentAttemptAsync(
        long orderId,
        long userId,
        CreatePaymentDto dto,
        bool isRetry,
        CancellationToken cancellationToken)
    {
        ValidateId(orderId, nameof(orderId));
        ValidateId(userId, nameof(userId));

        ArgumentNullException.ThrowIfNull(dto);

        var provider = dto.Provider?.Trim();

        if (string.IsNullOrWhiteSpace(provider))
            throw new ArgumentException("Payment provider is required.");

        if (provider.Length > 50)
            throw new ArgumentException("Payment provider cannot exceed 50 characters.");

        var order = await _orderRepository.GetByIdAsync(orderId, cancellationToken);

        if (order is null)
            throw new NotFoundException($"Order {orderId} was not found.");

        if (order.UserId != userId)
            throw new ForbiddenException("You are not allowed to pay for this order.");

        if (string.Equals(order.Status, "Cancelled", StringComparison.OrdinalIgnoreCase))
            throw new ConflictException("Cannot pay for a cancelled order.");

        if (string.Equals(order.PaymentStatus, "Paid", StringComparison.OrdinalIgnoreCase))
            throw new ConflictException("This order has already been paid.");

        if (string.Equals(order.PaymentStatus, "Refunded", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(order.PaymentStatus, "PartiallyRefunded", StringComparison.OrdinalIgnoreCase))
            throw new ConflictException("This order has already been refunded.");

        if (Order.IsCashOnDelivery(order.PaymentMethod))
            throw new ConflictException("Online payment cannot be initiated for a Cash on Delivery order.");

        if (!IsProviderCompatible(order.PaymentMethod, provider))
            throw new ConflictException(
                $"Payment provider '{provider}' is not compatible with order payment method '{order.PaymentMethod}'.");

        if (order.TotalAmount <= 0)
            throw new ValidationException("Order amount must be greater than zero.");

        var expiresAtUtc = _expirationOptions.CalculateExpiresAtUtc(order.PaymentMethod, DateTime.UtcNow);

        var session = await _paymentProvider.CreateSessionAsync(
            orderId,
            order.TotalAmount,
            currency: "USD",
            cancellationToken: cancellationToken);

        if (!session.Success)
        {
            _logger.LogError(
                "Payment provider '{Provider}' failed to create session for order {OrderId}. Provider error: {ProviderError}",
                provider,
                orderId,
                session.ErrorMessage);

            throw new PaymentProviderException(
                "Payment provider session creation failed.",
                session.ErrorMessage);
        }

        var payment = new Payment
        {
            OrderId = orderId,
            Provider = provider,
            ProviderReference = session.ProviderSessionId,
            Amount = order.TotalAmount,
            Status = "Pending",
            PaidAt = null,
            ExpiresAt = expiresAtUtc
        };

        var paymentId = isRetry
            ? await _paymentRepository.CreateRetryAsync(payment, cancellationToken)
            : await _paymentRepository.CreateAsync(payment, cancellationToken);

        _logger.LogInformation(
            "{Action} payment attempt {PaymentId} for order {OrderId} (Method={PaymentMethod}, Provider={Provider}, ExpiresAtUtc={ExpiresAtUtc}).",
            isRetry ? "Retried" : "Initiated",
            paymentId,
            orderId,
            order.PaymentMethod,
            provider,
            expiresAtUtc);

        return new InitiatePaymentResult
        {
            PaymentId = paymentId,
            CheckoutUrl = session.CheckoutUrl,
            ProviderSessionId = session.ProviderSessionId,
            ExpiresAt = expiresAtUtc
        };
    }

    private bool IsProviderCompatible(string orderPaymentMethod, string requestedProvider)
    {
        if (string.Equals(requestedProvider, Order.CashOnDeliveryMethod, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(requestedProvider, "COD", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.Equals(requestedProvider, _paymentProvider.ProviderName, StringComparison.OrdinalIgnoreCase))
            return Order.IsOnlinePaymentMethod(orderPaymentMethod);

        return CompatibleOnlineProviders.TryGetValue(orderPaymentMethod, out var allowed) &&
               allowed.Contains(requestedProvider);
    }

    public async Task<bool> HandleVerifiedCallbackAsync(
        long paymentId,
        string newStatus,
        string? transactionReference = null,
        CancellationToken cancellationToken = default)
    {
        ValidateId(paymentId, nameof(paymentId));

        if (string.IsNullOrWhiteSpace(newStatus))
            throw new ArgumentException("Payment status is required.");

        var allowedCallbackStatuses = new[]
        {
            "Succeeded",
            "Failed",
            "Cancelled",
            "Refunded"
        };

        var normalizedStatus = allowedCallbackStatuses.FirstOrDefault(
            status => status.Equals(newStatus.Trim(), StringComparison.OrdinalIgnoreCase));

        if (normalizedStatus is null)
            throw new ArgumentException("Invalid payment status.");

        return await _paymentRepository.UpdateStatusAsync(
            paymentId,
            normalizedStatus,
            transactionReference,
            cancellationToken);
    }

    public Task<bool> ProcessWebhookAsync(
        string payload,
        string signature,
        CancellationToken cancellationToken = default) =>
        ProcessWebhookAsync(payload, signature, timestampHeader: null, cancellationToken);

    public async Task<bool> ProcessWebhookAsync(
        string payload,
        string signature,
        string? timestampHeader,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(payload))
            throw new ArgumentException("Webhook payload cannot be empty.");

        if (string.IsNullOrWhiteSpace(signature))
            throw new ArgumentException("Webhook signature header is required.");

        var verification = await _paymentProvider.VerifyNotificationAsync(
            payload,
            signature,
            timestampHeader,
            cancellationToken);

        if (!verification.IsVerified)
            throw new UnauthorizedException(
                verification.ErrorMessage ?? "Webhook signature verification failed.");

        long paymentId;
        if (verification.PaymentId.HasValue)
        {
            paymentId = verification.PaymentId.Value;
        }
        else if (!string.IsNullOrWhiteSpace(verification.ProviderReference))
        {
            var payment = await _paymentRepository.GetByTransactionReferenceAsync(
                verification.ProviderReference,
                cancellationToken);

            if (payment is null)
                throw new KeyNotFoundException(
                    $"Payment not found for provider reference '{verification.ProviderReference}'.");

            paymentId = payment.PaymentId;
        }
        else
        {
            throw new ArgumentException("Webhook payload missing payment identification.");
        }

        if (string.IsNullOrWhiteSpace(verification.Status))
            throw new ArgumentException("Webhook payload missing payment status.");

        return await HandleVerifiedCallbackAsync(
            paymentId,
            verification.Status,
            verification.ProviderReference,
            cancellationToken);
    }

    public async Task<PaymentStatusUpdateResult> AdminUpdateStatusAsync(
        long paymentId,
        long adminUserId,
        AdminUpdatePaymentStatusDto dto,
        CancellationToken cancellationToken = default)
    {
        ValidateId(paymentId, nameof(paymentId));
        ValidateId(adminUserId, nameof(adminUserId));
        ArgumentNullException.ThrowIfNull(dto);

        var newStatus = dto.NewStatus?.Trim();
        if (string.IsNullOrWhiteSpace(newStatus))
            throw new ArgumentException("NewStatus is required.");

        var reason = dto.Reason?.Trim();
        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("Reason is required.");

        if (reason.Length > 500)
            throw new ArgumentException("Reason cannot exceed 500 characters.");

        var allowedAdminStatuses = new[] { "Succeeded", "Failed", "Cancelled", "Refunded" };

        var normalizedStatus = allowedAdminStatuses.FirstOrDefault(
            s => s.Equals(newStatus, StringComparison.OrdinalIgnoreCase));

        if (normalizedStatus is null)
            throw new ArgumentException(
                $"Invalid payment status '{newStatus}'. Allowed values: {string.Join(", ", allowedAdminStatuses)}.");

        var result = await _paymentRepository.AdminUpdateStatusAsync(
            paymentId,
            normalizedStatus,
            dto.TransactionReference,
            adminUserId,
            reason,
            cancellationToken);

        _logger.LogInformation(
            "Admin {AdminUserId} executed status update on payment {PaymentId} to {NewStatus}. Result={Result}.",
            adminUserId,
            paymentId,
            normalizedStatus,
            result);

        return result;
    }

    public async Task<PaymentStatusUpdateResult> CollectCodPaymentAsync(
        long orderId,
        long adminUserId,
        CollectCodPaymentDto dto,
        CancellationToken cancellationToken = default)
    {
        ValidateId(orderId, nameof(orderId));
        ValidateId(adminUserId, nameof(adminUserId));
        ArgumentNullException.ThrowIfNull(dto);

        var reason = dto.Reason?.Trim();
        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("Reason is required for COD collection.", nameof(dto));

        if (reason.Length > 500)
            throw new ArgumentException("Reason cannot exceed 500 characters.", nameof(dto));

        var result = await _paymentRepository.CollectCodPaymentAsync(
            orderId,
            adminUserId,
            reason,
            dto.CollectionReference,
            cancellationToken);

        switch (result)
        {
            case PaymentStatusUpdateResult.Updated:
                _logger.LogInformation(
                    "COD payment collected for order {OrderId} by user {AdminUserId}.",
                    orderId,
                    adminUserId);
                break;

            case PaymentStatusUpdateResult.AlreadyPaid:
                _logger.LogWarning(
                    "Duplicate COD collection attempted for already-paid order {OrderId} by user {AdminUserId}.",
                    orderId,
                    adminUserId);
                break;

            case PaymentStatusUpdateResult.InvalidState:
            case PaymentStatusUpdateResult.IncompatiblePaymentMethod:
                _logger.LogWarning(
                    "Rejected COD collection for order {OrderId} by user {AdminUserId}. Result={Result}.",
                    orderId,
                    adminUserId,
                    result);
                break;
        }

        return result;
    }

    public async Task<PaymentStatusUpdateResult> RefundAsync(
        long paymentId,
        long adminUserId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        ValidateId(paymentId, nameof(paymentId));
        ValidateId(adminUserId, nameof(adminUserId));

        reason = reason?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("Reason is required for a refund.");

        if (reason.Length > 500)
            throw new ArgumentException("Reason cannot exceed 500 characters.");

        return await _paymentRepository.ExecuteWithRefundLockAsync(
            paymentId,
            async ct =>
            {
                var payment = await _paymentRepository.GetByIdAsync(paymentId, ct);

                if (payment is null)
                    return PaymentStatusUpdateResult.NotFound;

                if (!string.Equals(payment.Status, "Succeeded", StringComparison.OrdinalIgnoreCase))
                    throw new ConflictException(
                        $"Only Succeeded payments can be refunded. Current status: '{payment.Status}'.");

                if (string.IsNullOrWhiteSpace(payment.ProviderReference))
                    throw new ConflictException(
                        "Payment has no provider reference. Cannot issue a refund.");

                var refundResult = await _paymentProvider.RefundAsync(
                    payment.ProviderReference,
                    payment.Amount,
                    ct);

                if (!refundResult.Success)
                {
                    _logger.LogError(
                        "Payment provider refused refund for payment {PaymentId}. Provider error: {ProviderError}",
                        paymentId,
                        refundResult.ErrorMessage);

                    throw new PaymentProviderException(
                        "Payment provider refused the refund.",
                        refundResult.ErrorMessage);
                }

                var refundReason = string.IsNullOrWhiteSpace(refundResult.RefundReference)
                    ? reason
                    : $"{reason} [Provider refund ref: {refundResult.RefundReference}]";

                return await _paymentRepository.AdminUpdateStatusAsync(
                    paymentId,
                    newStatus: "Refunded",
                    transactionReference: null,
                    adminUserId,
                    refundReason,
                    ct);
            },
            cancellationToken);
    }

    public async Task<IEnumerable<PaymentStatusAuditLogDto>> GetAuditLogsAsync(
        long paymentId,
        CancellationToken cancellationToken = default)
    {
        ValidateId(paymentId, nameof(paymentId));

        var payment = await _paymentRepository.GetByIdAsync(paymentId, cancellationToken);

        if (payment is null)
            throw new KeyNotFoundException($"Payment with ID {paymentId} was not found.");

        var logs = await _auditRepository.GetByPaymentIdAsync(paymentId, cancellationToken);
        return logs.Select(MapAuditToDto);
    }

    private static PaymentDto MapToDto(Payment payment)
    {
        return new PaymentDto
        {
            PaymentId = payment.PaymentId,
            OrderId = payment.OrderId,
            Provider = payment.Provider,
            ProviderReference = payment.ProviderReference,
            Amount = payment.Amount,
            Status = payment.Status,
            PaidAt = payment.PaidAt,
            ExpiresAt = payment.ExpiresAt,
            CreatedAt = payment.CreatedAt
        };
    }

    private static PaymentStatusAuditLogDto MapAuditToDto(PaymentStatusAuditLog log)
    {
        return new PaymentStatusAuditLogDto
        {
            AuditLogId = log.AuditLogId,
            PaymentId = log.PaymentId,
            AdminUserId = log.AdminUserId,
            OldStatus = log.OldStatus,
            NewStatus = log.NewStatus,
            TransactionReference = log.TransactionReference,
            Reason = log.Reason,
            ChangedAt = log.ChangedAt
        };
    }

    private static void ValidateId(long id, string parameterName)
    {
        if (id <= 0)
            throw new ArgumentException($"{parameterName} must be greater than zero.");
    }
}
