using System.Text.Json;
using System.Text.Json.Serialization;
using Roma.Core.Days;

namespace Roma.Core.Sync;

/// <summary>The JSON that the app and the server exchange. Unknown, repeated and missing members are errors.</summary>
public static class SyncJson
{
    public static JsonSerializerOptions Options { get; } = MakeOptions();

    /// <exception cref="JsonException">The value does not fit the field.</exception>
    internal static object? Read(JsonElement json, SyncField field)
    {
        object? value;
        try
        {
            value = json.Deserialize(field.Type, Options);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            // The inner message can quote the value, which does not belong in a log.
            throw new JsonException($"The value is not a {(Nullable.GetUnderlyingType(field.Type) ?? field.Type).Name}.");
        }

        return value switch
        {
            null when !field.IsNullable => throw new JsonException("The value cannot be null."),
            DateTime { Kind: not DateTimeKind.Utc } => throw new JsonException("The time must be in UTC and end in Z."),
            // Postgres cannot store this character.
            string text when text.Contains('\0') => throw new JsonException("The text has a null character."),
            // The converter reads "Paused, Stopped" as the two numbers put together, which can be a third name.
            Enum name when name.ToString() != json.GetString() => throw new JsonException("The value is not one of the names."),
            false when field.Name == SyncTable.IsDeleted => throw new JsonException("A deleted row cannot come back."),
            _ => value,
        };
    }

    private static JsonSerializerOptions MakeOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerOptions.Strict)
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Converters = { new JsonStringEnumConverter(allowIntegerValues: false), new TimerSetupConverter() },
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }

    /// <summary>Makes a setup only through its own factories, so that its limits hold.</summary>
    private sealed class TimerSetupConverter : JsonConverter<TimerSetup>
    {
        // The kind is plain text here, so that only the exact name of a kind equals the parts of the setup made from it.
        private sealed record Parts(string Kind, int FocusMinutes, int BreakMinutes, int Rounds);

        public override TimerSetup Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var parts = JsonSerializer.Deserialize<Parts>(ref reader, options)!;
            try
            {
                var setup = parts.Kind == nameof(TimerKind.Countdown)
                    ? TimerSetup.Countdown(parts.FocusMinutes)
                    : TimerSetup.FocusRounds(parts.FocusMinutes, parts.BreakMinutes, parts.Rounds);
                return ToParts(setup) == parts ? setup : throw new JsonException();
            }
            catch (ArgumentOutOfRangeException error)
            {
                throw new JsonException(null, error);
            }
        }

        public override void Write(Utf8JsonWriter writer, TimerSetup setup, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, ToParts(setup), options);

        private static Parts ToParts(TimerSetup setup) => new(setup.Kind.ToString(), setup.FocusMinutes, setup.BreakMinutes, setup.Rounds);
    }
}
