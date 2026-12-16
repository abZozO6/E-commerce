using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BCrypt.Net;
using Ecommerce.Application_BAL_.DTOs.Common;
using Ecommerce.Application_BAL_.DTOs.Users;
using Ecommerce.Application_BAL_.Helpers;
using Ecommerce.Application_BAL_.Interfaces;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Enums;
using Ecommerce.Core.Exceptions;
using Ecommerce.Core.Interfaces;

namespace Ecommerce.Application_BAL_.Services;

public class UserService : IUserService
{
    public const int DefaultPageNumber = 1;
    public const int DefaultPageSize = 12;
    public const int MaxPageSize = 100;
    public const int MaxSearchTermLength = 200;
    private const int BcryptWorkFactor = 12;

    private readonly IUserRepository _userRepository;

    public UserService(IUserRepository userRepository)
    {
        _userRepository = userRepository
            ?? throw new ArgumentNullException(nameof(userRepository));
    }

    public async Task<UserProfileDto> GetMyProfileAsync(
        long userId,
        CancellationToken cancellationToken = default)
    {
        if (userId <= 0)
            throw new UnauthorizedException("Invalid user identity.");

        var user = await RequireActiveUserAsync(userId, cancellationToken);
        return MapToProfileDto(user);
    }

    public async Task<UserProfileDto> UpdateMyProfileAsync(
        long userId,
        UpdateUserProfileDto dto,
        CancellationToken cancellationToken = default)
    {
        if (userId <= 0)
            throw new UnauthorizedException("Invalid user identity.");

        ArgumentNullException.ThrowIfNull(dto);

        var fullName = UserInputValidator.NormalizeAndValidateFullName(dto.FullName);
        var email = UserInputValidator.NormalizeAndValidateEmail(dto.Email);

        var user = await RequireActiveUserAsync(userId, cancellationToken);

        if (!string.Equals(user.Email, email, StringComparison.OrdinalIgnoreCase) &&
            await _userRepository.EmailExistsAsync(email, excludeUserId: userId, cancellationToken: cancellationToken))
        {
            throw new ConflictException("An account with this email already exists.");
        }

        user.FullName = fullName;
        user.Email = email;

        bool updated = await _userRepository.UpdateProfileAsync(user, cancellationToken);
        if (!updated)
            throw new UnauthorizedException("User account is inactive or unavailable.");

        var refreshed = await RequireActiveUserAsync(userId, cancellationToken);
        return MapToProfileDto(refreshed);
    }

    public async Task ChangeMyPasswordAsync(
        long userId,
        ChangePasswordDto dto,
        CancellationToken cancellationToken = default)
    {
        if (userId <= 0)
            throw new UnauthorizedException("Invalid user identity.");

        ArgumentNullException.ThrowIfNull(dto);

        if (string.IsNullOrWhiteSpace(dto.CurrentPassword))
            throw new ArgumentException("Current password is required.");

        UserInputValidator.ValidatePassword(dto.NewPassword);

        if (string.Equals(dto.NewPassword, dto.CurrentPassword, StringComparison.Ordinal))
            throw new ArgumentException("New password must be different from the current password.");

        var user = await RequireActiveUserAsync(userId, cancellationToken);

        bool currentValid;
        try
        {
            currentValid = BCrypt.Net.BCrypt.Verify(dto.CurrentPassword, user.PasswordHash);
        }
        catch (SaltParseException)
        {
            currentValid = false;
        }

        if (!currentValid)
            throw new ValidationException("Current password is incorrect.");

        var newHash = BCrypt.Net.BCrypt.HashPassword(dto.NewPassword, BcryptWorkFactor);
        bool updated = await _userRepository.UpdatePasswordAsync(userId, newHash, cancellationToken);

        if (!updated)
            throw new UnauthorizedException("User account is inactive or unavailable.");
    }

