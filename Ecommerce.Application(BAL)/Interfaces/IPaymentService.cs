using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Application_BAL_.DTOs.Common;
using Ecommerce.Application_BAL_.DTOs.Payments;
using Ecommerce.Core.Enums;

namespace Ecommerce.Application_BAL_.Interfaces;

public interface IPaymentService
{
    Task<PaymentDto?> GetMyPaymentByIdAsync(long paymentId, long userId, CancellationToken cancellationToken = default);

    Task<IEnumerable<PaymentDto>> GetMyPaymentsByOrderIdAsync(long orderId, long userId, CancellationToken cancellationToken = default);

    Task<IEnumerable<PaymentDto>> GetAllAsync(string? status = null, CancellationToken cancellationToken = default);

    Task<PagedResult<PaymentDto>> GetPagedAsync(
        string? status = null,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default);

    Task<InitiatePaymentResult> InitiatePaymentAsync(
        long orderId,
        long userId,
        CreatePaymentDto dto,
        CancellationToken cancellationToken = default);

    Task<InitiatePaymentResult> RetryPaymentAsync(
        long orderId,
        long userId,
        CreatePaymentDto dto,
        CancellationToken cancellationToken = default);

    Task<PaymentStatusUpdateResult> CollectCodPaymentAsync(
        long orderId,
        long adminUserId,
        CollectCodPaymentDto dto,
        CancellationToken cancellationToken = default);

    Task<bool> HandleVerifiedCallbackAsync(
        long paymentId,
        string newStatus,
        string? transactionReference = null,
        CancellationToken cancellationToken = default);

    Task<bool> ProcessWebhookAsync(
        string payload,
        string signature,
        CancellationToken cancellationToken = default);

    Task<bool> ProcessWebhookAsync(
        string payload,
        string signature,
        string? timestampHeader,
        CancellationToken cancellationToken = default);

    Task<PaymentStatusUpdateResult> AdminUpdateStatusAsync(
        long paymentId,
        long adminUserId,
        AdminUpdatePaymentStatusDto dto,
        CancellationToken cancellationToken = default);

    Task<PaymentStatusUpdateResult> RefundAsync(
        long paymentId,
        long adminUserId,
        string reason,
        CancellationToken cancellationToken = default);

    Task<IEnumerable<PaymentStatusAuditLogDto>> GetAuditLogsAsync(
        long paymentId,
        CancellationToken cancellationToken = default);
}
