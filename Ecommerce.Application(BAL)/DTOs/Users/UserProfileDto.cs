namespace Ecommerce.Application_BAL_.DTOs.Users;

/// <summary>
/// Safe self-service user profile response excluding sensitive security metadata.
/// </summary>
public class UserProfileDto
{
    public long UserId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}
