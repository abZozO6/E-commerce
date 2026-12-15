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
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<CouponValidationDto>> ValidateCoupon(
        [FromQuery] [Required] [MaxLength(50)] string code,
        [FromQuery] [Range(typeof(decimal), "0.01", "9999999999999999.99")] decimal orderAmount)
    {
        var result = await _couponService.ValidateCouponAsync(code, orderAmount);
        return Ok(result);
    }

    /// <summary>
    /// Admin-only listing of all coupons.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpGet]
    public async Task<ActionResult<IEnumerable<CouponDto>>> GetAll()
    {
        var coupons = await _couponService.GetAllAsync();
        return Ok(coupons);
    }

    /// <summary>
    /// Admin-only lookup of a coupon by ID.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpGet("{id:long}")]
    public async Task<ActionResult<CouponDto>> GetById(long id)
    {
        var coupon = await _couponService.GetByIdAsync(id);

        if (coupon is null)
            return NotFound();

        return Ok(coupon);
    }

    /// <summary>
    /// Admin-only lookup of a coupon by code.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpGet("code/{code}")]
    public async Task<ActionResult<CouponDto>> GetByCode(string code)
    {
        var coupon = await _couponService.GetByCodeAsync(code);

        if (coupon is null)
            return NotFound();

        return Ok(coupon);
    }

    /// <summary>
    /// Admin-only endpoint to create a new coupon.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpPost]
    public async Task<ActionResult<CouponDto>> Create(CreateCouponDto dto)
    {
        var couponId = await _couponService.CreateAsync(dto);
        var coupon = await _couponService.GetByIdAsync(couponId);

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
    public async Task<IActionResult> Update(long id, UpdateCouponDto dto)
    {
        bool updated = await _couponService.UpdateAsync(id, dto);

        if (!updated)
            return NotFound();

        return NoContent();
    }

    /// <summary>
    /// Admin-only endpoint to delete an unused coupon.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id)
    {
        bool deleted = await _couponService.DeleteAsync(id);

        if (!deleted)
            return NotFound();

        return NoContent();
    }
}
