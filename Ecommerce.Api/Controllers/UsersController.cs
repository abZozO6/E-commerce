using Ecommerce.API.Extensions;
using Ecommerce.Application_BAL_.DTOs.Common;
using Ecommerce.Application_BAL_.DTOs.Users;
using Ecommerce.Application_BAL_.Interfaces;
using Ecommerce.Application_BAL_.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce.API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class UsersController : ControllerBase
{
    private readonly IUserService _userService;

    public UsersController(IUserService userService)
    {
        _userService = userService;
    }

    /// <summary>
    /// Returns the authenticated user's profile.
    /// </summary>
    [HttpGet("me")]
    [ProducesResponseType(typeof(UserProfileDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<UserProfileDto>> GetMe(CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        var profile = await _userService.GetMyProfileAsync(userId, cancellationToken);
        return Ok(profile);
    }

    /// <summary>
    /// Updates the authenticated user's permitted profile fields (FullName and Email).
    /// </summary>
    [HttpPut("me")]
    [ProducesResponseType(typeof(UserProfileDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<UserProfileDto>> UpdateMe(
        UpdateUserProfileDto dto,
        CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        var updated = await _userService.UpdateMyProfileAsync(userId, dto, cancellationToken);
        return Ok(updated);
    }

    /// <summary>
    /// Changes the authenticated user's password after verifying the current password.
    /// </summary>
    [HttpPut("me/password")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ChangeMyPassword(
        ChangePasswordDto dto,
        CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        await _userService.ChangeMyPasswordAsync(userId, dto, cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Admin-only paginated list of non-deleted users with optional role, active status, and search filters.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<AdminUserDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<AdminUserDto>>> GetAll(
        [FromQuery] string? role = null,
        [FromQuery] bool? isActive = null,
        [FromQuery] string? searchTerm = null,
        [FromQuery] int pageNumber = UserService.DefaultPageNumber,
        [FromQuery] int pageSize = UserService.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var users = await _userService.GetUsersAsync(
            role,
            isActive,
            searchTerm,
            pageNumber,
            pageSize,
            cancellationToken);

        return Ok(users);
    }

    /// <summary>
    /// Admin-only lookup of a user by identifier.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpGet("{id:long}")]
    [ProducesResponseType(typeof(AdminUserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AdminUserDto>> GetById(long id, CancellationToken cancellationToken = default)
    {
        var user = await _userService.GetUserByIdForAdminAsync(id, cancellationToken);

        if (user is null)
            return NotFound();

        return Ok(user);
    }

    /// <summary>
    /// Admin-only endpoint to activate or deactivate a user account (prevents self/last-admin lockout).
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpPut("{id:long}/status")]
    [HttpPatch("{id:long}/status")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SetActiveStatus(
        long id,
        UpdateUserStatusDto dto,
        CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var actingAdminUserId))
            return Unauthorized();

        bool updated = await _userService.SetUserActiveStatusAsync(actingAdminUserId, id, dto, cancellationToken);

        if (!updated)
            return NotFound();

        return NoContent();
    }

    /// <summary>
    /// Admin-only endpoint to update a user's role (prevents self/last-admin demotion).
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpPut("{id:long}/role")]
    [HttpPatch("{id:long}/role")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateRole(
        long id,
        UpdateUserRoleDto dto,
        CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var actingAdminUserId))
            return Unauthorized();

        bool updated = await _userService.UpdateUserRoleAsync(actingAdminUserId, id, dto, cancellationToken);

        if (!updated)
            return NotFound();

        return NoContent();
    }
}
