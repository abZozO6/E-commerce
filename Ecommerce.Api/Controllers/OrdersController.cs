using Ecommerce.API.Extensions;
using Ecommerce.Application_BAL_.DTOs.Common;
using Ecommerce.Application_BAL_.DTOs.Orders;
using Ecommerce.Application_BAL_.Interfaces;
using Ecommerce.Core.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce.API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class OrdersController : ControllerBase
{
    private readonly IOrderService _orderService;

    public OrdersController(IOrderService orderService)
    {
        _orderService = orderService;
    }

    // ==========================================
    // Customer Endpoints (Current Authenticated User)
    // ==========================================

    /// <summary>Gets paginated orders placed by the authenticated user.</summary>
    // GET: api/Orders/my
    [HttpGet("my")]
    [ProducesResponseType(typeof(PagedResult<OrderDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PagedResult<OrderDto>>> GetMyOrders(
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        var orders = await _orderService.GetMyOrdersPagedAsync(userId, pageNumber, pageSize, cancellationToken);
        return Ok(orders);
    }

    /// <summary>Gets a specific order belonging to the authenticated user.</summary>
    // GET: api/Orders/my/5
    [HttpGet("my/{id:long}")]
    [ProducesResponseType(typeof(OrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OrderDto>> GetMyOrderById(long id, CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        var order = await _orderService.GetMyOrderByIdAsync(id, userId, cancellationToken);

        if (order is null)
            return NotFound();

        return Ok(order);
    }

    /// <summary>Creates a new order from the authenticated user's cart.</summary>
    // POST: api/Orders
    [HttpPost]
    [ProducesResponseType(typeof(OrderDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<OrderDto>> CreateOrder(CreateOrderDto dto, CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        var orderId = await _orderService.CreateAsync(userId, dto, cancellationToken);
        var order = await _orderService.GetMyOrderByIdAsync(orderId, userId, cancellationToken);

        return CreatedAtAction(
            nameof(GetMyOrderById),
            new { id = orderId },
            order);
    }

    /// <summary>Cancels a pending order belonging to the authenticated user.</summary>
    // POST: api/Orders/my/5/cancel
    [HttpPost("my/{id:long}/cancel")]
    [HttpPut("my/{id:long}/cancel")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CancelMyOrder(long id, CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        var result = await _orderService.CancelMyOrderAsync(id, userId, cancellationToken);

        return result switch
        {
            OrderCancellationResult.Cancelled => NoContent(),
            OrderCancellationResult.NotFound => NotFound(),
            OrderCancellationResult.NotCancellable => Problem(
                detail: "This order cannot be cancelled because it has already been paid or is no longer pending.",
                statusCode: StatusCodes.Status409Conflict),
            _ => Problem(
                detail: "An unexpected error occurred.",
                statusCode: StatusCodes.Status500InternalServerError)
        };
    }

    // ==========================================
    // Admin Endpoints
    // ==========================================

    /// <summary>Lists paginated orders with an optional status filter (Admin only).</summary>
    // GET: api/Orders?status=Pending
    [Authorize(Roles = "Admin")]
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<OrderDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<OrderDto>>> GetAllOrders(
        [FromQuery] string? status = null,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var orders = await _orderService.GetAllOrdersPagedAsync(status, pageNumber, pageSize, cancellationToken);
        return Ok(orders);
    }

    /// <summary>Gets any order by ID (Admin only).</summary>
    // GET: api/Orders/5
    [Authorize(Roles = "Admin")]
    [HttpGet("{id:long}")]
    [ProducesResponseType(typeof(OrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OrderDto>> GetOrderById(long id, CancellationToken cancellationToken = default)
    {
        var order = await _orderService.GetOrderByIdAsync(id, cancellationToken);

        if (order is null)
            return NotFound();

        return Ok(order);
    }

    /// <summary>Updates an order's status with payment validation and audit logging (Admin only).</summary>
    // PUT: api/Orders/5/status
    // Admin-only: atomic status update with payment validation and audit logging.
    [Authorize(Roles = "Admin")]
    [HttpPut("{id:long}/status")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateOrderStatus(
        long id,
        [FromBody] AdminUpdateOrderStatusDto dto,
        CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var adminUserId))
            return Unauthorized();

        var result = await _orderService.AdminUpdateStatusAsync(id, adminUserId, dto, cancellationToken);

        return result switch
        {
            OrderStatusUpdateResult.Updated           => NoContent(),
            OrderStatusUpdateResult.NotFound          => NotFound(),
            OrderStatusUpdateResult.NoChange          => Ok(new { message = "Order is already in the requested status." }),
            OrderStatusUpdateResult.InvalidTransition => Problem(detail: "The requested status transition is not allowed.", statusCode: StatusCodes.Status409Conflict),
            OrderStatusUpdateResult.PaymentRequired   => Problem(detail: "Payment must be completed (Paid) before this status transition.", statusCode: StatusCodes.Status409Conflict),
            OrderStatusUpdateResult.RefundRequired    => Problem(detail: "A refund must be issued before cancelling a paid order.", statusCode: StatusCodes.Status409Conflict),
            _                                         => Problem(detail: "An unexpected error occurred.", statusCode: StatusCodes.Status500InternalServerError)
        };
    }

    /// <summary>Cancels an order and restores inventory with payment validation (Admin only).</summary>
    // POST: api/Orders/5/cancel
    // Admin-only: cancel order with payment validation, inventory restoration, and audit logging.
    [Authorize(Roles = "Admin")]
    [HttpPost("{id:long}/cancel")]
    [HttpPut("{id:long}/cancel")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CancelOrder(long id, CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var adminUserId))
            return Unauthorized();

        var result = await _orderService.AdminUpdateStatusAsync(
            id,
            adminUserId,
            new AdminUpdateOrderStatusDto
            {
                NewStatus = "Cancelled",
                Reason = "Cancelled by administrator."
            },
            cancellationToken);

        return result switch
        {
            OrderStatusUpdateResult.Updated           => NoContent(),
            OrderStatusUpdateResult.NotFound          => NotFound(),
            OrderStatusUpdateResult.NoChange          => Ok(new { message = "Order is already cancelled." }),
            OrderStatusUpdateResult.InvalidTransition => Problem(detail: "The order cannot be cancelled in its current state.", statusCode: StatusCodes.Status409Conflict),
            OrderStatusUpdateResult.RefundRequired    => Problem(detail: "A refund must be issued before cancelling a paid order.", statusCode: StatusCodes.Status409Conflict),
            _                                         => Problem(detail: "An unexpected error occurred.", statusCode: StatusCodes.Status500InternalServerError)
        };
    }

    /// <summary>Gets the status audit log trail for a specific order (Admin only).</summary>
    // GET: api/Orders/5/audit-logs
    // Admin-only: retrieve the audit trail for a specific order.
    [Authorize(Roles = "Admin")]
    [HttpGet("{id:long}/audit-logs")]
    [ProducesResponseType(typeof(IEnumerable<OrderStatusAuditLogDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetOrderAuditLogs(long id, CancellationToken cancellationToken = default)
    {
        // Verify the order exists (GetOrderByIdAsync returns null for missing orders).
        var order = await _orderService.GetOrderByIdAsync(id, cancellationToken);

        if (order is null)
            return NotFound();

        var logs = await _orderService.GetAuditLogsAsync(id, cancellationToken);
        return Ok(logs);
    }
}
