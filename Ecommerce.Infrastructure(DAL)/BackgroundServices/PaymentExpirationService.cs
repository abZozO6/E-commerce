using Ecommerce.Core.Enums;
using Ecommerce.Core.Interfaces;
using Ecommerce.Core.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Ecommerce.Infrastructure_DAL_.BackgroundServices;

/// <summary>
/// Background service that periodically scans for expired Pending online payments
/// (<c>ExpiresAt &lt;= SYSUTCDATETIME()</c>) in bounded batches and cancels only the
/// expired payment attempt.
///
/// Business guarantees:
///   - Cash on Delivery (COD) payments (<c>ExpiresAt IS NULL</c>) are NEVER expired.
///   - Orders are NEVER cancelled when a payment attempt expires; customers may retry.
///   - Stock reservations and coupon usages are NOT released upon payment expiration.
///   - Concurrent workers/webhooks are serialized by <c>UPDLOCK, HOLDLOCK</c> inside <see cref="IPaymentRepository.ExpirePaymentAsync"/>.
/// </summary>
public sealed class PaymentExpirationService : BackgroundService
{
    private const string ExpirationReason = "Payment expired: exceeded the configured payment attempt expiration time.";

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PaymentExpirationService> _logger;
    private readonly PaymentExpirationOptions _options;

    public PaymentExpirationService(
        IServiceScopeFactory scopeFactory,
        ILogger<PaymentExpirationService> logger,
        IOptions<PaymentExpirationOptions> options)
    {
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = (options ?? throw new ArgumentNullException(nameof(options))).Value;
        _options.Validate();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "PaymentExpirationService started. CardMinutes={CardMinutes}, WalletMinutes={WalletMinutes}, BankTransferHours={BankTransferHours}, ScanIntervalSeconds={ScanIntervalSeconds}, BatchSize={BatchSize}",
            _options.CardMinutes,
            _options.WalletMinutes,
            _options.BankTransferHours,
            _options.ScanIntervalSeconds,
            _options.BatchSize);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessExpiredPaymentsAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PaymentExpirationService encountered an unexpected error during scan.");
            }

            try
            {
                await Task.Delay(
                    TimeSpan.FromSeconds(_options.ScanIntervalSeconds),
                    stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }

        _logger.LogInformation("PaymentExpirationService stopped.");
    }

    /// <summary>
    /// Runs a single bounded expiration scan and returns the number of payments transitioned to Cancelled.
    /// </summary>
    public async Task<int> ProcessExpiredPaymentsAsync(CancellationToken cancellationToken = default)
    {
        using var scope = _scopeFactory.CreateScope();
        var paymentRepository = scope.ServiceProvider.GetRequiredService<IPaymentRepository>();

        var expiredIds = await paymentRepository.GetExpiredPendingOnlinePaymentIdsAsync(
            _options.BatchSize,
            cancellationToken);

        if (expiredIds.Count == 0)
            return 0;

        _logger.LogInformation(
            "PaymentExpirationService found {Count} expired online payment attempt(s) to cancel (BatchSize={BatchSize}).",
            expiredIds.Count,
            _options.BatchSize);

        var expiredCount = 0;
        var skippedCount = 0;

        foreach (var paymentId in expiredIds)
        {
            if (cancellationToken.IsCancellationRequested)
                break;

            try
            {
                var result = await paymentRepository.ExpirePaymentAsync(paymentId, ExpirationReason, cancellationToken);

                switch (result)
                {
                    case PaymentStatusUpdateResult.Updated:
                        expiredCount++;
                        _logger.LogInformation(
                            "Payment attempt {PaymentId} expired and marked Cancelled by system.",
                            paymentId);
                        break;

                    case PaymentStatusUpdateResult.NoChange:
                    case PaymentStatusUpdateResult.NotFound:
                    case PaymentStatusUpdateResult.InvalidState:
                        skippedCount++;
                        break;
                }
            }
            catch (InvalidOperationException ex)
            {
                // Concurrently settled or otherwise ineligible — safe to skip.
                skippedCount++;
                _logger.LogDebug(
                    "Payment attempt {PaymentId} skipped during expiration: {Reason}",
                    paymentId,
                    ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to expire payment attempt {PaymentId}.", paymentId);
            }
        }

        _logger.LogInformation(
            "PaymentExpirationService batch completed. Expired={Expired}, Skipped={Skipped}.",
            expiredCount,
            skippedCount);

        return expiredCount;
    }
}
