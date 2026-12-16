using Ecommerce.API.Extensions;
using Ecommerce.Application_BAL_.DTOs.Carts;
using Ecommerce.Application_BAL_.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce.API.Controllers;

[Authorize]
[ApiController]
[Route("api/cart")]
[Route("api/[controller]")]
public class CartsController : ControllerBase
{
    private readonly ICartService _cartService;

    public CartsController(ICartService cartService)
    {
        _cartService = cartService;
    }

    /// <summary>
    /// Gets or creates the authenticated user's active shopping cart.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(CartDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CartDto>> GetCart(CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        var cart = await _cartService.GetOrCreateAsync(userId, cancellationToken);
        return Ok(cart);
    }

    /// <summary>
    /// Deletes the authenticated user's shopping cart and its items.
    /// </summary>
    [HttpDelete]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteCart(CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        bool deleted = await _cartService.DeleteAsync(userId, cancellationToken);

        if (!deleted)
            return NotFound();

        return NoContent();
    }

    /// <summary>
    /// Refreshes the UpdatedAt timestamp of the authenticated user's cart.
    /// </summary>
    [HttpPost("touch")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> TouchCart(CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        bool touched = await _cartService.TouchUpdatedAtAsync(userId, cancellationToken);

        if (!touched)
            return NotFound();

        return NoContent();
    }
}
