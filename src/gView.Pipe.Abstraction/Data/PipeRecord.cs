using System.Text.Json.Nodes;

namespace gView.Pipe.Abstraction.Data;

/// <summary>
/// One record of a record set (ADR 0049): a JSON object in the shape its source gives it, plus named binary fields
/// with a type, e.g. a geometry as WKB. Plain nodes pass the binary fields on without touching them.
/// </summary>
public sealed class PipeRecord
{
    public PipeRecord() : this(new JsonObject()) { }

    public PipeRecord(JsonObject json)
    {
        Json = json;
    }

    public JsonObject Json { get; set; }

    /// <summary>Binary fields by name, e.g. <c>geometry</c> of type <c>wkb</c>.</summary>
    public Dictionary<string, PipeRecordBinary> Binary { get; set; } = new();

    /// <summary>The set item the record was read from (<c>$set</c> of expressions); null for a record made by a node.</summary>
    public PipeItem? Set { get; init; }

    /// <summary>The position of the record in the input of the node, from 0 (<c>$itemIndex</c>).</summary>
    public long Index { get; init; }

    /// <summary>A record with the same binary fields, the same set and index, and other JSON.</summary>
    public PipeRecord With(JsonObject json) => new(json)
    {
        Binary = Binary,
        Set = Set,
        Index = Index
    };
}

/// <summary>
/// A binary field of a record. <see cref="Type"/> names its format, e.g. <c>wkb</c>; a plugin that knows the format
/// registers an <see cref="IPipeRecordBinaryConverter"/> for it.
/// </summary>
public sealed record PipeRecordBinary(string Type, byte[] Data);

/// <summary>
/// A field of the schema of a record set: its path in the JSON of the records (e.g. <c>amount</c> or
/// <c>properties.landuse</c>) or the name of a binary field, and its type: <c>string</c>, <c>integer</c>,
/// <c>number</c>, <c>boolean</c>, <c>date</c>, <c>dateTime</c>, <c>object</c>, <c>array</c>, or the type of a binary
/// field such as <c>wkb</c>. A null type is taken from the first record that has a value.
/// </summary>
public sealed record PipeRecordField(string Name, string? Type);
