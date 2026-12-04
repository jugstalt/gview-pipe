using gView.Pipe.Abstraction;
using gView.Pipe.Abstraction.Data;
using gView.Pipe.Abstraction.Nodes;
using Microsoft.Extensions.Logging;
using System.ComponentModel.DataAnnotations;

namespace gView.Pipe.Plugins.Nodes.Transform;

public enum RecordSetOperation
{
    [PipeEnumValue("Reads the records once and keeps them for this run, so the nodes behind read from there instead of the data source each, e.g. before two branches")]
    Cache,

    [PipeEnumValue("Turns the records into items, e.g. for HTTP Request or Code; use Limit to look at the first ones", Label = "To items")]
    ToItems,

    [PipeEnumValue("Turns items into a record set, e.g. to keep many items on disk instead of in memory", Label = "From items")]
    FromItems
}

public enum RecordSetKeepIn
{
    [PipeEnumValue("In memory while small, in the temp folder of the run above Pipe:BinaryMemoryThreshold")]
    Automatic,

    [PipeEnumValue("In memory: fastest to read again, up to 2 GB")]
    Memory,

    [PipeEnumValue("In the temp folder of the run, deleted when it ends: for more records than fit into memory", Label = "Temp folder")]
    TempFolder
}

public sealed class RecordSetNodeParameters
{
    [PipeParameter(Label = "Operation", Order = 1, Expressions = false, Description = "What to do with the record sets or items of the input")]
    public RecordSetOperation Operation { get; set; } = RecordSetOperation.Cache;

    [PipeParameter(Label = "Keep in", Order = 2, Expressions = false, ShowWhen = nameof(Operation), ShowWhenValues = ["cache", "fromItems"],
        Description = "Where the records of the new set are kept until the run ends")]
    public RecordSetKeepIn KeepIn { get; set; } = RecordSetKeepIn.Automatic;

    [PipeParameter(Label = "Limit", Order = 3, Expressions = false, ShowWhen = nameof(Operation), ShowWhenValues = ["toItems"],
        Description = "At most this many items, e.g. 100 to look at the first records; 0 turns all of them into items")]
    [Range(0, int.MaxValue)]
    public int Limit { get; set; }

    [PipeParameter(Label = "Binary fields", Order = 4, Expressions = false, Advanced = true, ShowWhen = nameof(Operation), ShowWhenValues = ["fromItems"],
        Description = "Field → type of fields kept in a compact binary form, e.g. geometry → wkb with the gView GIS plugin")]
    public Dictionary<string, string> BinaryFields { get; set; } = new();
}

[PipeNode(PipeBuiltInNodes.RecordSet, "Record Set",
    Category = "Transform",
    Description = "Record sets stand for many records without making them items, so millions of them pass with little memory: "
                  + "caches a set read on demand, or turns sets into items and back. Filter, If, Switch, Set and Limit take sets as well as items.")]
[PipeNodeExamples]
public sealed class RecordSetNode : IPipeNode<RecordSetNodeParameters>
{
    private readonly IPipeRecordSets _recordSets;

    public RecordSetNode(IPipeRecordSets recordSets)
    {
        _recordSets = recordSets;
    }

    public async Task<PipeNodeResult> ExecuteAsync(IPipeNodeContext context, CancellationToken cancellationToken)
    {
        var parameters = context.GetParameters<RecordSetNodeParameters>();
        var items = context.GetInput();
        var isSets = _recordSets.AreSets(items);
        var placement = parameters.KeepIn switch
        {
            RecordSetKeepIn.Memory => PipeBinaryPlacement.Memory,
            RecordSetKeepIn.TempFolder => PipeBinaryPlacement.File,
            _ => PipeBinaryPlacement.Auto
        };

        switch (parameters.Operation)
        {
            case RecordSetOperation.Cache:
                if (!isSets)
                {
                    throw new PipeException("Cache needs record sets, e.g. of SQL with Output Record set; for items use From items");
                }
                await using (var writer = await _recordSets.CreateAsync(context, items, placement, cancellationToken))
                {
                    await foreach (var record in _recordSets.ReadAsync(context, items, cancellationToken))
                    {
                        writer.Add(record);
                    }
                    context.Logger.LogInformation("{Count:N0} record(s) cached", writer.Count);
                    return PipeNodeResult.FromMain([await writer.CompleteAsync(cancellationToken)]);
                }

            case RecordSetOperation.ToItems:
                var limit = parameters.Limit > 0 ? parameters.Limit : int.MaxValue;
                if (!isSets)
                {
                    return PipeNodeResult.FromMain(items.Take(limit).Select(i => i.Clone()));
                }
                var output = new List<PipeItem>();
                await foreach (var record in _recordSets.ReadAsync(context, items, cancellationToken))
                {
                    output.Add(_recordSets.ToItem(record));
                    if (output.Count >= limit)
                    {
                        break;
                    }
                }
                return PipeNodeResult.FromMain(output);

            case RecordSetOperation.FromItems:
                if (isSets)
                {
                    throw new PipeException("The input is already a record set; use Cache to keep it");
                }
                if (items.Count == 0)
                {
                    return PipeNodeResult.Empty;
                }
                var binaryFields = parameters.BinaryFields
                    .Where(f => !string.IsNullOrWhiteSpace(f.Key) && !string.IsNullOrWhiteSpace(f.Value))
                    .ToDictionary(f => f.Key.Trim(), f => f.Value.Trim());
                await using (var writer = await _recordSets.CreateAsync(context, null, placement, cancellationToken))
                {
                    foreach (var item in items)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var record = _recordSets.FromItem(item, binaryFields);
                        // the schema of the first item; the types come from the first item that has a value
                        writer.Fields ??= record.Json.Select(p => p.Key)
                            .Concat(binaryFields.Keys.Where(f => !record.Json.ContainsKey(f)))
                            .Select(name => new PipeRecordField(name, binaryFields.TryGetValue(name, out var type) ? type : null))
                            .ToList();
                        writer.Add(record);
                    }
                    return PipeNodeResult.FromMain([await writer.CompleteAsync(cancellationToken)]);
                }

            default:
                throw new PipeException($"Unknown operation {parameters.Operation}");
        }
    }
}
