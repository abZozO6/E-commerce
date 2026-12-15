namespace Ecommerce.Application_BAL_.DTOs.Users;

/// <summary>
/// Administrative user view excluding password hashes and soft-delete / attempt-count internals.
/// </summary>
public class AdminUserDto
{
    public long UserId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public bool IsLockedOut { get; set; }
    public DateTime CreatedAt { get; set; }
}
