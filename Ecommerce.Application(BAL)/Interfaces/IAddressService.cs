using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Application_BAL_.DTOs.Addresses;

namespace Ecommerce.Application_BAL_.Interfaces;

public interface IAddressService
{
    Task<AddressDto?> GetByIdAsync(long addressId, long userId, CancellationToken cancellationToken = default);

    Task<IEnumerable<AddressDto>> GetByUserIdAsync(long userId, CancellationToken cancellationToken = default);

    Task<AddressDto> CreateAsync(long userId, CreateAddressDto dto, CancellationToken cancellationToken = default);

    Task<bool> UpdateAsync(long addressId, long userId, UpdateAddressDto dto, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(long addressId, long userId, CancellationToken cancellationToken = default);

    Task<bool> SetDefaultAddressAsync(long addressId, long userId, CancellationToken cancellationToken = default);
}
