using System.ComponentModel.DataAnnotations;
using Ecommerce.Application_BAL_.DTOs.Coupons;
using Ecommerce.Application_BAL_.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Ecommerce.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class CouponsController : ControllerBase
{
    private readonly ICouponService _couponService;

    public CouponsController(ICouponService couponService)
    {
        _couponService = couponService;
    }

    /// <summary>
    /// Validates a coupon code against the supplied order amount.
    /// </summary>
    [Authorize]
    [EnableRateLimiting("CouponValidation")]
    [HttpPost("validate")]
    [ProducesResponseType(typeof(CouponValidationDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<CouponValidationDto>> ValidateCoupon(
        [FromQuery] [Required] [MaxLength(50)] string code,
        [FromQuery] [Range(typeof(decimal), "0.01", "9999999999999999.99")] decimal orderAmount,
        CancellationToken cancellationToken = default)
    {
        var result = await _couponService.ValidateCouponAsync(code, orderAmount, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Admin-only listing of all coupons.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<CouponDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<IEnumerable<CouponDto>>> GetAll(CancellationToken cancellationToken = default)
    {
        var coupons = await _couponService.GetAllAsync(cancellationToken);
        return Ok(coupons);
    }

    /// <summary>
    /// Admin-only lookup of a coupon by ID.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpGet("{id:long}")]
    [ProducesResponseType(typeof(CouponDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CouponDto>> GetById(long id, CancellationToken cancellationToken = default)
    {
        var coupon = await _couponService.GetByIdAsync(id, cancellationToken);

        if (coupon is null)
            return NotFound();

        return Ok(coupon);
    }

    /// <summary>
    /// Admin-only lookup of a coupon by code.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpGet("code/{code}")]
    [ProducesResponseType(typeof(CouponDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CouponDto>> GetByCode(string code, CancellationToken cancellationToken = default)
    {
        var coupon = await _couponService.GetByCodeAsync(code, cancellationToken);

        if (coupon is null)
            return NotFound();

        return Ok(coupon);
    }

    /// <summary>
    /// Admin-only endpoint to create a new coupon.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpPost]
    [ProducesResponseType(typeof(CouponDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CouponDto>> Create(CreateCouponDto dto, CancellationToken cancellationToken = default)
    {
        var couponId = await _couponService.CreateAsync(dto, cancellationToken);
        var coupon = await _couponService.GetByIdAsync(couponId, cancellationToken);

        return CreatedAtAction(
            nameof(GetById),
            new { id = couponId },
            coupon);
    }

    /// <summary>
    /// Admin-only endpoint to update an existing coupon.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpPut("{id:long}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(long id, UpdateCouponDto dto, CancellationToken cancellationToken = default)
    {
        bool updated = await _couponService.UpdateAsync(id, dto, cancellationToken);

        if (!updated)
            return NotFound();

        return NoContent();
    }

    /// <summary>
    /// Admin-only endpoint to delete an unused coupon.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpDelete("{id:long}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(long id, CancellationToken cancellationToken = default)
    {
        bool deleted = await _couponService.DeleteAsync(id, cancellationToken);

        if (!deleted)
            return NotFound();

        return NoContent();
    }
}
