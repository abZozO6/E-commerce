using System.ComponentModel.DataAnnotations;

namespace Ecommerce.Application_BAL_.DTOs.Users;

public class UpdateUserProfileDto
{
    [Required]
    [StringLength(150, MinimumLength = 3)]
    public string FullName { get; set; } = string.Empty;

    [Required]
    [EmailAddress]
    [MaxLength(256)]
    public string Email { get; set; } = string.Empty;
}
