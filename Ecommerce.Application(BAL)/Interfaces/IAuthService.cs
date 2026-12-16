using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Application_BAL_.DTOs.Auth;

namespace Ecommerce.Application_BAL_.Interfaces;

public interface IAuthService
{
    Task<AuthResponseDto> RegisterAsync(RegisterDto dto, CancellationToken cancellationToken = default);

    Task<AuthResponseDto> LoginAsync(LoginDto dto, CancellationToken cancellationToken = default);
}