    public async Task<PagedResult<AdminUserDto>> GetUsersAsync(
        string? role = null,
        bool? isActive = null,
        string? searchTerm = null,
        int pageNumber = DefaultPageNumber,
        int pageSize = DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        if (pageNumber < 1)
            throw new ArgumentException("Page number must be at least 1.");

        if (pageSize < 1 || pageSize > MaxPageSize)
            throw new ArgumentException($"Page size must be between 1 and {MaxPageSize}.");

        string? normalizedRole = string.IsNullOrWhiteSpace(role)
            ? null
            : UserInputValidator.NormalizeAndValidateRole(role);

        string? normalizedSearch = string.IsNullOrWhiteSpace(searchTerm)
            ? null
            : searchTerm.Trim();

        if (normalizedSearch?.Length > MaxSearchTermLength)
            throw new ArgumentException($"Search term cannot exceed {MaxSearchTermLength} characters.");

        var (items, totalCount) = await _userRepository.GetPagedAsync(
            normalizedRole,
            isActive,
            normalizedSearch,
            pageNumber,
            pageSize,
            cancellationToken);

        int totalPages = totalCount == 0
            ? 0
            : (int)Math.Ceiling(totalCount / (double)pageSize);

        return new PagedResult<AdminUserDto>
        {
            Items = items.Select(MapToAdminDto).ToList(),
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = totalCount,
            TotalPages = totalPages
        };
    }

    public async Task<AdminUserDto?> GetUserByIdForAdminAsync(
        long userId,
        CancellationToken cancellationToken = default)
    {
        if (userId <= 0)
            throw new ArgumentException("Invalid user ID.");

        var user = await _userRepository.GetByIdAsync(userId, cancellationToken);
        return user is null || user.IsDeleted ? null : MapToAdminDto(user);
    }

    public async Task<bool> SetUserActiveStatusAsync(
        long actingAdminUserId,
        long targetUserId,
        UpdateUserStatusDto dto,
        CancellationToken cancellationToken = default)
    {
        if (actingAdminUserId <= 0)
            throw new UnauthorizedException("Invalid administrator identity.");

        if (targetUserId <= 0)
            throw new ArgumentException("Invalid user ID.");

        ArgumentNullException.ThrowIfNull(dto);

        if (!dto.IsActive.HasValue)
            throw new ArgumentException("IsActive is required.");

        if (actingAdminUserId == targetUserId && !dto.IsActive.Value)
            throw new InvalidOperationException("Administrators cannot deactivate their own account.");

        var result = await _userRepository.SetActiveStatusForAdminAsync(
            targetUserId,
            dto.IsActive.Value,
            cancellationToken);

        return result switch
        {
            UserAdminUpdateResult.Success => true,
            UserAdminUpdateResult.NotFound => false,
            UserAdminUpdateResult.LastAdminProtected =>
                throw new InvalidOperationException("Cannot deactivate the last active administrator."),
            _ => throw new InvalidOperationException("Unexpected user status update result.")
        };
    }

    public async Task<bool> UpdateUserRoleAsync(
        long actingAdminUserId,
        long targetUserId,
        UpdateUserRoleDto dto,
        CancellationToken cancellationToken = default)
    {
        if (actingAdminUserId <= 0)
            throw new UnauthorizedException("Invalid administrator identity.");

        if (targetUserId <= 0)
            throw new ArgumentException("Invalid user ID.");

        ArgumentNullException.ThrowIfNull(dto);

        var canonicalRole = UserInputValidator.NormalizeAndValidateRole(dto.Role);

        if (actingAdminUserId == targetUserId &&
            !string.Equals(canonicalRole, "Admin", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Administrators cannot remove their own Admin role.");
        }

        var result = await _userRepository.UpdateRoleForAdminAsync(
            targetUserId,
            canonicalRole,
            cancellationToken);

        return result switch
        {
            UserAdminUpdateResult.Success => true,
            UserAdminUpdateResult.NotFound => false,
            UserAdminUpdateResult.LastAdminProtected =>
                throw new InvalidOperationException("Cannot remove Admin role from the last active administrator."),
            _ => throw new InvalidOperationException("Unexpected user role update result.")
        };
    }

    private async Task<User> RequireActiveUserAsync(long userId, CancellationToken cancellationToken)
    {
        var user = await _userRepository.GetByIdAsync(userId, cancellationToken);
        if (user is null || user.IsDeleted || !user.IsActive)
            throw new UnauthorizedException("User account is inactive or unavailable.");

        return user;
    }

    private static UserProfileDto MapToProfileDto(User user)
    {
        return new UserProfileDto
        {
            UserId = user.UserId,
            FullName = user.FullName,
            Email = user.Email,
            Role = user.Role,
            CreatedAt = user.CreatedAt
        };
    }

    private static AdminUserDto MapToAdminDto(User user)
    {
        return new AdminUserDto
        {
            UserId = user.UserId,
            FullName = user.FullName,
            Email = user.Email,
            Role = user.Role,
            IsActive = user.IsActive,
            IsLockedOut = user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTime.UtcNow,
            CreatedAt = user.CreatedAt
        };
    }
}
