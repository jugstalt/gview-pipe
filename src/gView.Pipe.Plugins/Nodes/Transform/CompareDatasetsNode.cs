using gView.Pipe.Abstraction;
using gView.Pipe.Abstraction.Data;
using gView.Pipe.Abstraction.Nodes;
using gView.Pipe.Abstraction.Workflows;
using Microsoft.Extensions.Logging;
using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace gView.Pipe.Plugins.Nodes.Transform;

public enum CompareDatasetsFields
{
    [PipeEnumValue("Every field both inputs have, except Ignore fields, e.g. all columns of a table but updated_at")]
    AllFields,

    [PipeEnumValue("Only the fields below, e.g. status and voltage", Label = "These fields")]
    TheseFields
}

public sealed class CompareDatasetsNodeParameters
{
    [PipeParameter(Label = "Key fields", Order = 1, Expressions = false, Placeholder = "line_id",
        Description = "Fields that identify a record on both inputs, e.g. line_id; of features the property of that name, and id is the object id")]
    public List<string> KeyFields { get; set; } = new();

    [PipeParameter(Label = "Compare", Order = 2, Expressions = false, Description = "Which fields decide between changed and unchanged")]
    public CompareDatasetsFields Compare { get; set; } = CompareDatasetsFields.AllFields;

    [PipeParameter(Label = "Fields", Order = 3, Expressions = false, Placeholder = "status", ShowWhen = nameof(Compare), ShowWhenValues = ["theseFields"],
        Description = "Fields to compare, e.g. status and voltage; a field that only one input has makes the record changed")]
    public List<string> Fields { get; set; } = new();

    [PipeParameter(Label = "Ignore fields", Order = 4, Expressions = false, Placeholder = "updated_at", ShowWhen = nameof(Compare), ShowWhenValues = ["allFields"],
        Description = "Fields not to compare, e.g. updated_at, which differs on every copy")]
    public List<string> IgnoreFields { get; set; } = new();

    [PipeParameter(Label = "Compare geometry", Order = 5, Expressions = false,
        Description = "Whether a moved or reshaped geometry makes a record changed; off compares the attributes only")]
    public bool CompareGeometry { get; set; } = true;

    [PipeParameter(Label = "Precision", Order = 6, Expressions = false, ShowWhen = nameof(CompareGeometry), ShowWhenValues = ["true"],
        Description = "Coordinates are rounded to this before they are compared, in units of the srs, e.g. 0.001 for a millimetre; 0 compares them exactly")]
    public double Precision { get; set; } = 0.001;

    [PipeParameter(Label = "Output unchanged", Order = 7, Expressions = false,
        Description = "Also output the records that are equal on both inputs, e.g. to count them; off saves what is usually the largest output")]
    public bool OutputUnchanged { get; set; }

    [PipeParameter(Label = "Changed fields property", Order = 8, Expressions = false, Advanced = true, Placeholder = "changed_fields",
        Description = "Property of changed records that gets the names of the fields that differ, e.g. changed_fields with status,geometry; empty writes none")]
    public string? ChangedFieldsProperty { get; set; }
}

/// <summary>
/// Compares two inputs by key into added, changed, deleted and unchanged records (ADR 0050). Works on items and on
/// record sets: of the old input only the key and a hash of the compared values stay in memory.
/// </summary>
[PipeNodeExamples]
[PipeNode(PipeBuiltInNodes.CompareDatasets, "Compare Datasets",
    Category = "Transform",
    Description = "Compares the records of two inputs by key: added, changed, deleted and unchanged, e.g. to keep a target table in step with its source.",
    Inputs = new[] { OldPort, NewPort },
    Outputs = new[] { AddedPort, ChangedPort, DeletedPort, UnchangedPort })]
public sealed class CompareDatasetsNode : IPipeNode<CompareDatasetsNodeParameters>, IPipeDynamicPorts
{
    public const string OldPort = "old";
    public const string NewPort = "new";
    public const string AddedPort = "added";
    public const string ChangedPort = "changed";
    public const string DeletedPort = "deleted";
    public const string UnchangedPort = "unchanged";

    private const string GeometryField = "geometry";
    private const int SampleSize = 1000;
    private const int LoggedErrors = 10;

