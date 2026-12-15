using System.Collections.Generic;
using System.Threading.Tasks;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Enums;

namespace Ecommerce.Core.Interfaces;

public interface IUserRepository
{
    Task<User?> GetByIdAsync(long userId);

    Task<User?> GetByEmailAsync(string email);

    Task<IEnumerable<User>> GetAllAsync(bool includeDeleted = false);

    Task<(IReadOnlyList<User> Items, int TotalCount)> GetPagedAsync(
        string? role = null,
        bool? isActive = null,
        string? searchTerm = null,
        int pageNumber = 1,
        int pageSize = 12);

    Task<bool> EmailExistsAsync(string email, long? excludeUserId = null);

    Task<long> CreateAsync(User user);

    Task<bool> UpdateProfileAsync(User user);

    Task<bool> UpdateRoleAsync(long userId, string newRole);

    Task<UserAdminUpdateResult> SetActiveStatusForAdminAsync(long userId, bool isActive);

    Task<UserAdminUpdateResult> UpdateRoleForAdminAsync(long userId, string newRole);

    Task<bool> UpdatePasswordAsync(long userId, string newPasswordHash);

    Task<bool> SoftDeleteAsync(long userId);

    Task<bool> RecordFailedLoginAttemptAsync(
    long userId,
    int maxAttempts,
    int lockoutMinutes);

    Task<bool> ResetLoginAttemptsAsync(long userId);
}
