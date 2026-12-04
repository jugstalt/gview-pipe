using gView.Pipe.Abstraction.Data;
using gView.Pipe.Abstraction.Nodes;
using System.ComponentModel.DataAnnotations;

namespace gView.Pipe.Plugins.Nodes.Transform;

public enum LimitKeep
{
    [PipeEnumValue("The items at the start, e.g. the newest after sorting by date descending")]
    FirstItems,

    [PipeEnumValue("The items at the end")]
    LastItems
}

public sealed class LimitNodeParameters
{
    [PipeParameter(Label = "Max items", Expressions = false, Description = "How many items go on, e.g. 10; the rest is dropped")]
    [Range(0, int.MaxValue)]
    public int MaxItems { get; set; } = 1;

    [PipeParameter(Label = "Keep", Expressions = false, Description = "Which items are kept")]
    public LimitKeep Keep { get; set; } = LimitKeep.FirstItems;
}

[PipeNode(PipeBuiltInNodes.Limit, "Limit",
    Category = "Transform",
    Description = "Keeps only the first or the last N items, or records of a record set.")]
[PipeNodeExamples]
public sealed class LimitNode : IPipeNode<LimitNodeParameters>
{
    private readonly IPipeRecordSets _recordSets;

    public LimitNode(IPipeRecordSets recordSets)
    {
        _recordSets = recordSets;
    }

    public async Task<PipeNodeResult> ExecuteAsync(IPipeNodeContext context, CancellationToken cancellationToken)
    {
        var parameters = context.GetParameters<LimitNodeParameters>();
        var items = context.GetInput();
        var count = Math.Max(0, parameters.MaxItems);

        if (_recordSets.AreSets(items))
        {
            await using var outputs = _recordSets.CreateOutputs(context, items);
            if (count > 0 && parameters.Keep == LimitKeep.FirstItems)
            {
                var kept = 0;
                await foreach (var record in _recordSets.ReadAsync(context, items, cancellationToken))
                {
                    await outputs.AddAsync(PipePorts.Main, record, cancellationToken);
                    if (++kept >= count)
                    {
                        // the rest isn't read at all
                        break;
                    }
                }
            }
            else if (count > 0)
            {
                // the last ones: only as many records as kept are held
                var last = new Queue<PipeRecord>();
                await foreach (var record in _recordSets.ReadAsync(context, items, cancellationToken))
                {
                    if (last.Count == count)
                    {
                        last.Dequeue();
                    }
                    last.Enqueue(record);
                }
                foreach (var record in last)
                {
                    await outputs.AddAsync(PipePorts.Main, record, cancellationToken);
                }
            }
            return await outputs.CompleteAsync(cancellationToken);
        }

        var keptItems = parameters.Keep == LimitKeep.LastItems ? items.TakeLast(count) : items.Take(count);
        return PipeNodeResult.FromMain(keptItems.ToList());
    }
}
