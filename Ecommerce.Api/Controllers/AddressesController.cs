using Ecommerce.API.Extensions;
using Ecommerce.Application_BAL_.DTOs.Addresses;
using Ecommerce.Application_BAL_.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce.API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class AddressesController : ControllerBase
{
    private readonly IAddressService _addressService;

    public AddressesController(IAddressService addressService)
    {
        _addressService = addressService;
    }

    /// <summary>
    /// Returns all shipping addresses belonging to the authenticated user.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<AddressDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IEnumerable<AddressDto>>> GetAll(CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        var addresses = await _addressService.GetByUserIdAsync(userId, cancellationToken);
        return Ok(addresses);
    }

    /// <summary>
    /// Returns a specific shipping address owned by the authenticated user.
    /// </summary>
    [HttpGet("{id:long}")]
    [ProducesResponseType(typeof(AddressDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AddressDto>> GetById(long id, CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        var address = await _addressService.GetByIdAsync(id, userId, cancellationToken);

        if (address is null)
            return NotFound();

        return Ok(address);
    }

    /// <summary>
    /// Creates a new shipping address for the authenticated user.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(AddressDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AddressDto>> Create(CreateAddressDto dto, CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        var address = await _addressService.CreateAsync(userId, dto, cancellationToken);

        return CreatedAtAction(
            nameof(GetById),
            new { id = address.AddressId },
            address);
    }

    /// <summary>
    /// Updates an existing shipping address owned by the authenticated user.
    /// </summary>
    [HttpPut("{id:long}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(long id, UpdateAddressDto dto, CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        bool updated = await _addressService.UpdateAsync(id, userId, dto, cancellationToken);

        if (!updated)
            return NotFound();

        return NoContent();
    }

    /// <summary>
    /// Deletes a shipping address owned by the authenticated user.
    /// </summary>
    [HttpDelete("{id:long}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(long id, CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        bool deleted = await _addressService.DeleteAsync(id, userId, cancellationToken);

        if (!deleted)
            return NotFound();

        return NoContent();
    }

    /// <summary>
    /// Sets the specified shipping address as the authenticated user's default address.
    /// </summary>
    [HttpPatch("{id:long}/default")]
    [HttpPut("{id:long}/default")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SetDefault(long id, CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        bool updated = await _addressService.SetDefaultAddressAsync(id, userId, cancellationToken);

        if (!updated)
            return NotFound();

        return NoContent();
    }
}
