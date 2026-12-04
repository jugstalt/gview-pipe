using gView.Pipe.Abstraction.Data;
using System.Globalization;
using System.Text.Json.Nodes;

namespace gView.Pipe.Razor.Editor;

/// <summary>
/// What the Map view draws of the items (ADR 0051): GeoJSON features, FeatureCollections and fields <c>geometry</c>
/// in EPSG:4326, or without srs and with all coordinates in ±180/±90, and other srs through
/// <see cref="IPipeGeometryPreview"/> when a plugin brings it (ADR 0052). The rest is counted, to say why it's missing.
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

        /// <summary>Record sets: drawn as the frame of their bbox and the records of their preview.</summary>
        public int Sets { get; set; }

        /// <summary>Features projected to EPSG:4326 by <see cref="IPipeGeometryPreview"/>, by EPSG code.</summary>
        public SortedDictionary<int, int> Projected { get; } = new();

        /// <summary>Features whose projection failed, by EPSG code.</summary>
        public SortedDictionary<int, int> Failed { get; } = new();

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

    /// <summary>
    /// Collects the features of the items. With <paramref name="preview"/> (ADR 0052, e.g. by the GIS plugin) geometries
    /// in another srs are projected to EPSG:4326, one call per srs; the limit counts before projection.
    /// </summary>
    static public Result Collect(IReadOnlyDictionary<string, List<PipeItem>> items, int maxFeatures, IPipeGeometryPreview? preview = null)
    {
        var result = new Result();
        var left = Math.Max(0, maxFeatures);
        var canProject = new Dictionary<int, bool>();
        var pending = new List<Pending>();

        bool Projectable(int? srs)
        {
            if (preview is null || srs is not { } code || code == Wgs84)
            {
                return false;
            }
            if (!canProject.TryGetValue(code, out var can))
            {
                try
                {
                    can = preview.CanProject(code);
                }
                catch (Exception)  // a broken plugin must not cost the map
                {
                    can = false;
                }
                canProject[code] = can;
            }
            return can;
        }

        foreach (var (port, portItems) in items)
        {
            var features = new JsonArray();
            var boxes = new List<double[]>();

            void Add(JsonObject geometry, int? srs, int index)
            {
                var direct = srs is null ? InRange(geometry) : srs == Wgs84;
                var project = !direct && Projectable(srs);
                if (!direct && !project)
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
                    var feature = new JsonObject
                    {
                        ["type"] = "Feature",
                        ["geometry"] = direct ? geometry.DeepClone() : null,
                        ["properties"] = new JsonObject { ["i"] = index }
                    };
                    features.Add(feature);
                    if (project)
                    {
                        pending.Add(new Pending(srs!.Value, geometry, features, feature, null));
                    }
                }
            }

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
                        else if (Projectable(srs))
                        {
                            pending.Add(new Pending(srs!.Value, BoxPolygon(box), null, null, boxes));
                        }
                        else
                        {
                            Count(result, srs);
                            continue;  // the frame says why; its preview records would say it again
                        }
                    }
                    // the first records of the set, with their geometries as GeoJSON (ADR 0052)
                    foreach (var geometry in PreviewGeometries(json))
                    {
                        Add(geometry, srs, index);
                    }
                    continue;
                }

                foreach (var geometry in Geometries(json))
                {
                    Add(geometry, srs, index);
                }
            }
            result.Layers.Add(new Layer(port, new JsonObject { ["type"] = "FeatureCollection", ["features"] = features }, boxes));
        }

        if (preview is not null)
        {
            Project(pending, preview, result);
        }
        result.Layers.RemoveAll(l => l.Count == 0 && l.Boxes.Count == 0);
        return result;
    }

    /// <summary>A geometry waiting for projection: the feature it fills, or the boxes of a set it adds its extent to.</summary>
    private sealed record Pending(int Srs, JsonObject Geometry, JsonArray? Features, JsonObject? Feature, List<double[]>? Boxes);

    static private void Project(List<Pending> pending, IPipeGeometryPreview preview, Result result)
    {
        foreach (var group in pending.GroupBy(p => p.Srs))
        {
            var list = group.ToList();
            IReadOnlyList<JsonObject?> projected;
            try
            {
                projected = preview.ToWgs84(list.Select(p => p.Geometry).ToList(), group.Key);
            }
            catch (Exception)  // a broken plugin must not cost the map
            {
                projected = [];
            }

            for (var i = 0; i < list.Count; i++)
            {
                var p = list[i];
                var geometry = i < projected.Count ? projected[i] : null;
                var box = geometry is null ? null : Bounds(geometry);
                if (p.Feature is not null && geometry is not null && IsGeometry(geometry))
                {
                    p.Feature["geometry"] = geometry;
                    result.Projected[p.Srs] = result.Projected.GetValueOrDefault(p.Srs) + 1;
                }
                else if (p.Boxes is not null && box is not null)
                {
                    p.Boxes.Add(box);
                }
                else
                {
                    p.Features?.Remove(p.Feature);
                    result.Failed[p.Srs] = result.Failed.GetValueOrDefault(p.Srs) + 1;
                }
            }
        }
    }

    static private IEnumerable<JsonObject> PreviewGeometries(JsonObject set)
    {
        if (set["preview"] is not JsonArray records)
        {
            yield break;
        }
        foreach (var record in records)
        {
            if (record is not JsonObject fields)
            {
                continue;
            }
            foreach (var (_, value) in fields)
            {
                if (IsGeometry(value))
                {
                    yield return (JsonObject)value!;
                }
            }
        }
    }

    // the frame of a set as a polygon, its edges divided, so a projected frame still holds the curved edges
    static private JsonObject BoxPolygon(double[] box)
    {
        const int steps = 8;
        var ring = new JsonArray();
        void Edge(double x0, double y0, double x1, double y1)
        {
            for (var s = 0; s < steps; s++)
            {
                ring.Add(new JsonArray(x0 + (x1 - x0) * s / steps, y0 + (y1 - y0) * s / steps));
            }
        }
        Edge(box[0], box[1], box[2], box[1]);
        Edge(box[2], box[1], box[2], box[3]);
        Edge(box[2], box[3], box[0], box[3]);
        Edge(box[0], box[3], box[0], box[1]);
        ring.Add(new JsonArray(box[0], box[1]));
        return new JsonObject { ["type"] = "Polygon", ["coordinates"] = new JsonArray(ring) };
    }

    // minx, miny, maxx, maxy of all positions; null when there are none
    static private double[]? Bounds(JsonObject geometry)
    {
        var box = new[] { double.MaxValue, double.MaxValue, double.MinValue, double.MinValue };
        void Visit(JsonNode? node)
        {
            if (node is JsonArray { Count: >= 2 } position && Number(position[0]) is { } x && Number(position[1]) is { } y)
            {
                box[0] = Math.Min(box[0], x);
                box[1] = Math.Min(box[1], y);
                box[2] = Math.Max(box[2], x);
                box[3] = Math.Max(box[3], y);
            }
            else if (node is JsonArray array)
            {
                foreach (var inner in array)
                {
                    Visit(inner);
                }
            }
        }
        Visit(geometry["coordinates"]);
        if (geometry["geometries"] is JsonArray parts)
        {
            foreach (var part in parts.OfType<JsonObject>())
            {
                Visit(part["coordinates"]);
            }
        }
        return box[0] <= box[2] ? box : null;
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
