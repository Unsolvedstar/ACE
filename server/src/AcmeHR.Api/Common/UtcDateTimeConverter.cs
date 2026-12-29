using System.Text.Json;
using System.Text.Json.Serialization;

namespace AcmeHR.Api.Common;

/// <summary>
/// The database only accepts times in UTC. One with an offset, such as 08:00+02:00, is converted. One without
/// any is taken to be UTC already.
/// </summary>
public class UtcDateTimeConverter : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var value = reader.GetDateTime();
        return value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
            : value.ToUniversalTime();
    }

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}
