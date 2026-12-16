using Ecommerce.API.Extensions;
using Ecommerce.Application_BAL_.DTOs.Common;
using Ecommerce.Application_BAL_.DTOs.Payments;
using Ecommerce.Application_BAL_.Interfaces;
using Ecommerce.Core.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce.API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class PaymentsController : ControllerBase
{
    private readonly IPaymentService _paymentService;

    public PaymentsController(IPaymentService paymentService)
    {
        _paymentService = paymentService;
    }

    // ==========================================
    // Customer Endpoints
    // ==========================================

    /// <summary>Initiates a payment attempt for an order belonging to the authenticated user.</summary>
    // POST: api/Payments/order/5
    [HttpPost("order/{orderId:long}")]
    [ProducesResponseType(typeof(InitiatePaymentResult), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
    public async Task<ActionResult<InitiatePaymentResult>> InitiatePayment(
        long orderId,
        [FromBody] CreatePaymentDto dto,
        CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        var result = await _paymentService.InitiatePaymentAsync(orderId, userId, dto, cancellationToken);

        return CreatedAtAction(
            nameof(GetPaymentById),
            new { id = result.PaymentId },
            result);
    }

    /// <summary>Retries a failed payment attempt for an order belonging to the authenticated user.</summary>
    // POST: api/Payments/order/5/retry
    [HttpPost("order/{orderId:long}/retry")]
    [ProducesResponseType(typeof(InitiatePaymentResult), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
    public async Task<ActionResult<InitiatePaymentResult>> RetryPayment(
        long orderId,
        [FromBody] CreatePaymentDto dto,
        CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        var result = await _paymentService.RetryPaymentAsync(orderId, userId, dto, cancellationToken);

        return CreatedAtAction(
            nameof(GetPaymentById),
            new { id = result.PaymentId },
            result);
    }

    /// <summary>Gets a single payment belonging to the authenticated user.</summary>
    // GET: api/Payments/5
    [HttpGet("{id:long}")]
    [ProducesResponseType(typeof(PaymentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PaymentDto>> GetPaymentById(long id, CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        var payment = await _paymentService.GetMyPaymentByIdAsync(id, userId, cancellationToken);

        if (payment is null)
            return NotFound();

        return Ok(payment);
    }

    /// <summary>Gets all payment records for an order belonging to the authenticated user.</summary>
    // GET: api/Payments/order/5
    [HttpGet("order/{orderId:long}")]
    [ProducesResponseType(typeof(IEnumerable<PaymentDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IEnumerable<PaymentDto>>> GetPaymentsByOrderId(
        long orderId,
        CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        var payments = await _paymentService.GetMyPaymentsByOrderIdAsync(orderId, userId, cancellationToken);
        return Ok(payments);
    }

    // ==========================================
    // Admin Endpoints
    // ==========================================

    /// <summary>
    /// Admin lists paginated payments across orders with an optional status filter.
    /// </summary>
    // GET: api/Payments
    [Authorize(Roles = "Admin")]
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<PaymentDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<PaymentDto>>> GetAll(
        [FromQuery] string? status = null,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var payments = await _paymentService.GetPagedAsync(status, pageNumber, pageSize, cancellationToken);
        return Ok(payments);
    }

    /// <summary>
    /// Admin manually updates a payment's status and records an audit log entry.
    /// PUT replaces the old POST /callback endpoint with a clearly named, body-driven operation.
    /// </summary>
    // PUT: api/Payments/5/status
    [Authorize(Roles = "Admin")]
    [HttpPut("{id:long}/status")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> AdminUpdateStatus(
        long id,
        [FromBody] AdminUpdatePaymentStatusDto dto,
        CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var adminUserId))
            return Unauthorized();

        var result = await _paymentService.AdminUpdateStatusAsync(id, adminUserId, dto, cancellationToken);

        return result switch
        {
            PaymentStatusUpdateResult.Updated => NoContent(),
            PaymentStatusUpdateResult.NotFound => NotFound(),
            PaymentStatusUpdateResult.NoChange => Ok(new
            {
                message = "Payment already has the requested status. No changes were made."
            }),
            _ => Problem(detail: "An unexpected error occurred.", statusCode: StatusCodes.Status500InternalServerError)
        };
    }

    /// <summary>
    /// Admin (acting as delivery/cash collector until a dedicated Delivery role is introduced)
    /// records Cash on Delivery payment collection for an order.
    /// </summary>
    // POST: api/Payments/order/5/collect-cod
    [Authorize(Roles = "Admin")]
    [HttpPost("order/{orderId:long}/collect-cod")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CollectCodPayment(
        long orderId,
        [FromBody] CollectCodPaymentDto dto,
        CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var adminUserId))
            return Unauthorized();

        var result = await _paymentService.CollectCodPaymentAsync(orderId, adminUserId, dto, cancellationToken);

        return result switch
        {
            PaymentStatusUpdateResult.Updated => Ok(new
            {
                message = "Cash on Delivery payment collected successfully."
            }),
            PaymentStatusUpdateResult.NotFound => NotFound(),
            PaymentStatusUpdateResult.AlreadyPaid => Problem(
                detail: "Payment has already been collected for this order.",
                statusCode: StatusCodes.Status409Conflict),
            PaymentStatusUpdateResult.IncompatiblePaymentMethod => Problem(
                detail: "Cash on Delivery collection is only valid for Cash on Delivery orders.",
                statusCode: StatusCodes.Status409Conflict),
            PaymentStatusUpdateResult.InvalidState => Problem(
                detail: "Order or payment is not in an eligible state for COD collection.",
                statusCode: StatusCodes.Status409Conflict),
            _ => Problem(detail: "An unexpected error occurred.", statusCode: StatusCodes.Status500InternalServerError)
        };
    }

    /// <summary>
    /// Admin initiates a full refund for a Succeeded payment.
    /// Calls provider, transitions payment to Refunded, order to Refunded, and writes an audit log.
    /// </summary>
    // POST: api/Payments/5/refund
    [Authorize(Roles = "Admin")]
    [HttpPost("{id:long}/refund")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> Refund(
        long id,
        [FromBody] RefundPaymentDto dto,
        CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var adminUserId))
            return Unauthorized();

        var result = await _paymentService.RefundAsync(id, adminUserId, dto.Reason, cancellationToken);

        return result switch
        {
            PaymentStatusUpdateResult.Updated => NoContent(),
            PaymentStatusUpdateResult.NotFound => NotFound(),
            PaymentStatusUpdateResult.NoChange => Ok(new
            {
                message = "Payment is already marked as refunded."
            }),
            _ => Problem(detail: "An unexpected error occurred.", statusCode: StatusCodes.Status500InternalServerError)
        };
    }

    /// <summary>Gets the status audit log trail for a payment (Admin only).</summary>
    // GET: api/Payments/5/audit-logs
    [Authorize(Roles = "Admin")]
    [HttpGet("{id:long}/audit-logs")]
    [ProducesResponseType(typeof(IEnumerable<PaymentStatusAuditLogDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IEnumerable<PaymentStatusAuditLogDto>>> GetAuditLogs(
        long id,
        CancellationToken cancellationToken = default)
    {
        var logs = await _paymentService.GetAuditLogsAsync(id, cancellationToken);
        return Ok(logs);
    }

    // ==========================================
    // Webhook Endpoint (Provider Callbacks)
    // ==========================================

    /// <summary>
    /// Inbound payment provider webhook endpoint.
    /// Requires cryptographic signature header (X-Signature or X-Webhook-Signature).
    /// Anonymous access is allowed because verification is performed via HMAC signature.
    /// </summary>
    // POST: api/Payments/webhook
    [AllowAnonymous]
    [HttpPost("webhook")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ProcessWebhook(CancellationToken cancellationToken = default)
    {
        using var reader = new StreamReader(Request.Body);
        var payload = await reader.ReadToEndAsync(cancellationToken);

        var signature = Request.Headers["X-Signature"].FirstOrDefault()
            ?? Request.Headers["X-Webhook-Signature"].FirstOrDefault();

        if (string.IsNullOrWhiteSpace(signature))
        {
            return Problem(
                detail: "Webhook signature header (X-Signature or X-Webhook-Signature) is missing.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var timestamp = Request.Headers["X-Webhook-Timestamp"].FirstOrDefault();
        var success = await _paymentService.ProcessWebhookAsync(payload, signature, timestamp, cancellationToken);

        return Ok(new
        {
            message = "Webhook processed successfully.",
            updated = success
        });
    }
}
