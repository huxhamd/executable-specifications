using System.Text.Json;
using System.Text.Json.Nodes;

namespace acceptance.Core.Drivers;

internal abstract class ContractObject(JsonObject json, string description)
{
    protected T Value<T>(string field) where T : notnull =>
        Field(field) is { } node
            ? Convert<T>(field, node)
            : throw new ContractViolationException($"{description}'s '{field}' is null");

    protected T ValueOrNull<T>(string field)
    {
        if (default(T) is not null)
            throw new InvalidOperationException(
                $"ValueOrNull needs a nullable type, such as {typeof(T).Name}?; use Value for '{field}'.");

        return Field(field) is { } node ? Convert<T>(field, node) : default!;
    }

    public static T Parse<T>(string body, Func<JsonObject, T> read) =>
        ParseNode(body) is JsonObject json
            ? read(json)
            : throw new ContractViolationException($"expected a JSON object, got: {Snippet(body)}");

    public static IReadOnlyList<T> ParseArray<T>(string body, Func<JsonObject, T> read) =>
        ParseNode(body) is JsonArray array && array.All(item => item is JsonObject)
            ? [.. array.Select(item => read((JsonObject)item!))]
            : throw new ContractViolationException($"expected a JSON array of objects, got: {Snippet(body)}");

    private JsonNode? Field(string field) =>
        json.TryGetPropertyValue(field, out var node)
            ? node
            : throw new ContractViolationException($"{description} has no '{field}'");

    private T Convert<T>(string field, JsonNode node)
    {
        try
        {
            return node.Deserialize<T>()!;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            throw new ContractViolationException(
                $"{description}'s '{field}' isn't of type {typeof(T).Name}: {node.ToJsonString()}");
        }
    }

    private static JsonNode? ParseNode(string body)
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

    internal static string Snippet(string body) =>
        body.Length == 0 ? "an empty body" : body.Length <= 200 ? body : $"{body[..200]}...";
}
