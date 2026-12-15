using Ecommerce.Application_BAL_.DTOs.Common;
using Ecommerce.Application_BAL_.DTOs.Users;

namespace Ecommerce.Application_BAL_.Interfaces;

public interface IUserService
{
    Task<UserProfileDto> GetMyProfileAsync(long userId);

    Task<UserProfileDto> UpdateMyProfileAsync(long userId, UpdateUserProfileDto dto);

    Task ChangeMyPasswordAsync(long userId, ChangePasswordDto dto);

    Task<PagedResult<AdminUserDto>> GetUsersAsync(
        string? role = null,
        bool? isActive = null,
        string? searchTerm = null,
        int pageNumber = 1,
        int pageSize = 12);

    Task<AdminUserDto?> GetUserByIdForAdminAsync(long userId);

    Task<bool> SetUserActiveStatusAsync(long actingAdminUserId, long targetUserId, UpdateUserStatusDto dto);

    Task<bool> UpdateUserRoleAsync(long actingAdminUserId, long targetUserId, UpdateUserRoleDto dto);
}
