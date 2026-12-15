namespace Ecommerce.Core.Enums;

/// <summary>
/// Result of an atomic administrative status or role update on a user account.
/// </summary>
public enum UserAdminUpdateResult
{
    Success = 0,
    NotFound = 1,
    LastAdminProtected = 2
}
