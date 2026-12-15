using System.ComponentModel.DataAnnotations;

namespace Ecommerce.Application_BAL_.DTOs.Users;

public class ChangePasswordDto
{
    [Required]
    public string CurrentPassword { get; set; } = string.Empty;

    [Required]
    [MinLength(8)]
    [MaxLength(72)]
    public string NewPassword { get; set; } = string.Empty;
}
