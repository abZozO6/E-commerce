using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Interfaces;

namespace Ecommerce.Application_BAL_.Helpers;

internal static class UserValidationHelper
{
    public static async Task<User> EnsureActiveUserAsync(
        IUserRepository userRepository,
        long userId,
        CancellationToken cancellationToken = default)
    {
        if (userId <= 0)
            throw new ArgumentOutOfRangeException(nameof(userId), "Invalid user ID.");

        var user = await userRepository.GetByIdAsync(userId, cancellationToken);

        if (user is null || user.IsDeleted)
            throw new KeyNotFoundException("User was not found.");

        if (!user.IsActive)
            throw new InvalidOperationException("User account is inactive.");

        return user;
    }
}
