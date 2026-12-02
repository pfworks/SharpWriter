using System.Globalization;
using System.Text.Json;

namespace pathfinder;

/// <summary>Reading Foundry's JSON by path, forgiving of what is not there: a missing value is null, not an error.</summary>
internal static class J
{
    public static JsonElement? At(this JsonElement element, params string[] path)
    {
        var e = element;
        foreach (var p in path)
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(p, out e)) return null;
        }
        return e.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ? null : e;
    }

    public static string Str(this JsonElement element, params string[] path) =>
        element.At(path) is { } e ? e.ValueKind switch
        {
            JsonValueKind.String => e.GetString() ?? "",
            JsonValueKind.Number => e.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => "",
        } : "";

    public static int? Int(this JsonElement element, params string[] path)
    {
        if (element.At(path) is not { } e) return null;
        if (e.ValueKind == JsonValueKind.Number && e.TryGetDouble(out var d)) return (int)Math.Round(d);
        if (e.ValueKind == JsonValueKind.String && int.TryParse(e.GetString()?.TrimStart('+'), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return n;
        return null;
    }

    public static bool Bool(this JsonElement element, params string[] path) => element.At(path) is { ValueKind: JsonValueKind.True };

    public static IEnumerable<JsonElement> Array(this JsonElement element, params string[] path) =>
        element.At(path) is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray() : Enumerable.Empty<JsonElement>();

    public static IEnumerable<string> Strings(this JsonElement element, params string[] path) =>
        element.Array(path).Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString() ?? "").Where(s => s.Length > 0);

    public static IEnumerable<JsonProperty> Properties(this JsonElement element, params string[] path) =>
        element.At(path) is { ValueKind: JsonValueKind.Object } o ? o.EnumerateObject() : Enumerable.Empty<JsonProperty>();

    public static string Signed(int value) => value < 0 ? "−" + (-value).ToString(CultureInfo.InvariantCulture) : "+" + value.ToString(CultureInfo.InvariantCulture);
}
