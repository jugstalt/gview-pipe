using gView.Pipe.Abstraction.Data;
using System.Globalization;
using System.Text.Json.Nodes;

namespace gView.Pipe.Razor.Editor;

/// <summary>
/// What the Map view draws of the items (ADR 0051): GeoJSON features, FeatureCollections and fields <c>geometry</c>
/// in EPSG:4326, or without srs and with all coordinates in ±180/±90. The rest is counted, to say why it's missing.
/// </summary>
static public class PipeMapFeatures
{
    public const int Wgs84 = 4326;

    static private readonly HashSet<string> GeometryTypes =
        ["Point", "MultiPoint", "LineString", "MultiLineString", "Polygon", "MultiPolygon", "GeometryCollection"];

    /// <summary>The features of one port: a FeatureCollection whose features have the item index in <c>i</c>.</summary>
    public sealed record Layer(string Port, JsonObject Features, IReadOnlyList<double[]> Boxes)
    {
        public int Count => Features["features"]!.AsArray().Count;
    }

    public sealed class Result
    {
        public List<Layer> Layers { get; } = new();

        /// <summary>Features not drawn because of their srs, by EPSG code.</summary>
        public SortedDictionary<int, int> OtherSrs { get; } = new();

        /// <summary>Features without srs whose coordinates aren't longitude and latitude.</summary>
        public int UnknownSrs { get; set; }

        /// <summary>Features beyond the limit.</summary>
        public int OverLimit { get; set; }

        /// <summary>Record sets: drawn only as the frame of their bbox.</summary>
        public int Sets { get; set; }

        public int Drawn => Layers.Sum(l => l.Count);
    }

    /// <summary>True when the item has a geometry the map can draw or explain, including the bbox of a record set.</summary>
    static public bool HasGeometry(PipeItem item)
    {
        var json = item.Json;
        if (PipeRecordSetView.IsSet(item))
        {
            return Box(json["bbox"]) is not null;
        }
        return Type(json) switch
        {
            "Feature" => IsGeometry(json["geometry"]),
            "FeatureCollection" => json["features"] is JsonArray features && features.Any(f => f is JsonObject o && IsGeometry(o["geometry"])),
            _ => IsGeometry(json["geometry"])
        };
    }

    static public Result Collect(IReadOnlyDictionary<string, List<PipeItem>> items, int maxFeatures)
    {
        var result = new Result();
        var left = Math.Max(0, maxFeatures);
        foreach (var (port, portItems) in items)
        {
            var features = new JsonArray();
            var boxes = new List<double[]>();
            for (var index = 0; index < portItems.Count; index++)
            {
                var item = portItems[index];
                var json = item.Json;
                var srs = Srs(json["srs"]);
                if (PipeRecordSetView.IsSet(item))
                {
                    if (Box(json["bbox"]) is { } box)
                    {
                        result.Sets++;
                        if (srs == Wgs84 || srs is null && InRange(box))
                        {
                            boxes.Add(box);
                        }
                        else
                        {
                            Count(result, srs);
                        }
                    }
                    continue;
                }

                foreach (var geometry in Geometries(json))
                {
                    if (srs is null ? !InRange(geometry) : srs != Wgs84)
                    {
                        Count(result, srs);
                    }
                    else if (left == 0)
                    {
                        result.OverLimit++;
                    }
                    else
                    {
                        left--;
                        features.Add(new JsonObject
                        {
                            ["type"] = "Feature",
                            ["geometry"] = geometry.DeepClone(),
                            ["properties"] = new JsonObject { ["i"] = index }
                        });
                    }
                }
            }
            if (features.Count > 0 || boxes.Count > 0)
            {
                result.Layers.Add(new Layer(port, new JsonObject { ["type"] = "FeatureCollection", ["features"] = features }, boxes));
            }
        }
        return result;
    }

    /// <summary>An EPSG code from <c>4326</c>, <c>"4326"</c> or <c>"EPSG:4326"</c>; null when there is none.</summary>
    static public int? Srs(JsonNode? value)
    {
        if (value is not JsonValue v)
        {
            return null;
        }
        if (Number(v) is { } number)
        {
            return number > 0 && number == Math.Floor(number) ? (int)number : null;
        }
        if (!v.TryGetValue<string>(out var text))
        {
            return null;
        }
        text = text.Trim();
        if (text.StartsWith("epsg:", StringComparison.OrdinalIgnoreCase))
        {
            text = text[5..];
        }
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var code) && code > 0 ? code : null;
    }

    static private void Count(Result result, int? srs)
    {
        if (srs is { } code)
        {
            result.OtherSrs[code] = result.OtherSrs.GetValueOrDefault(code) + 1;
        }
        else
        {
            result.UnknownSrs++;
        }
    }

    static private string? Type(JsonObject json)
        => json["type"] is JsonValue v && v.TryGetValue<string>(out var type) ? type : null;

    static private bool IsGeometry(JsonNode? node)
        => node is JsonObject o && Type(o) is { } type && GeometryTypes.Contains(type)
           && (type == "GeometryCollection" ? o["geometries"] is JsonArray : o["coordinates"] is JsonArray);

    static private IEnumerable<JsonObject> Geometries(JsonObject json)
    {
        if (Type(json) == "FeatureCollection")
        {
            if (json["features"] is JsonArray features)
            {
                foreach (var feature in features)
                {
                    if (feature is JsonObject f && IsGeometry(f["geometry"]))
                    {
                        yield return (JsonObject)f["geometry"]!;
                    }
                }
            }
        }
        else if (IsGeometry(json["geometry"]))
        {
            yield return (JsonObject)json["geometry"]!;
        }
    }

    static private double[]? Box(JsonNode? value)
    {
        if (value is not JsonArray { Count: 4 } array)
        {
            return null;
        }
        var box = new double[4];
        for (var i = 0; i < 4; i++)
        {
            if (Number(array[i]) is not { } number)
            {
                return null;
            }
            box[i] = number;
        }
        return box;
    }

    static private bool InRange(double[] box)
        => box[0] >= -180 && box[2] <= 180 && box[1] >= -90 && box[3] <= 90;

    static private bool InRange(JsonObject geometry)
        => geometry["coordinates"] is JsonArray coordinates
            ? InRange(coordinates)
            : geometry["geometries"] is JsonArray parts && parts.All(p => p is JsonObject g && InRange(g));

    // a position [x, y, …] or a nesting of them
    static private bool InRange(JsonArray coordinates)
    {
        if (coordinates.Count >= 2 && coordinates[0] is JsonValue)
        {
            return Number(coordinates[0]) is >= -180 and <= 180 && Number(coordinates[1]) is >= -90 and <= 90;
        }
        return coordinates.All(c => c is JsonArray inner && InRange(inner));
    }

    // values made in code keep their CLR type: an int is no double for TryGetValue
    static private double? Number(JsonNode? node)
        => node is not JsonValue v ? null
            : v.TryGetValue<double>(out var d) ? d
            : v.TryGetValue<int>(out var i) ? i
            : v.TryGetValue<long>(out var l) ? l
            : v.TryGetValue<decimal>(out var m) ? (double)m
            : v.TryGetValue<float>(out var f) ? f
            : null;
}
