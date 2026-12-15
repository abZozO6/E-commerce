using System.Net.Mail;
using System.Text;

namespace Ecommerce.Application_BAL_.Helpers;

internal static class UserInputValidator
{
    public const int MaxFullNameLength = 150;
    public const int MinFullNameLength = 3;
    public const int MaxEmailLength = 256;
    public const int MinPasswordLength = 8;
    public const int MaxPasswordBytes = 72;

    public static string NormalizeAndValidateFullName(string? fullName)
    {
        var normalized = fullName?.Trim();

        if (string.IsNullOrWhiteSpace(normalized) ||
            normalized.Length < MinFullNameLength ||
            normalized.Length > MaxFullNameLength)
        {
            throw new ArgumentException(
                $"Full name must be between {MinFullNameLength} and {MaxFullNameLength} characters.");
        }

        return normalized;
    }

    public static string NormalizeEmail(string? email) =>
        email?.Trim().ToLowerInvariant() ?? string.Empty;

    public static string NormalizeAndValidateEmail(string? email)
    {
        var normalized = NormalizeEmail(email);

        if (string.IsNullOrWhiteSpace(normalized) || normalized.Length > MaxEmailLength)
        {
            throw new ArgumentException("Invalid email address.");
        }

        try
        {
            var address = new MailAddress(normalized);

            if (!address.Address.Equals(normalized, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Invalid email address.");
            }
        }
        catch (FormatException)
        {
            throw new ArgumentException("Invalid email address.");
        }

        return normalized;
    }

    public static void ValidatePassword(string? password)
    {
        if (string.IsNullOrWhiteSpace(password) ||
            password.Length < MinPasswordLength)
        {
            throw new ArgumentException(
                $"Password must contain at least {MinPasswordLength} characters.");
        }

        if (Encoding.UTF8.GetByteCount(password) > MaxPasswordBytes)
        {
            throw new ArgumentException(
                $"Password cannot exceed {MaxPasswordBytes} UTF-8 bytes.");
        }
    }

    public static string NormalizeAndValidateRole(string? role)
    {
        if (string.IsNullOrWhiteSpace(role))
            throw new ArgumentException("Role is required.");

        var trimmed = role.Trim();

        if (string.Equals(trimmed, "Admin", StringComparison.OrdinalIgnoreCase))
            return "Admin";

        if (string.Equals(trimmed, "Customer", StringComparison.OrdinalIgnoreCase))
            return "Customer";

        throw new ArgumentException("Role must be 'Customer' or 'Admin'.");
    }
}
