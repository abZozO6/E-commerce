using System;
using System.Threading;
using System.Threading.Tasks;
using BCrypt.Net;
using Ecommerce.Application_BAL_.DTOs.Auth;
using Ecommerce.Application_BAL_.Helpers;
using Ecommerce.Application_BAL_.Interfaces;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Exceptions;
using Ecommerce.Core.Interfaces;

namespace Ecommerce.Application_BAL_.Services;

public class AuthService : IAuthService
{
    private readonly IUserRepository _userRepository;
    private readonly IJwtTokenGenerator _jwtTokenGenerator;

    private const int MaxFailedLoginAttempts = 5;
    private const int LockoutDurationMinutes = 15;
    private static readonly string DummyBcryptHash =
        BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N"), 12);

    public AuthService(
        IUserRepository userRepository,
        IJwtTokenGenerator jwtTokenGenerator)
    {
        _userRepository = userRepository;
        _jwtTokenGenerator = jwtTokenGenerator;
    }

    public async Task<AuthResponseDto> RegisterAsync(
        RegisterDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var fullName = UserInputValidator.NormalizeAndValidateFullName(dto.FullName);
        var email = UserInputValidator.NormalizeAndValidateEmail(dto.Email);
        var password = dto.Password;

        UserInputValidator.ValidatePassword(password);

        if (await _userRepository.EmailExistsAsync(email, cancellationToken: cancellationToken))
        {
            throw new ConflictException("An account with this email already exists.");
        }

        var passwordHash = BCrypt.Net.BCrypt.HashPassword(password, 12);

        var user = new User
        {
            FullName = fullName!,
            Email = email,
            PasswordHash = passwordHash,
            Role = "Customer",
            IsActive = true,
            IsDeleted = false,
            DeletedAt = null,
            CreatedAt = DateTime.UtcNow
        };

        var userId = await _userRepository.CreateAsync(user, cancellationToken);

        user.UserId = userId;

        return CreateAuthResponse(user);
    }

    public async Task<AuthResponseDto> LoginAsync(
        LoginDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var email = UserInputValidator.NormalizeEmail(dto.Email);

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(dto.Password))
        {
            throw new ArgumentException("Email and password are required.");
        }

        var user = await _userRepository.GetByEmailAsync(email, cancellationToken);

        if (user is null || user.IsDeleted || !user.IsActive)
        {
            BCrypt.Net.BCrypt.Verify(dto.Password, DummyBcryptHash);
            throw new UnauthorizedException("Invalid email or password.");
        }

        var lockoutEndUtc = user.LockoutEnd.HasValue
            ? (user.LockoutEnd.Value.Kind == DateTimeKind.Local
                ? user.LockoutEnd.Value.ToUniversalTime()
                : DateTime.SpecifyKind(user.LockoutEnd.Value, DateTimeKind.Utc))
            : (DateTime?)null;

        if (lockoutEndUtc.HasValue && lockoutEndUtc.Value > DateTime.UtcNow)
        {
            BCrypt.Net.BCrypt.Verify(dto.Password, DummyBcryptHash);
            throw new UnauthorizedException("Invalid email or password.");
        }

        bool passwordIsValid;

        try
        {
            passwordIsValid = BCrypt.Net.BCrypt.Verify(dto.Password, user.PasswordHash);
        }
        catch (SaltParseException)
        {
            passwordIsValid = false;
        }

        if (!passwordIsValid)
        {
            await _userRepository.RecordFailedLoginAttemptAsync(
                user.UserId,
                MaxFailedLoginAttempts,
                LockoutDurationMinutes,
                cancellationToken);

            throw new UnauthorizedException("Invalid email or password.");
        }

        var attemptsReset = await _userRepository.ResetLoginAttemptsAsync(user.UserId, cancellationToken);

        if (!attemptsReset)
        {
            throw new UnauthorizedException("Invalid email or password.");
        }

        return CreateAuthResponse(user);
    }

    private AuthResponseDto CreateAuthResponse(User user)
    {
        var token = _jwtTokenGenerator.GenerateToken(user, out var expiresAt);

        return new AuthResponseDto
        {
            UserId = user.UserId,
            FullName = user.FullName,
            Email = user.Email,
            Role = user.Role,
            Token = token,
            ExpiresAt = expiresAt
        };
    }
}
