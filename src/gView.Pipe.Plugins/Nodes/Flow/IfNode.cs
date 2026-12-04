using gView.Pipe.Abstraction.Data;
using gView.Pipe.Abstraction.Nodes;
using gView.Pipe.Plugins.Common;

namespace gView.Pipe.Plugins.Nodes.Flow;

public sealed class IfNodeParameters : PipeConditionParameters
{
}

[PipeNodeExamples]
[PipeNode(PipeBuiltInNodes.If, "If",
    Category = "Flow",
    Description = "Routes each item, or each record of a record set, to 'true' or 'false' depending on a condition.",
    Outputs = new[] { TruePort, FalsePort })]
public sealed class IfNode : IPipeNode<IfNodeParameters>
{
    public const string TruePort = "true";
    public const string FalsePort = "false";

    private readonly IPipeRecordSets _recordSets;

    public IfNode(IPipeRecordSets recordSets)
    {
        _recordSets = recordSets;
    }

    public async Task<PipeNodeResult> ExecuteAsync(IPipeNodeContext context, CancellationToken cancellationToken)
    {
        var items = context.GetInput();
        if (_recordSets.AreSets(items))
        {
            // one set per output that gets records (ADR 0049)
            await using var outputs = _recordSets.CreateOutputs(context, items);
            await foreach (var record in _recordSets.ReadAsync(context, items, cancellationToken))
            {
                string port;
                try
                {
                    port = PipeConditions.Evaluate(_recordSets.GetParameters<IfNodeParameters>(context, record)) ? TruePort : FalsePort;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    await outputs.FailAsync(record, ex, cancellationToken);
                    continue;
                }
                await outputs.AddAsync(port, record, cancellationToken);
            }
            return await outputs.CompleteAsync(cancellationToken);
        }

        var matches = new List<PipeItem>();
        var others = new List<PipeItem>();

        for (var i = 0; i < items.Count; i++)
        {
            var parameters = context.GetParameters<IfNodeParameters>(items[i], i);
            (PipeConditions.Evaluate(parameters) ? matches : others).Add(items[i]);
        }

        return PipeNodeResult.FromPorts((TruePort, matches), (FalsePort, others));
    }
}
