using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using AcmeHR.Domain.Enums;

namespace AcmeHR.Infrastructure.Agents;

/// <summary>
/// Reads JSON that was written by a language model. Those don't always stick to the format they were
/// given: something that isn't known may be "none" instead of left out, and a status "in progress" instead
/// of its number.
/// </summary>
internal static class ModelJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new OptionalConverter<Guid>(Guid.Parse), new OptionalConverter<DateOnly>(ReadDate), new StatusConverter() },
    };

    private static DateOnly ReadDate(string text) =>
        DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private sealed class OptionalConverter<T>(Func<string, T> parse) : JsonConverter<T?> where T : struct
    {
        private static readonly string[] NotGiven = ["", "none", "null", "unassigned", "n/a", "unknown"];

        public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
            {
                return null;
            }

            var text = reader.TokenType == JsonTokenType.String ? reader.GetString()!.Trim() : throw new JsonException();
            if (NotGiven.Contains(text, StringComparer.OrdinalIgnoreCase))
            {
                return null;
            }

            try
            {
                return parse(text);
            }
            catch (FormatException ex)
            {
                throw new JsonException(ex.Message, ex);
            }
        }

        public override void Write(Utf8JsonWriter writer, T? value, JsonSerializerOptions options) =>
            throw new NotSupportedException();
    }

    private sealed class StatusConverter : JsonConverter<BoardTaskStatus?>
    {
        public override BoardTaskStatus? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var text = reader.TokenType switch
            {
                JsonTokenType.Null => null,
                JsonTokenType.String => reader.GetString()!.Replace(" ", string.Empty).Replace("_", string.Empty),
                JsonTokenType.Number => reader.GetInt32().ToString(),
                _ => throw new JsonException(),
            };

            return text is null ? null
                : Enum.TryParse<BoardTaskStatus>(text, ignoreCase: true, out var status) && Enum.IsDefined(status) ? status
                : throw new JsonException();
        }

        public override void Write(Utf8JsonWriter writer, BoardTaskStatus? value, JsonSerializerOptions options) =>
            throw new NotSupportedException();
    }
}
