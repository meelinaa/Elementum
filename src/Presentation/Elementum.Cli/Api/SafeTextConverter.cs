using System.Text.Json;
using System.Text.Json.Serialization;

namespace Elementum.Cli.Api;

/// <summary>
/// Replaces the control characters in all texts of an answer. Otherwise, another server could change the terminal, for
/// example its colors, or add lines to the log file.
/// </summary>
internal sealed class SafeTextConverter : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        Clean(reader.GetString()!);

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);

    public static string Clean(string text) =>
        text.Any(char.IsControl) ? string.Concat(text.Select(character => char.IsControl(character) ? ' ' : character)) : text;
}
