using gView.Pipe.Abstraction.Data;
using gView.Pipe.Abstraction.Nodes;
using gView.Pipe.Plugins.Common;

namespace gView.Pipe.Plugins.Nodes.Flow;

public sealed class FilterNodeParameters : PipeConditionParameters
{
}

[PipeNodeExamples]
[PipeNode(PipeBuiltInNodes.Filter, "Filter",
    Category = "Flow",
    Description = "Keeps only the items that match a condition; of a record set, the records that match.")]
public sealed class FilterNode : PipeItemNodeBase<FilterNodeParameters>
{
    protected override bool SupportsRecordSets => true;

    protected override Task<PipeItem?> ProcessItemAsync(PipeItem item, FilterNodeParameters parameters, IPipeNodeContext context, CancellationToken cancellationToken)
        => Task.FromResult(PipeConditions.Evaluate(parameters) ? item : null);
}
