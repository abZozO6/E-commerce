using System.ComponentModel.DataAnnotations;

namespace Ecommerce.Application_BAL_.DTOs.Addresses;

public class CreateAddressDto
{
    [MaxLength(50)]
    public string? Label { get; set; }

    [Required]
    [MaxLength(100)]
    public string City { get; set; } = string.Empty;

    [Required]
    [MaxLength(200)]
    public string Street { get; set; } = string.Empty;

    [Required]
    [MaxLength(30)]
    public string Phone { get; set; } = string.Empty;

    [MaxLength(200)]
    public string? BuildingDetails { get; set; }

    public bool IsDefault { get; set; }
}
