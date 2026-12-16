using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Application_BAL_.DTOs.Common;
using Ecommerce.Application_BAL_.DTOs.Users;

namespace Ecommerce.Application_BAL_.Interfaces;

public interface IUserService
{
    Task<UserProfileDto> GetMyProfileAsync(long userId, CancellationToken cancellationToken = default);

    Task<UserProfileDto> UpdateMyProfileAsync(long userId, UpdateUserProfileDto dto, CancellationToken cancellationToken = default);

    Task ChangeMyPasswordAsync(long userId, ChangePasswordDto dto, CancellationToken cancellationToken = default);

    Task<PagedResult<AdminUserDto>> GetUsersAsync(
        string? role = null,
        bool? isActive = null,
        string? searchTerm = null,
        int pageNumber = 1,
        int pageSize = 12,
        CancellationToken cancellationToken = default);

    Task<AdminUserDto?> GetUserByIdForAdminAsync(long userId, CancellationToken cancellationToken = default);

    Task<bool> SetUserActiveStatusAsync(long actingAdminUserId, long targetUserId, UpdateUserStatusDto dto, CancellationToken cancellationToken = default);

    Task<bool> UpdateUserRoleAsync(long actingAdminUserId, long targetUserId, UpdateUserRoleDto dto, CancellationToken cancellationToken = default);
}
