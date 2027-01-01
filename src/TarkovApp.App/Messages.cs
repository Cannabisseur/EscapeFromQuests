using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace TarkovApp.App;

/// <summary>A request that cannot be answered. The message is shown to the player.</summary>
public sealed class ContractException(string message) : Exception(message);

/// <summary>One request of the interface: <c>{ "id", "method", "params" }</c>.</summary>
internal sealed record Request(JsonElement Id, string Method, JsonElement Params)
{
    public JsonElement Value(string name) =>
        Params.ValueKind == JsonValueKind.Object && Params.TryGetProperty(name, out var value)
            ? value
            : throw new ContractException($"The request needs \"{name}\".");

    public string Text(string name) =>
        Value(name) is { ValueKind: JsonValueKind.String } value && value.GetString() is { Length: > 0 } text
            ? text
            : throw new ContractException($"\"{name}\" must be text.");

    public string? TextOrNull(string name) => Value(name).ValueKind switch
    {
        JsonValueKind.Null => null,
        JsonValueKind.String => Value(name).GetString(),
        _ => throw new ContractException($"\"{name}\" must be text or null."),
    };

    public bool Flag(string name) => Value(name).ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => throw new ContractException($"\"{name}\" must be true or false."),
    };

    /// <summary>A whole number, or null when it is null or left out.</summary>
    public int? NumberOrNull(string name)
    {
        if (Params.ValueKind != JsonValueKind.Object || !Params.TryGetProperty(name, out var value)
            || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number
            : throw new ContractException($"\"{name}\" must be a whole number or null.");
    }
}

internal static class Messages
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>False for anything that is not a request with an id to answer.</summary>
    public static bool TryParse(string message, [NotNullWhen(true)] out Request? request)
    {
        request = null;
        try
        {
            using var document = JsonDocument.Parse(message);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("id", out var id)
                || id.ValueKind is not (JsonValueKind.Number or JsonValueKind.String)
                || !root.TryGetProperty("method", out var method)
                || method.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            var parameters = root.TryGetProperty("params", out var value) ? value.Clone() : default;
            request = new Request(id.Clone(), method.GetString()!, parameters);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static string Reply(JsonElement id, object? result) => Serialize(new { id, result });

    public static string Error(JsonElement id, string message) => Serialize(new { id, error = new { message } });

    public static string Event(string name, object? data) => Serialize(new { @event = name, data });

    public static string Serialize(object value) => JsonSerializer.Serialize(value, value.GetType(), Json);
}
