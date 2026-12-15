using Ecommerce.API.Extensions;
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

    // GET: api/Orders/my
    [HttpGet("my")]
    public async Task<ActionResult<IEnumerable<OrderDto>>> GetMyOrders()
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var orders = await _orderService.GetMyOrdersAsync(userId);
        return Ok(orders);
    }

    // GET: api/Orders/my/5
    [HttpGet("my/{id:long}")]
    public async Task<ActionResult<OrderDto>> GetMyOrderById(long id)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var order = await _orderService.GetMyOrderByIdAsync(id, userId);

        if (order is null)
            return NotFound();

        return Ok(order);
    }

    // POST: api/Orders
    [HttpPost]
    public async Task<ActionResult<OrderDto>> CreateOrder(CreateOrderDto dto)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var orderId = await _orderService.CreateAsync(userId, dto);
        var order = await _orderService.GetMyOrderByIdAsync(orderId, userId);

        return CreatedAtAction(
            nameof(GetMyOrderById),
            new { id = orderId },
            order);
    }

    // POST: api/Orders/my/5/cancel
    [HttpPost("my/{id:long}/cancel")]
    [HttpPut("my/{id:long}/cancel")]
    public async Task<IActionResult> CancelMyOrder(long id)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        bool cancelled = await _orderService.CancelMyOrderAsync(id, userId);

        if (!cancelled)
            return NotFound();

        return NoContent();
    }

    // ==========================================
    // Admin Endpoints
    // ==========================================

    // GET: api/Orders?status=Pending
    [Authorize(Roles = "Admin")]
    [HttpGet]
    public async Task<ActionResult<IEnumerable<OrderDto>>> GetAllOrders([FromQuery] string? status = null)
    {
        var orders = await _orderService.GetAllOrdersAsync(status);
        return Ok(orders);
    }

    // GET: api/Orders/5
    [Authorize(Roles = "Admin")]
    [HttpGet("{id:long}")]
    public async Task<ActionResult<OrderDto>> GetOrderById(long id)
    {
        var order = await _orderService.GetOrderByIdAsync(id);

        if (order is null)
            return NotFound();

        return Ok(order);
    }

    // PUT: api/Orders/5/status
    // Admin-only: atomic status update with payment validation and audit logging.
    [Authorize(Roles = "Admin")]
    [HttpPut("{id:long}/status")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateOrderStatus(long id, [FromBody] AdminUpdateOrderStatusDto dto)
    {
        if (!User.TryGetAuthenticatedUserId(out var adminUserId))
            return Unauthorized();

        var result = await _orderService.AdminUpdateStatusAsync(id, adminUserId, dto);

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

    // POST: api/Orders/5/cancel
    // Admin-only: cancel order with payment validation, inventory restoration, and audit logging.
    [Authorize(Roles = "Admin")]
    [HttpPost("{id:long}/cancel")]
    [HttpPut("{id:long}/cancel")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CancelOrder(long id)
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
            });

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

    // GET: api/Orders/5/audit-logs
    // Admin-only: retrieve the audit trail for a specific order.
    [Authorize(Roles = "Admin")]
    [HttpGet("{id:long}/audit-logs")]
    public async Task<IActionResult> GetOrderAuditLogs(long id)
    {
        // Verify the order exists (GetOrderByIdAsync returns null for missing orders).
        var order = await _orderService.GetOrderByIdAsync(id);

        if (order is null)
            return NotFound();

        var logs = await _orderService.GetAuditLogsAsync(id);
        return Ok(logs);
    }

    private bool TryGetUserId(out long userId) =>
        User.TryGetAuthenticatedUserId(out userId);
}
