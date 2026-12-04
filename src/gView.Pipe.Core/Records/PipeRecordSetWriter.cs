using gView.Pipe.Abstraction.Data;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace gView.Pipe.Core.Records;

/// <summary>Writes a file set: the records into the binary, and count, schema, preview and summaries into the set item.</summary>
internal sealed class PipeRecordSetWriter : IPipeRecordSetWriter
{
    /// <summary>Records in the preview of a set item.</summary>
    public const int PreviewRecords = 20;

    /// <summary>Most characters of JSON in the preview of a set item.</summary>
    public const int PreviewCharacters = 64 * 1024;

    private readonly PipeBinaryWriter _binary;
    private readonly PipeRecordFile.Writer _writer;
    private readonly IReadOnlyDictionary<string, IPipeRecordBinaryConverter> _converters;
    private readonly Dictionary<string, IPipeRecordBinarySummary?> _summaries = new();
    private readonly JsonArray _preview = new();
    private int _previewCharacters;

    public PipeRecordSetWriter(PipeBinaryWriter binary, IReadOnlyDictionary<string, IPipeRecordBinaryConverter> converters)
    {
        _binary = binary;
        _converters = converters;
        _writer = new PipeRecordFile.Writer(binary.Stream);
    }

    public long Count { get; private set; }

    public IList<PipeRecordField>? Fields { get; set; }

    public JsonObject Properties { get; } = new();

    public void Add(PipeRecord record)
    {
        _writer.Add(record);
        Count++;

        foreach (var (_, binary) in record.Binary)
        {
            if (!_summaries.TryGetValue(binary.Type, out var summary))
            {
                _summaries[binary.Type] = summary = _converters.TryGetValue(binary.Type, out var converter) ? converter.CreateSummary() : null;
            }
            summary?.Add(binary.Data);
        }

        if (Fields is { } fields)
        {
            for (var i = 0; i < fields.Count; i++)
            {
                if (fields[i].Type is null && TypeOf(record, fields[i].Name) is { } type)
                {
                    fields[i] = fields[i] with { Type = type };
                }
            }
        }

        if (_preview.Count < PreviewRecords && _previewCharacters < PreviewCharacters)
        {
            var json = (JsonObject)record.Json.DeepClone();
            foreach (var (name, binary) in record.Binary)
            {
                // a known format as its JSON, e.g. WKB as GeoJSON, so the map draws the preview (ADR 0052)
                json[name] = PreviewOf(binary)
                    ?? $"{binary.Type}, {binary.Data.Length.ToString("N0", CultureInfo.InvariantCulture)} bytes";
            }
            var characters = json.ToJsonString().Length;
            if (_previewCharacters + characters <= PreviewCharacters)
            {
                _preview.Add(json);
            }
            _previewCharacters += characters;
        }
    }

    public async Task<PipeItem> CompleteAsync(CancellationToken cancellationToken = default)
    {
        _writer.Finish();
        var reference = await _binary.CompleteAsync(cancellationToken);

        var json = new JsonObject
        {
            ["type"] = PipeRecordSets.Type,
            ["source"] = "file",
            ["count"] = Count
        };
        foreach (var (key, value) in Properties)
        {
            json[key] = value?.DeepClone();
        }
        foreach (var summary in _summaries.Values)
        {
            summary?.WriteTo(json);
        }
        if (Fields is { } fields)
        {
            json["fields"] = PipeRecordSetService.FieldsToJson(fields);
        }
        json["preview"] = _preview.DeepClone();

        var item = new PipeItem(json);
        item.Binary[PipeRecordSets.BinaryName] = reference;
        return item;
    }

    public async ValueTask DisposeAsync()
    {
        _writer.Dispose();
        // without CompleteAsync the binary store drops the content
        await _binary.DisposeAsync();
    }

    private JsonNode? PreviewOf(PipeRecordBinary binary)
    {
        if (!_converters.TryGetValue(binary.Type, out var converter))
        {
            return null;
        }
        try
        {
            return converter.ToJson(binary.Data);
        }
        catch (Exception)  // a broken value must not cost the set; the preview shows its size instead
        {
            return null;
        }
    }

    /// <summary>The type of the value at a path of the record, or null when it has none.</summary>
    static private string? TypeOf(PipeRecord record, string name)
    {
        if (record.Binary.TryGetValue(name, out var binary))
        {
            return binary.Type;
        }

        JsonNode? node = record.Json;
        foreach (var part in name.Split('.'))
        {
            node = node is JsonObject json ? json[part] : null;
            if (node is null)
            {
                return null;
            }
        }

        return node switch
        {
            JsonObject => "object",
            JsonArray => "array",
            JsonValue value => value.GetValueKind() switch
            {
                JsonValueKind.String => "string",
                JsonValueKind.True or JsonValueKind.False => "boolean",
                // by the text: a value made from an int doesn't give a long
                JsonValueKind.Number when value.ToJsonString().AsSpan().IndexOfAny('.', 'e', 'E') < 0 => "integer",
                JsonValueKind.Number => "number",
                _ => null
            },
            _ => null
        };
    }
}
