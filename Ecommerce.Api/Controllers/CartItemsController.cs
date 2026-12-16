using Ecommerce.API.Extensions;
using Ecommerce.Application_BAL_.DTOs.CartItems;
using Ecommerce.Application_BAL_.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce.API.Controllers;

[Authorize]
[ApiController]
[Route("api/cart/items")]
[Route("api/[controller]")]
public class CartItemsController : ControllerBase
{
    private readonly ICartItemService _cartItemService;

    public CartItemsController(ICartItemService cartItemService)
    {
        _cartItemService = cartItemService;
    }

    /// <summary>
    /// Returns all line items in the authenticated user's shopping cart.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<CartItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<IEnumerable<CartItemDto>>> GetMyCartItems(CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        var items = await _cartItemService.GetMyCartItemsAsync(userId, cancellationToken);
        return Ok(items);
    }

    /// <summary>
    /// Returns enriched cart item details (product name, price, primary image) for the authenticated user.
    /// </summary>
    [HttpGet("details")]
    [HttpGet("/api/cart/details")]
    [ProducesResponseType(typeof(IEnumerable<CartItemDetailsDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<IEnumerable<CartItemDetailsDto>>> GetMyCartDetails(CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        var details = await _cartItemService.GetMyCartDetailsAsync(userId, cancellationToken);
        return Ok(details);
    }

    /// <summary>
    /// Adds a product to the authenticated user's cart or increments its quantity within available stock.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(CartItemDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CartItemDto>> AddItem(AddCartItemDto dto, CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        var item = await _cartItemService.AddItemAsync(userId, dto, cancellationToken);
        return Ok(item);
    }

    /// <summary>
    /// Updates the quantity of an existing cart item within available product stock.
    /// </summary>
    [HttpPut("{cartItemId:long}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateQuantity(long cartItemId, UpdateCartItemQuantityDto dto, CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        bool updated = await _cartItemService.UpdateQuantityAsync(userId, cartItemId, dto, cancellationToken);

        if (!updated)
            return NotFound();

        return NoContent();
    }

    /// <summary>
    /// Removes a specific item from the authenticated user's shopping cart.
    /// </summary>
    [HttpDelete("{cartItemId:long}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RemoveItem(long cartItemId, CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        bool removed = await _cartItemService.RemoveItemAsync(userId, cartItemId, cancellationToken);

        if (!removed)
            return NotFound();

        return NoContent();
    }

    /// <summary>
    /// Removes all items from the authenticated user's shopping cart.
    /// </summary>
    [HttpDelete]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ClearCart(CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        bool cleared = await _cartItemService.ClearCartAsync(userId, cancellationToken);

        if (!cleared)
            return NotFound();

        return NoContent();
    }
}
