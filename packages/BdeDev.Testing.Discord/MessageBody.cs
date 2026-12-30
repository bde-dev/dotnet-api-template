using System.Text.Json;
using System.Text.Json.Nodes;

namespace BdeDev.Testing.Discord;

internal static class MessageBody
{
    private static readonly string[] _readable = ["content", "title", "description", "name", "label", "placeholder", "text"];

    public static IEnumerable<string> Texts(string body) =>
        ObjectsIn(Parse(body)).SelectMany(TextsOf).Where(text => text.Length > 0);

    public static IEnumerable<DiscordComponent> Components(string body) =>
        ObjectsIn(Parse(body))
            .Where(part => TextAt(part, "custom_id") is not null)
            .Select(part => new DiscordComponent(
                TextAt(part, "custom_id")!,
                TextAt(part, "label") ?? TextAt(part, "placeholder") ?? TextAt(part, "title") ?? "",
                part["disabled"]?.GetValueKind() is JsonValueKind.True));

    private static IEnumerable<string> TextsOf(JsonObject part)
    {
        foreach (var (name, value) in part)
        {
            var isFieldValue = string.Equals(name, "value", StringComparison.Ordinal) && part.ContainsKey("name");
            if ((isFieldValue || _readable.Contains(name, StringComparer.Ordinal)) && value?.GetValueKind() is JsonValueKind.String)
            {
                yield return value.GetValue<string>();
            }
        }
    }

    private static IEnumerable<JsonObject> ObjectsIn(JsonNode? node) => node switch
    {
        JsonObject part => part.SelectMany(property => ObjectsIn(property.Value)).Prepend(part),
        JsonArray parts => parts.SelectMany(ObjectsIn),
        _ => [],
    };

    private static string? TextAt(JsonObject part, string name) =>
        part[name] is { } value && value.GetValueKind() is JsonValueKind.String ? value.GetValue<string>() : null;

    private static JsonNode? Parse(string body)
    {
        try
        {
            return JsonNode.Parse(body);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
