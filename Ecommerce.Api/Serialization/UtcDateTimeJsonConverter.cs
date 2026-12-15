using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ecommerce.API.Serialization;

/// <summary>
/// Serializes and deserializes <see cref="DateTime"/> values consistently as UTC ISO-8601 (<c>Z</c>),
/// normalizing <see cref="DateTimeKind.Unspecified"/> timestamps read from SQL Server <c>DATETIME2</c>.
/// </summary>
public sealed class UtcDateTimeJsonConverter : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var value = reader.GetDateTime();
        return NormalizeUtc(value);
    }

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
    {
        var utc = NormalizeUtc(value);
        writer.WriteStringValue(utc.ToString("O", CultureInfo.InvariantCulture));
    }

    private static DateTime NormalizeUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
