using System.Collections.Generic;
using System.Threading.Tasks;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Enums;

namespace Ecommerce.Core.Interfaces;

public interface IPaymentRepository
{
    Task<Payment?> GetByIdAsync(long paymentId);

    Task<IEnumerable<Payment>> GetByOrderIdAsync(long orderId);

    Task<Payment?> GetByTransactionReferenceAsync(string transactionReference);

    Task<IEnumerable<Payment>> GetAllAsync(string? status = null);

    Task<long> CreateAsync(Payment payment);

    /// <summary>
    /// Creates a retry payment attempt for an order. If an existing Pending online payment
    /// has already passed its ExpiresAt timestamp, it is atomically expired to Cancelled
    /// before creating the new attempt. Never expires COD payments.
    /// </summary>
    Task<long> CreateRetryAsync(Payment payment);

    Task<bool> UpdateStatusAsync(long paymentId, string newStatus, string? transactionReference = null);

    /// <summary>
    /// Admin-only: updates a payment status and atomically records an audit log entry.
    /// Reuses the same transition rules and locking as UpdateStatusAsync.
    /// </summary>
    Task<PaymentStatusUpdateResult> AdminUpdateStatusAsync(
        long paymentId,
        string newStatus,
        string? transactionReference,
        long adminUserId,
        string reason);

    /// <summary>
    /// Admin-only: atomically collects Cash on Delivery payment for an eligible order,
    /// marking Payment Succeeded, Order PaymentStatus Paid, and inserting an audit record.
    /// Returns AlreadyPaid or InvalidState for duplicate or ineligible attempts.
    /// </summary>
    Task<PaymentStatusUpdateResult> CollectCodPaymentAsync(
        long orderId,
        long adminUserId,
        string reason,
        string? collectionReference = null);

    /// <summary>
    /// Returns a bounded batch of Pending online payment IDs whose ExpiresAt <= SYSUTCDATETIME().
    /// Excludes CashOnDelivery payments.
    /// </summary>
    Task<IReadOnlyList<long>> GetExpiredPendingOnlinePaymentIdsAsync(
        int batchSize,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// System-initiated expiration of a pending online payment. Atomically transitions to Cancelled and records an audit log.
    /// Never expires COD payments or non-expired attempts.
    /// </summary>
    Task<PaymentStatusUpdateResult> ExpirePaymentAsync(long paymentId, string reason);
}