    static private readonly HashSet<string> JsonTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "string", "integer", "number", "boolean", "date", "dateTime", "object", "array"
    };

    private readonly IPipeRecordSets _recordSets;
    private readonly IReadOnlyDictionary<string, IPipeRecordBinaryConverter> _converters;

    public CompareDatasetsNode(IPipeRecordSets recordSets, IEnumerable<IPipeRecordBinaryConverter> converters)
    {
        _recordSets = recordSets;
        _converters = converters.GroupBy(c => c.Type, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
    }

    public async Task<PipeNodeResult> ExecuteAsync(IPipeNodeContext context, CancellationToken cancellationToken)
    {
        var parameters = context.GetParameters<CompareDatasetsNodeParameters>();
        var keyFields = Clean(parameters.KeyFields);
        if (keyFields.Count == 0)
        {
            throw new PipeException("Compare Datasets needs at least one key field");
        }
        if (parameters.Compare == CompareDatasetsFields.TheseFields && Clean(parameters.Fields).Count == 0 && !parameters.CompareGeometry)
        {
            throw new PipeException("Compare Datasets needs at least one field to compare, or Compare geometry");
        }
        if (parameters.Precision < 0)
        {
            throw new PipeException("Precision can't be negative");
        }

        var oldSide = new Side(OldPort, "Old", context.GetInput(OldPort), _recordSets);
        var newSide = new Side(NewPort, "New", context.GetInput(NewPort), _recordSets);
        CheckSrs(oldSide, newSide);

        var compared = await ComparedFieldsAsync(context, parameters, keyFields, oldSide, newSide, cancellationToken);

        await using var outputs = new Outputs(this, context, oldSide, newSide);
        var run = new Run(this, context, parameters, keyFields, compared, outputs);
        await using (run)
        {
            await run.ExecuteAsync(oldSide, newSide, cancellationToken);
        }
        return await outputs.CompleteAsync(run, cancellationToken);
    }

    public IReadOnlyList<PipePort> GetInputs(JsonObject parameters) =>
    [
        new PipePort(OldPort, "Old"),
        new PipePort(NewPort, "New")
    ];

    public IReadOnlyList<PipePort> GetOutputs(JsonObject parameters)
    {
        var ports = new List<PipePort>
        {
            new(AddedPort, "Added"),
            new(ChangedPort, "Changed"),
            new(DeletedPort, "Deleted")
        };
        var outputUnchanged = parameters.FirstOrDefault(p => p.Key.Equals(nameof(CompareDatasetsNodeParameters.OutputUnchanged), StringComparison.OrdinalIgnoreCase)).Value;
        if (outputUnchanged is JsonValue value && value.GetValueKind() == JsonValueKind.True)
        {
            ports.Add(new PipePort(UnchangedPort, "Unchanged"));
        }
        return ports;
    }

    #region fields

    static private List<string> Clean(IEnumerable<string>? fields)
        => (fields ?? []).Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f.Trim()).Distinct().ToList();

    private async Task<List<string>> ComparedFieldsAsync(IPipeNodeContext context, CompareDatasetsNodeParameters parameters,
        List<string> keyFields, Side oldSide, Side newSide, CancellationToken cancellationToken)
    {
        List<string> fields;
        if (parameters.Compare == CompareDatasetsFields.TheseFields)
        {
            fields = Clean(parameters.Fields).Where(f => f != GeometryField).ToList();
        }
        else
        {
            var ignore = new HashSet<string>(Clean(parameters.IgnoreFields).Concat(keyFields));
            var oldFields = await FieldNamesAsync(context, oldSide, cancellationToken);
            var newFields = new HashSet<string>(await FieldNamesAsync(context, newSide, cancellationToken));
            fields = oldFields.Where(f => newFields.Contains(f) && !ignore.Contains(f)).ToList();
        }

        if (parameters.CompareGeometry || (parameters.Compare == CompareDatasetsFields.TheseFields && parameters.Fields.Any(f => f.Trim() == GeometryField)))
        {
            fields.Add(GeometryField);
        }
        return fields;
    }

    /// <summary>The attribute fields of one input: from the schema of its sets, or from its first records.</summary>
    private async Task<List<string>> FieldNamesAsync(IPipeNodeContext context, Side side, CancellationToken cancellationToken)
    {
        var names = new List<string>();
        var seen = new HashSet<string>();
        void Add(string name)
        {
            if (name != GeometryField && seen.Add(name))
            {
                names.Add(name);
            }
        }

        // a schema with properties as one object (e.g. From items of GeoJSON) doesn't name the properties: look at the records
        if (side.IsSet && Schema(side.Items) is { Count: > 0 } schema && schema.All(f => f.Name != "properties"))
        {
            var isFeature = schema.Any(f => f.Name.StartsWith("properties.", StringComparison.Ordinal));
            foreach (var field in schema)
            {
                if (isFeature)
                {
                    if (field.Name.StartsWith("properties.", StringComparison.Ordinal))
                    {
                        Add(field.Name["properties.".Length..]);
                    }
                }
                else if (field.Type is null || JsonTypes.Contains(field.Type))
                {
                    Add(field.Name);
                }
            }
            return names;
        }

        var count = 0;
        await foreach (var entry in side.ReadAsync(context, cancellationToken))
        {
            if (entry.Json["properties"] is JsonObject properties)
            {
                foreach (var (name, _) in properties)
                {
                    Add(name);
                }
            }
            else
            {
                foreach (var (name, _) in entry.Json)
                {
                    if (name != "error")
                    {
                        Add(name);
                    }
                }
            }
            if (++count >= SampleSize)
            {
                break;
            }
        }
        return names;
    }

    static private List<PipeRecordField>? Schema(IReadOnlyList<PipeItem> sets)
    {
        var fields = new List<PipeRecordField>();
        foreach (var set in sets)
        {
            if (set.Json["fields"] is not JsonArray array)
            {
                return null;
            }
            foreach (var field in array.OfType<JsonObject>())
            {
                if (field["name"]?.GetValue<string>() is { } name && fields.All(f => f.Name != name))
                {
                    fields.Add(new PipeRecordField(name, field["type"]?.GetValue<string>()));
                }
            }
        }
        return fields;
    }

    static private void CheckSrs(Side oldSide, Side newSide)
    {
        // a set item says it for all its records; GeoJSON items say it, if at all, each on their own
        static string? Srs(Side side) => side.Items
            .Select(i => i.Json["srs"])
            .Where(s => s is not null)
            .Select(s => s!.ToJsonString().Trim('"'))
            .FirstOrDefault();

        if (Srs(oldSide) is { } oldSrs && Srs(newSide) is { } newSrs && oldSrs != newSrs)
        {
            throw new PipeException($"Old has the srs {oldSrs} and New {newSrs}: project one of them when reading, e.g. with the target srs of Read Features");
        }
    }

    #endregion

    #region canonical values

    /// <summary>The key of a record as text; null when a key field has no value.</summary>
    static private string? Key(Entry entry, IReadOnlyList<string> keyFields)
    {
        var parts = new string[keyFields.Count];
        for (var i = 0; i < keyFields.Count; i++)
        {
            var value = Field(entry, keyFields[i]);
            string? text = value switch
            {
                JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
                JsonValue v when v.GetValueKind() == JsonValueKind.Number => Number(v),
                JsonValue v when v.GetValueKind() is JsonValueKind.True or JsonValueKind.False => v.ToJsonString(),
                null => null,
                _ => value.ToJsonString()
            };
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }
            parts[i] = text;
        }
        return parts.Length == 1 ? parts[0] : string.Join('\u001F', parts);
    }

    /// <summary>A field of features from <c>properties</c> (<c>id</c> is the object id), of flat records from the top level.</summary>
    static private JsonNode? Field(Entry entry, string name)
    {
        if (name != "id" && entry.Json["properties"] is JsonObject properties)
        {
            return properties[name];
        }
        return entry.Json[name];
    }

    private string[] Values(Entry entry, IReadOnlyList<string> fields, double precision)
    {
        var values = new string[fields.Count];
        for (var i = 0; i < fields.Count; i++)
        {
            values[i] = fields[i] == GeometryField
                ? Geometry(entry, precision)
                : entry.Binary is { } binary && binary.TryGetValue(fields[i], out var field)
                    ? Binary(field, null)
                    : Canonical(Field(entry, fields[i]));
        }
        return values;
    }

    private string Geometry(Entry entry, double precision)
    {
        if (entry.Binary is { } binary && binary.TryGetValue(GeometryField, out var field))
        {
            return Binary(field, precision);
        }
        return Rounded(entry.Json[GeometryField], precision);
    }

    private string Binary(PipeRecordBinary field, double? precision)
    {
        if (!_converters.TryGetValue(field.Type, out var converter))
        {
            return "x" + Convert.ToBase64String(field.Data);
        }
        var json = converter.ToJson(field.Data);
        return precision is { } p ? Rounded(json, p) : Canonical(json);
    }

    /// <summary>A JSON value as text that is equal for equal values: numbers by value, object keys sorted, null and missing alike.</summary>
    static private string Canonical(JsonNode? node)
    {
        var builder = new StringBuilder();
        Write(builder, node, null);
        return builder.ToString();
    }

    /// <summary>Like <see cref="Canonical"/>, with every number rounded to <paramref name="precision"/>; bbox and crs left out.</summary>
    static private string Rounded(JsonNode? node, double precision)
    {
        var builder = new StringBuilder();
        Write(builder, node, precision);
        return builder.ToString();
    }

    static private void Write(StringBuilder builder, JsonNode? node, double? precision)
    {
        switch (node)
        {
            case null:
                builder.Append('~');
                break;

            case JsonObject obj:
                builder.Append('{');
                var first = true;
                foreach (var (name, value) in obj.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    if (value is null || (precision is not null && name is "bbox" or "crs"))
                    {
                        continue;
                    }
                    if (!first)
                    {
                        builder.Append(',');
                    }
                    first = false;
                    builder.Append(JsonSerializer.Serialize(name)).Append(':');
                    Write(builder, value, precision);
                }
                builder.Append('}');
                break;

            case JsonArray array:
                builder.Append('[');
                for (var i = 0; i < array.Count; i++)
                {
                    if (i > 0)
                    {
                        builder.Append(',');
                    }
                    Write(builder, array[i], precision);
                }
                builder.Append(']');
                break;

            case JsonValue value:
                switch (value.GetValueKind())
                {
                    case JsonValueKind.Number when precision is { } p:
                        var number = double.Parse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture);
                        var rounded = p > 0 ? Math.Round(number / p) : number;
                        builder.Append('n').Append((rounded == 0 ? 0 : rounded).ToString("R", CultureInfo.InvariantCulture));
                        break;
                    case JsonValueKind.Number:
                        builder.Append('n').Append(Number(value));
                        break;
                    case JsonValueKind.String:
                        builder.Append('s').Append(value.ToJsonString());
                        break;
                    case JsonValueKind.True:
                        builder.Append("b1");
                        break;
                    case JsonValueKind.False:
                        builder.Append("b0");
                        break;
                    case JsonValueKind.Null:
                        builder.Append('~');
                        break;
                    default:
                        builder.Append(value.ToJsonString());
                        break;
                }
                break;
        }
    }

    /// <summary>A number as text by its value: <c>1</c>, <c>1.0</c> and <c>1e0</c> give the same.</summary>
    static private string Number(JsonValue value)
    {
        var raw = value.ToJsonString();
        if (decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
        {
            // dividing by 1.000… drops trailing zeros
            return (d / 1.000000000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);
        }
        return double.Parse(raw, NumberStyles.Float, CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture);
    }

    static private UInt128 Hash(IncrementalHash hash, string[] values)
    {
        foreach (var value in values)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(value));
            hash.AppendData([0x1E]);
        }
        Span<byte> bytes = stackalloc byte[16];
        hash.GetHashAndReset(bytes);
        return BinaryPrimitives.ReadUInt128LittleEndian(bytes);
    }

    #endregion

    #region inputs and outputs

    /// <summary>A record of an input: the JSON and binary fields of a record, or the JSON of an item.</summary>
    private readonly record struct Entry(JsonObject Json, IReadOnlyDictionary<string, PipeRecordBinary>? Binary, PipeRecord? Record, PipeItem? Item, long Index);

    private sealed class Side
    {
        private readonly IPipeRecordSets _recordSets;

        public Side(string port, string label, IReadOnlyList<PipeItem> items, IPipeRecordSets recordSets)
        {
            Port = port;
            Label = label;
            Items = items;
            _recordSets = recordSets;
            IsSet = items.Count > 0 && recordSets.AreSets(items);
        }

        public string Port { get; }
        public string Label { get; }
        public IReadOnlyList<PipeItem> Items { get; }
        public bool IsSet { get; }

        public async IAsyncEnumerable<Entry> ReadAsync(IPipeNodeContext context, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            if (IsSet)
            {
                await foreach (var record in _recordSets.ReadAsync(context, Items, cancellationToken))
                {
                    yield return new Entry(record.Json, record.Binary, record, null, record.Index);
                }
                yield break;
            }
            for (var i = 0; i < Items.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return new Entry(Items[i].Json, null, null, Items[i], i);
            }
        }
    }

    /// <summary>Items per port, or record sets when one of the inputs holds sets.</summary>
    private sealed class Outputs : IAsyncDisposable
    {
        private readonly CompareDatasetsNode _node;
        private readonly IPipeNodeContext _context;
        private readonly Dictionary<string, List<PipeItem>> _items = new();
        private readonly IPipeRecordSetOutputs? _oldSets;
        private readonly IPipeRecordSetOutputs? _newSets;
        private readonly Dictionary<string, string> _oldBinaryFields = new();
        private readonly Dictionary<string, string> _newBinaryFields = new();

        public Outputs(CompareDatasetsNode node, IPipeNodeContext context, Side oldSide, Side newSide)
        {
            _node = node;
            _context = context;
            IsSet = oldSide.IsSet || newSide.IsSet;
            if (IsSet)
            {
                // items on the other input are taken as a small set with the schema of the sets
                _oldSets = node._recordSets.CreateOutputs(context, oldSide.IsSet ? oldSide.Items : newSide.Items);
                _newSets = node._recordSets.CreateOutputs(context, newSide.IsSet ? newSide.Items : oldSide.Items);
                BinaryFields(_oldSets.Fields, _oldBinaryFields);
                BinaryFields(_newSets.Fields, _newBinaryFields);
            }
        }

        public bool IsSet { get; }

        private void BinaryFields(IList<PipeRecordField>? fields, Dictionary<string, string> binaryFields)
        {
            foreach (var field in fields ?? [])
            {
                if (field.Type is { } type && !JsonTypes.Contains(type) && _node._converters.ContainsKey(type))
                {
                    binaryFields[field.Name] = type;
                }
            }
        }

        /// <summary>Adds the field of the changed field names to the schema of the new outputs.</summary>
        public void AddChangedFieldsProperty(string name)
        {
            // with properties as one object in the schema the new property is part of it
            if (_newSets?.Fields is { } fields && fields.All(f => f.Name != "properties"))
            {
                var isFeature = fields.Any(f => f.Name.StartsWith("properties.", StringComparison.Ordinal));
                var path = isFeature ? "properties." + name : name;
                if (fields.All(f => f.Name != path))
                {
                    _newSets.Fields = fields.Append(new PipeRecordField(path, "string")).ToList();
                }
            }
        }

        public async ValueTask AddAsync(string port, Entry entry, bool fromOld, JsonObject? json, CancellationToken cancellationToken)
        {
            if (IsSet)
            {
                var record = entry.Record ?? _node._recordSets.FromItem(entry.Item!, fromOld ? _oldBinaryFields : _newBinaryFields);
                if (json is not null)
                {
                    record = record.With(entry.Record is null ? Without(json, record.Binary.Keys) : json);
                }
                await (fromOld ? _oldSets! : _newSets!).AddAsync(port, record, cancellationToken);
                return;
            }

            var item = entry.Item!;
            if (json is not null)
            {
                item = new PipeItem(json) { Binary = item.Binary };
            }
            if (!_items.TryGetValue(port, out var list))
            {
                _items[port] = list = new List<PipeItem>();
            }
            list.Add(item);
        }

        static private JsonObject Without(JsonObject json, IEnumerable<string> names)
        {
            foreach (var name in names)
            {
                json.Remove(name);
            }
            return json;
        }

        public async Task<PipeNodeResult> CompleteAsync(Run run, CancellationToken cancellationToken)
        {
            run.LogCounts();
            if (!IsSet)
            {
                return new PipeNodeResult(_items.ToDictionary(p => p.Key, p => (IReadOnlyList<PipeItem>)p.Value));
            }

            var outputs = new Dictionary<string, IReadOnlyList<PipeItem>>();
            foreach (var result in new[] { await _newSets!.CompleteAsync(cancellationToken), await _oldSets!.CompleteAsync(cancellationToken) })
            {
                foreach (var (port, items) in result.Outputs)
                {
                    outputs[port] = outputs.TryGetValue(port, out var existing) ? existing.Concat(items).ToList() : items;
                }
            }
            return new PipeNodeResult(outputs);
        }

        public async ValueTask DisposeAsync()
        {
            if (_oldSets is not null)
            {
                await _oldSets.DisposeAsync();
            }
            if (_newSets is not null)
            {
                await _newSets.DisposeAsync();
            }
        }
    }

    #endregion

    /// <summary>The comparison: Old into a dictionary of key → hash, New compared against it, Old again for the deleted ones.</summary>
    private sealed class Run : IAsyncDisposable
    {
        private const byte Hit = 1;
        private const byte Duplicate = 2;

        private struct OldEntry
        {
            public UInt128 Hash;
            public long Offset;
            public byte State;
        }

        private readonly CompareDatasetsNode _node;
        private readonly IPipeNodeContext _context;
        private readonly CompareDatasetsNodeParameters _parameters;
        private readonly List<string> _keyFields;
        private readonly List<string> _compared;
        private readonly Outputs _outputs;
        private readonly string? _changedFieldsProperty;
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        private readonly Dictionary<string, OldEntry> _old = new();
        private FileStream? _values;
        private BinaryWriter? _valuesWriter;
        private long _added, _changed, _deleted, _unchanged, _failed, _leftOut;

        public Run(CompareDatasetsNode node, IPipeNodeContext context, CompareDatasetsNodeParameters parameters,
            List<string> keyFields, List<string> compared, Outputs outputs)
        {
            _node = node;
            _context = context;
            _parameters = parameters;
            _keyFields = keyFields;
            _compared = compared;
            _outputs = outputs;
            _changedFieldsProperty = string.IsNullOrWhiteSpace(parameters.ChangedFieldsProperty) ? null : parameters.ChangedFieldsProperty.Trim();
        }

        public async Task ExecuteAsync(Side oldSide, Side newSide, CancellationToken cancellationToken)
        {
            if (_changedFieldsProperty is not null)
            {
                _outputs.AddChangedFieldsProperty(_changedFieldsProperty);
                // the compared values of Old, read again only for records whose hash differs
                _values = new FileStream(Path.Combine(Path.GetTempPath(), $"gview-pipe-compare-{Guid.NewGuid():N}.tmp"),
                    FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16, FileOptions.DeleteOnClose);
                _valuesWriter = new BinaryWriter(_values, Encoding.UTF8, leaveOpen: true);
            }

            // Old: key → hash of the compared values
            await foreach (var entry in oldSide.ReadAsync(_context, cancellationToken))
            {
                if (Key(entry, _keyFields) is not { } key)
                {
                    continue; // reported in the last pass
                }
                ref var old = ref CollectionsMarshal.GetValueRefOrAddDefault(_old, key, out var exists);
                if (exists)
                {
                    old.State |= Duplicate;
                    continue;
                }
                var values = _node.Values(entry, _compared, _parameters.Precision);
                old.Hash = Hash(_hash, values);
                if (_valuesWriter is not null)
                {
                    old.Offset = _values!.Position;
                    _valuesWriter.Write(values.Length);
                    foreach (var value in values)
                    {
                        _valuesWriter.Write(value);
                    }
                }
            }
            _valuesWriter?.Flush();

            // New: keys that occur twice are left out, so no update rests on a guess
            var newKeys = new HashSet<string>();
            var newDuplicates = new HashSet<string>();
            await foreach (var entry in newSide.ReadAsync(_context, cancellationToken))
            {
                if (Key(entry, _keyFields) is { } key && !newKeys.Add(key))
                {
                    newDuplicates.Add(key);
                }
            }
            newKeys.Clear();

            await foreach (var entry in newSide.ReadAsync(_context, cancellationToken))
            {
                if (Key(entry, _keyFields) is not { } key)
                {
                    await FailAsync(entry, false, $"New record {entry.Index + 1:N0} has no value in the key field(s) {string.Join(", ", _keyFields)}", cancellationToken);
                    continue;
                }

                ref var old = ref CollectionsMarshal.GetValueRefOrNullRef(_old, key);
                if (newDuplicates.Contains(key))
                {
                    if (!Unsafe.IsNullRef(ref old))
                    {
                        old.State |= Hit; // neither deleted nor compared
                    }
                    await FailAsync(entry, false, $"The key {Display(key)} occurs more than once on New", cancellationToken);
                    continue;
                }
                if (Unsafe.IsNullRef(ref old))
                {
                    _added++;
                    await _outputs.AddAsync(AddedPort, entry, false, null, cancellationToken);
                    continue;
                }
                old.State |= Hit;
                if ((old.State & Duplicate) != 0)
                {
                    _leftOut++;
                    continue;
                }

                var values = _node.Values(entry, _compared, _parameters.Precision);
                if (Hash(_hash, values) == old.Hash)
                {
                    _unchanged++;
                    if (_parameters.OutputUnchanged)
                    {
                        await _outputs.AddAsync(UnchangedPort, entry, false, null, cancellationToken);
                    }
                    continue;
                }

                _changed++;
                JsonObject? json = null;
                if (_changedFieldsProperty is not null)
                {
                    json = WithChangedFields(entry, ChangedFields(old.Offset, values));
                }
                await _outputs.AddAsync(ChangedPort, entry, false, json, cancellationToken);
            }

            // Old again: what New didn't have is deleted
            await foreach (var entry in oldSide.ReadAsync(_context, cancellationToken))
            {
                if (Key(entry, _keyFields) is not { } key)
                {
                    await FailAsync(entry, true, $"Old record {entry.Index + 1:N0} has no value in the key field(s) {string.Join(", ", _keyFields)}", cancellationToken);
                    continue;
                }
                var old = _old[key];
                if ((old.State & Duplicate) != 0)
                {
                    await FailAsync(entry, true, $"The key {Display(key)} occurs more than once on Old", cancellationToken);
                }
                else if ((old.State & Hit) == 0)
                {
                    _deleted++;
                    await _outputs.AddAsync(DeletedPort, entry, true, null, cancellationToken);
                }
            }
        }

        static private string Display(string key) => key.Replace('\u001F', '/');

        private List<string> ChangedFields(long offset, string[] values)
        {
            _values!.Position = offset;
            using var reader = new BinaryReader(_values, Encoding.UTF8, leaveOpen: true);
            var count = reader.ReadInt32();
            var changed = new List<string>();
            for (var i = 0; i < count; i++)
            {
                if (reader.ReadString() != values[i])
                {
                    changed.Add(_compared[i]);
                }
            }
            return changed;
        }

        /// <summary>A copy of the JSON with the names of the changed fields, in <c>properties</c> for features.</summary>
        private JsonObject WithChangedFields(Entry entry, List<string> changed)
        {
            var json = (JsonObject)entry.Json.DeepClone();
            var target = json["properties"] as JsonObject ?? json;
            target[_changedFieldsProperty!] = string.Join(',', changed);
            return json;
        }

        private async ValueTask FailAsync(Entry entry, bool fromOld, string message, CancellationToken cancellationToken)
        {
            _failed++;
            switch (_context.ErrorMode)
            {
                case PipeNodeErrorMode.ErrorOutput:
                    var json = (JsonObject)entry.Json.DeepClone();
                    json["error"] = new JsonObject
                    {
                        ["message"] = message,
                        ["type"] = nameof(PipeException)
                    };
                    await _outputs.AddAsync(PipePorts.Error, entry, fromOld, json, cancellationToken);
                    break;

                case PipeNodeErrorMode.Continue:
                    if (_failed <= LoggedErrors)
                    {
                        _context.Logger.LogWarning("{Message}; left out", message);
                    }
                    break;

                default:
                    throw new PipeException(message);
            }
        }

        public void LogCounts()
        {
            _context.Logger.LogInformation("{Added:N0} added, {Changed:N0} changed, {Deleted:N0} deleted, {Unchanged:N0} unchanged",
                _added, _changed, _deleted, _unchanged);
            if (_failed > 0)
            {
                _context.Logger.LogWarning("{Failed:N0} record(s) without a key or with a key that occurs more than once", _failed);
            }
            if (_leftOut > 0)
            {
                _context.Logger.LogWarning("{LeftOut:N0} record(s) of New left out: their key occurs more than once on Old", _leftOut);
            }
        }

        public async ValueTask DisposeAsync()
        {
            _hash.Dispose();
            if (_valuesWriter is not null)
            {
                await _valuesWriter.DisposeAsync();
            }
            if (_values is not null)
            {
                await _values.DisposeAsync();
            }
        }
    }
}
