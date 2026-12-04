using gView.Pipe.Abstraction.Expressions;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace gView.Pipe.Core.Expressions;

/// <summary>
/// A plain reference such as <c>$json.properties.oid</c>, <c>$json["a b"][0]</c>, <c>$itemIndex</c> or <c>$vars.NAME</c>,
/// read in C# instead of JavaScript (ADR 0046). <see cref="TryRead"/> answers only when the result is certainly the one
/// JavaScript would give; otherwise (a missing part in the middle, a number JavaScript would write differently, …)
/// the caller evaluates the expression in JavaScript, so results and error messages stay the same.
/// </summary>
internal sealed class PipeFastPath
{
    // names every object inherits in JavaScript: reading them gives a function or the prototype, not a missing value
    static private readonly HashSet<string> InheritedNames =
    [
        "constructor", "__proto__", "hasOwnProperty", "isPrototypeOf", "propertyIsEnumerable",
        "toLocaleString", "toString", "valueOf", "__defineGetter__", "__defineSetter__",
        "__lookupGetter__", "__lookupSetter__"
    ];

    private enum Root { Json, ItemIndex, Vars, Set }

    private readonly Root _root;
    private readonly IReadOnlyList<object> _steps; // string: property name, int: array index

    private PipeFastPath(Root root, IReadOnlyList<object> steps)
    {
        _root = root;
        _steps = steps;
    }

    /// <summary>The reference in an expression (without the braces), or null when it is anything else.</summary>
    static public PipeFastPath? TryParse(string expression)
    {
        var position = 0;
        var name = ReadIdentifier(expression, ref position);
        var root = name switch
        {
            "$json" => Root.Json,
            "$itemIndex" => Root.ItemIndex,
            "$vars" => Root.Vars,
            "$set" => Root.Set,
            _ => (Root?)null
        };
        if (root is null)
        {
            return null;
        }

        var steps = new List<object>();
        while (position < expression.Length)
        {
            if (expression[position] == '.')
            {
                position++;
                if (ReadIdentifier(expression, ref position) is not { } property)
                {
                    return null;
                }
                steps.Add(property);
            }
            else if (expression[position] == '[' && ReadBracket(expression, ref position) is { } step)
            {
                steps.Add(step);
            }
            else
            {
                return null;
            }
        }

        return root switch
        {
            Root.ItemIndex when steps.Count == 0 => new PipeFastPath(Root.ItemIndex, steps),
            Root.Vars when steps is [string] => new PipeFastPath(Root.Vars, steps),
            Root.Json => new PipeFastPath(Root.Json, steps),
            Root.Set => new PipeFastPath(Root.Set, steps),
            _ => null
        };
    }

    /// <summary>The value JavaScript would give, or false when only JavaScript can tell.</summary>
    public bool TryRead(PipeExpressionScope scope, out JsonNode? value)
    {
        value = null;
        switch (_root)
        {
            case Root.ItemIndex:
                value = JsonNode.Parse(scope.ItemIndex.ToString(CultureInfo.InvariantCulture));
                return true;

            case Root.Vars:
                // a missing variable fails in JavaScript with the message of __var; toJSON and then are no variables there
                var name = (string)_steps[0];
                if (scope.Variables is null || name is "toJSON" or "then" || !scope.Variables.TryGetValue(name, out var text))
                {
                    return false;
                }
                value = JsonNode.Parse(JsonSerializer.Serialize(text));
                return true;
        }

        JsonNode? current = _root == Root.Set ? scope.Set : scope.Json;
        for (var i = 0; i < _steps.Count; i++)
        {
            var last = i == _steps.Count - 1;
            switch (current, _steps[i])
            {
                case (null, _):
                    // reading from null or undefined is a TypeError in JavaScript
                    return false;

                case (JsonObject obj, var step):
                    var key = step as string ?? ((int)step).ToString(CultureInfo.InvariantCulture);
                    if (InheritedNames.Contains(key))
                    {
                        return false;
                    }
                    if (!obj.TryGetPropertyValue(key, out current))
                    {
                        // undefined: null as the result, a TypeError when read further
                        return last;
                    }
                    break;

                case (JsonArray array, int index):
                    if (index >= array.Count)
                    {
                        return last;
                    }
                    current = array[index];
                    break;

                default:
                    // length of a string or array, a property of a number, …
                    return false;
            }
        }

        if (current is null)
        {
            return true;
        }
        if (!WritesLikeJavaScript(current))
        {
            return false;
        }

        // the same kind of node the JavaScript route returns (parsed from JSON text), detached from the item
        value = JsonNode.Parse(current.ToJsonString());
        return true;
    }

    /// <summary>Whether every number in the value has the text JSON.stringify would write.</summary>
    static private bool WritesLikeJavaScript(JsonNode node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (_, child) in obj)
                {
                    if (child is not null && !WritesLikeJavaScript(child))
                    {
                        return false;
                    }
                }
                return true;

            case JsonArray array:
                foreach (var child in array)
                {
                    if (child is not null && !WritesLikeJavaScript(child))
                    {
                        return false;
                    }
                }
                return true;

            default:
                return node.GetValueKind() != JsonValueKind.Number || IsJavaScriptNumberText(node.ToJsonString());
        }
    }

    /// <summary>
    /// A short integer, or a decimal that is already the shortest round-trip text (1.5, not 1.50 or 1E-07).
    /// JavaScript writes those the same; for anything else the caller asks JavaScript.
    /// </summary>
    static private bool IsJavaScriptNumberText(string text)
    {
        if (text is "-0")
        {
            return false;
        }
        var digits = text.StartsWith('-') ? text.Length - 1 : text.Length;
        if (digits <= 15 && text.AsSpan(text.Length - digits).IndexOfAnyExceptInRange('0', '9') < 0)
        {
            return true;
        }
        return text.AsSpan().IndexOfAny('e', 'E') < 0
               && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
               && number.ToString("R", CultureInfo.InvariantCulture) == text;
    }

    static private string? ReadIdentifier(string text, ref int position)
    {
        var start = position;
        while (position < text.Length && (char.IsAsciiLetterOrDigit(text[position]) || text[position] is '_' or '$'))
        {
            if (position == start && char.IsAsciiDigit(text[position]))
            {
                return null;
            }
            position++;
        }
        return position > start ? text[start..position] : null;
    }

    /// <summary><c>[0]</c>, <c>["name"]</c> or <c>['name']</c> without escapes; null for anything else.</summary>
    static private object? ReadBracket(string text, ref int position)
    {
        var close = text.IndexOf(']', position);
        if (close < 0)
        {
            return null;
        }
        var inner = text[(position + 1)..close];
        position = close + 1;

        if (inner.Length >= 2 && inner[0] is '"' or '\'' && inner[^1] == inner[0])
        {
            var name = inner[1..^1];
            return name.AsSpan().IndexOfAny(['\\', '"', '\'']) < 0 ? name : null;
        }
        return inner.Length is > 0 and <= 9
               && inner.AsSpan().IndexOfAnyExceptInRange('0', '9') < 0
               && (inner == "0" || inner[0] != '0')
            ? int.Parse(inner, CultureInfo.InvariantCulture)
            : null;
    }
}
