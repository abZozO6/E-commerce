using Ecommerce.Application_BAL_.DTOs.Common;
using Ecommerce.Application_BAL_.DTOs.Inventory;
using Ecommerce.Application_BAL_.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce.API.Controllers;

[Authorize(Roles = "Admin")]
[ApiController]
[Route("api/inventory-transactions")]
[Route("api/[controller]")]
public class InventoryTransactionsController : ControllerBase
{
    private readonly IInventoryTransactionService _inventoryTransactionService;

    public InventoryTransactionsController(IInventoryTransactionService inventoryTransactionService)
    {
        _inventoryTransactionService = inventoryTransactionService;
    }

    /// <summary>Gets a single inventory transaction by ID (Admin only).</summary>
    // GET: api/inventory-transactions/5
    [HttpGet("{id:long}")]
    [ProducesResponseType(typeof(InventoryTransactionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<InventoryTransactionDto>> GetById(long id, CancellationToken cancellationToken = default)
    {
        var transaction = await _inventoryTransactionService.GetByIdAsync(id, cancellationToken);

        if (transaction is null)
            return NotFound();

        return Ok(transaction);
    }

    /// <summary>Gets paginated inventory transactions for a product (Admin only).</summary>
    // GET: api/inventory-transactions/product/10
    [HttpGet("product/{productId:long}")]
    [ProducesResponseType(typeof(PagedResult<InventoryTransactionDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<InventoryTransactionDto>>> GetByProductId(
        long productId,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var transactions = await _inventoryTransactionService.GetPagedByProductIdAsync(
            productId, pageNumber, pageSize, cancellationToken);
        return Ok(transactions);
    }

    /// <summary>Gets all inventory transactions linked to an order (Admin only).</summary>
    // GET: api/inventory-transactions/order/20
    [HttpGet("order/{orderId:long}")]
    [ProducesResponseType(typeof(IEnumerable<InventoryTransactionDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<IEnumerable<InventoryTransactionDto>>> GetByOrderId(long orderId, CancellationToken cancellationToken = default)
    {
        var transactions = await _inventoryTransactionService.GetByOrderIdAsync(orderId, cancellationToken);
        return Ok(transactions);
    }
}
