using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace gView.Pipe.Razor.Forms;

/// <summary>Conversions between JSON parameter values and the text shown in input fields.</summary>
static public class PipeJsonText
{
    // shown to people: + < > & and non-ASCII stay as they are instead of \uXXXX; still valid JSON (Blazor escapes the HTML)
    static private readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Strings are shown raw, everything else as JSON.</summary>
    static public string ToText(JsonNode? value)
        => value switch
        {
            null => "",
            JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
            _ => value.ToJsonString()
        };

    static public string ToIndentedJson(JsonNode? value) => value?.ToJsonString(Indented) ?? "null";

    /// <summary>
    /// A copy for display with arrays cut after <paramref name="maxArray"/> elements and long texts after
    /// <paramref name="maxText"/> characters, e.g. the coordinates of a large polygon (ADR 0045);
    /// <paramref name="shortened"/> tells whether anything was cut.
    /// </summary>
    static public JsonNode? Shorten(JsonNode? value, out bool shortened, int maxArray = 20, int maxText = 2000)
    {
        var cut = false;
        JsonNode? Copy(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject obj:
                    var copy = new JsonObject();
                    foreach (var (name, child) in obj)
                    {
                        copy[name] = Copy(child);
                    }
                    return copy;
                case JsonArray array:
                    var result = new JsonArray(array.Take(maxArray).Select(Copy).ToArray());
                    if (array.Count > maxArray)
                    {
                        cut = true;
                        result.Add($"… {array.Count - maxArray:N0} more entries");
                    }
                    return result;
                case JsonValue text when text.GetValueKind() == System.Text.Json.JsonValueKind.String && text.GetValue<string>().Length > maxText:
                    cut = true;
                    var s = text.GetValue<string>();
                    return $"{s[..maxText]}… ({s.Length - maxText:N0} more characters)";
                default:
                    return node?.DeepClone();
            }
        }

        var shortenedValue = Copy(value);
        shortened = cut;
        return shortenedValue;
    }

    /// <summary>
    /// Text typed by the user to a JSON value: expressions and plain words stay strings,
    /// valid JSON (numbers, true, objects, …) becomes typed. Empty text is null.
    /// </summary>
    static public JsonNode? FromLooseText(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }
        if (text.Contains("{{", StringComparison.Ordinal))
        {
            return JsonValue.Create(text);
        }

        try
        {
            return JsonNode.Parse(text) ?? JsonValue.Create(text);
        }
        catch (JsonException)
        {
            return JsonValue.Create(text);
        }
    }

    /// <summary>Numbers stay numbers; anything else (e.g. an expression) is kept as string.</summary>
    static public JsonNode? FromNumberText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer))
        {
            return JsonValue.Create(integer);
        }
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            return JsonValue.Create(number);
        }
        return JsonValue.Create(text);
    }
}
