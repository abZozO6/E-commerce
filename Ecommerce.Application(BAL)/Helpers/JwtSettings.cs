using System.Text;

namespace Ecommerce.Application_BAL_.Helpers
{
    public class JwtSettings
    {
        public const string SectionName = "JwtSettings";

        public string Key { get; set; } = string.Empty;
        public string Issuer { get; set; } = string.Empty;
        public string Audience { get; set; } = string.Empty;
        public int ExpirationMinutes { get; set; } = 60;

        public void Validate()
        {
            if (string.IsNullOrWhiteSpace(Key) ||
                Encoding.UTF8.GetByteCount(Key) < 32)
            {
                throw new InvalidOperationException(
                    "JWT signing key must be at least 32 bytes.");
            }

            if (string.IsNullOrWhiteSpace(Issuer) ||
                string.IsNullOrWhiteSpace(Audience) ||
                ExpirationMinutes <= 0)
            {
                throw new InvalidOperationException(
                    "JWT settings are invalid.");
            }
        }
    }
}
