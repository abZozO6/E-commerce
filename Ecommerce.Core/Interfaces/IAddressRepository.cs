using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Core.Entities;

namespace Ecommerce.Core.Interfaces
{
    public interface IAddressRepository
    {
        Task<Address?> GetByIdAsync(long addressId, CancellationToken cancellationToken = default);

        Task<IEnumerable<Address>> GetByUserIdAsync(long userId, CancellationToken cancellationToken = default);

        Task<long> CreateAsync(Address address, CancellationToken cancellationToken = default);

        Task<bool> UpdateAsync(Address address, CancellationToken cancellationToken = default);

        Task<bool> DeleteAsync(long addressId, long userId, CancellationToken cancellationToken = default);

        Task<bool> SetDefaultAddressAsync(long addressId, long userId, CancellationToken cancellationToken = default);
    }
}