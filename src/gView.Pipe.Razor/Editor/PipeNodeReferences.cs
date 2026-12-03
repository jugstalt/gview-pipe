using System.Text.Json;
using System.Text.Json.Nodes;

namespace gView.Pipe.Razor.Editor;

/// <summary>
/// References to nodes by name in expressions and code (<c>$node["Name"]</c>, <c>$node['Name']</c>),
/// so renaming a node doesn't break the nodes that read its data.
/// </summary>
static public class PipeNodeReferences
{
    /// <summary>Replaces the references to <paramref name="oldName"/> in all strings of the parameters; returns whether any changed.</summary>
    static public bool Rename(JsonObject parameters, string oldName, string newName)
    {
        var changed = false;
        foreach (var key in parameters.Select(p => p.Key).ToList())
        {
            if (Rename(parameters[key], oldName, newName) is { } replaced)
            {
                parameters[key] = replaced;
                changed = true;
            }
        }
        return changed;
    }

    // the changed node, or null when nothing in it changed
    static private JsonNode? Rename(JsonNode? node, string oldName, string newName)
    {
        switch (node)
        {
            case JsonObject obj:
                return Rename(obj, oldName, newName) ? obj : null;
            case JsonArray array:
                var changed = false;
                for (var i = 0; i < array.Count; i++)
                {
                    if (Rename(array[i], oldName, newName) is { } replaced)
                    {
                        array[i] = replaced;
                        changed = true;
                    }
                }
                return changed ? array : null;
            case JsonValue value when value.GetValueKind() == JsonValueKind.String:
                var text = value.GetValue<string>();
                var renamed = Rename(text, oldName, newName);
                return renamed == text ? null : JsonValue.Create(renamed);
            default:
                return null;
        }
    }

    static public string Rename(string text, string oldName, string newName)
        => text
            .Replace($"$node[\"{oldName}\"]", $"$node[\"{newName.Replace("\"", "\\\"")}\"]", StringComparison.Ordinal)
            .Replace($"$node['{oldName}']", $"$node['{newName.Replace("'", "\\'")}']", StringComparison.Ordinal);
}
