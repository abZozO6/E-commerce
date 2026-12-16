using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Enums;

namespace Ecommerce.Core.Interfaces;

public interface IUserRepository
{
    Task<User?> GetByIdAsync(long userId, CancellationToken cancellationToken = default);

    Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken = default);

    Task<IEnumerable<User>> GetAllAsync(bool includeDeleted = false, CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<User> Items, int TotalCount)> GetPagedAsync(
        string? role = null,
        bool? isActive = null,
        string? searchTerm = null,
        int pageNumber = 1,
        int pageSize = 12,
        CancellationToken cancellationToken = default);

    Task<bool> EmailExistsAsync(string email, long? excludeUserId = null, CancellationToken cancellationToken = default);

    Task<long> CreateAsync(User user, CancellationToken cancellationToken = default);

    Task<bool> UpdateProfileAsync(User user, CancellationToken cancellationToken = default);

    Task<bool> UpdateRoleAsync(long userId, string newRole, CancellationToken cancellationToken = default);

    Task<UserAdminUpdateResult> SetActiveStatusForAdminAsync(long userId, bool isActive, CancellationToken cancellationToken = default);

    Task<UserAdminUpdateResult> UpdateRoleForAdminAsync(long userId, string newRole, CancellationToken cancellationToken = default);

    Task<bool> UpdatePasswordAsync(long userId, string newPasswordHash, CancellationToken cancellationToken = default);

    Task<bool> SoftDeleteAsync(long userId, CancellationToken cancellationToken = default);

    Task<bool> RecordFailedLoginAttemptAsync(
        long userId,
        int maxAttempts,
        int lockoutMinutes,
        CancellationToken cancellationToken = default);

    Task<bool> ResetLoginAttemptsAsync(long userId, CancellationToken cancellationToken = default);
}
