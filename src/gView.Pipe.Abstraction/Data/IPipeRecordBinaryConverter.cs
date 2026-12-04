using System.Text.Json.Nodes;

namespace gView.Pipe.Abstraction.Data;

/// <summary>
/// Knows one format of binary fields of records (ADR 0049), e.g. <c>wkb</c> of the GIS plugin. Registered as a
/// service by the plugin that brings the format; without one, expressions see the field as null, text output
/// leaves it out and assigning it is an error.
/// </summary>
public interface IPipeRecordBinaryConverter
{
    /// <summary>The <see cref="PipeRecordBinary.Type"/> it converts, e.g. <c>wkb</c>.</summary>
    string Type { get; }

    /// <summary>The field as JSON, for expressions (<c>$json.geometry</c>) and for items, e.g. GeoJSON.</summary>
    JsonNode? ToJson(byte[] data);

    /// <summary>The field from JSON, when a node assigned it, e.g. Set with <c>geometry</c>; null removes it.</summary>
    byte[]? FromJson(JsonNode? value);

    /// <summary>The field as text, e.g. WKT for a CSV column; null when the format has none.</summary>
    string? ToText(byte[] data) => null;

    /// <summary>
    /// Collects what the set item says about all fields of this type, e.g. the bounding box of the geometries;
    /// null when there is nothing to collect.
    /// </summary>
    IPipeRecordBinarySummary? CreateSummary() => null;
}

/// <summary>What a record set says about all binary fields of one type, e.g. <c>bbox</c> of the geometries.</summary>
public interface IPipeRecordBinarySummary
{
    /// <summary>
    /// The properties of the set item it writes. A new set doesn't take them over from the sets it was made of,
    /// e.g. the bounding box after a filter.
    /// </summary>
    IReadOnlyList<string> Keys { get; }

    void Add(byte[] data);

    /// <summary>Writes <see cref="Keys"/> into the set item.</summary>
    void WriteTo(JsonObject set);
}
