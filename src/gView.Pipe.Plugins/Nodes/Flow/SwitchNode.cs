using gView.Pipe.Abstraction.Data;
using gView.Pipe.Abstraction.Nodes;
using gView.Pipe.Plugins.Common;
using System.Text.Json.Nodes;

namespace gView.Pipe.Plugins.Nodes.Flow;

public sealed class SwitchNodeParameters
{
    [PipeParameter(Label = "Value", Description = "The value that decides the output, usually a field such as {{ $json.country }}", Order = 1)]
    public JsonNode? Value { get; set; }

    [PipeParameter(Label = "Cases", Description = "One output per case, e.g. AT, DE, CH; items matching no case go to fallback", Order = 2)]
    public List<JsonNode?> Cases { get; set; } = new();
}

[PipeNodeExamples]
[PipeNode(PipeBuiltInNodes.Switch, "Switch",
    Category = "Flow",
    Description = "Routes each item, or each record of a record set, to the output of the first matching case.")]
public sealed class SwitchNode : IPipeNode<SwitchNodeParameters>, IPipeDynamicPorts
{
    public const string FallbackPort = "fallback";

    static public string CasePort(int index) => $"case-{index}";

    private readonly IPipeRecordSets _recordSets;

    public SwitchNode(IPipeRecordSets recordSets)
    {
        _recordSets = recordSets;
    }

    static private string Port(SwitchNodeParameters parameters)
    {
        var caseIndex = parameters.Cases.FindIndex(c => PipeConditions.Evaluate(parameters.Value, PipeConditionOperation.IsEqual, c));
        return caseIndex >= 0 ? CasePort(caseIndex) : FallbackPort;
    }

    public async Task<PipeNodeResult> ExecuteAsync(IPipeNodeContext context, CancellationToken cancellationToken)
    {
        var items = context.GetInput();
        if (_recordSets.AreSets(items))
        {
            // one set per output that gets records (ADR 0049)
            await using var setOutputs = _recordSets.CreateOutputs(context, items);
            await foreach (var record in _recordSets.ReadAsync(context, items, cancellationToken))
            {
                string port;
                try
                {
                    port = Port(_recordSets.GetParameters<SwitchNodeParameters>(context, record));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    await setOutputs.FailAsync(record, ex, cancellationToken);
                    continue;
                }
                await setOutputs.AddAsync(port, record, cancellationToken);
            }
            return await setOutputs.CompleteAsync(cancellationToken);
        }

        var outputs = new Dictionary<string, List<PipeItem>>();

        for (var i = 0; i < items.Count; i++)
        {
            var port = Port(context.GetParameters<SwitchNodeParameters>(items[i], i));

            if (!outputs.TryGetValue(port, out var portItems))
            {
                outputs[port] = portItems = new List<PipeItem>();
            }
            portItems.Add(items[i]);
        }

        return new PipeNodeResult(outputs.ToDictionary(p => p.Key, p => (IReadOnlyList<PipeItem>)p.Value));
    }

    public IReadOnlyList<PipePort> GetInputs(JsonObject parameters) => [new PipePort(PipePorts.Main)];

    public IReadOnlyList<PipePort> GetOutputs(JsonObject parameters)
    {
        var cases = parameters.FirstOrDefault(p => p.Key.Equals("cases", StringComparison.OrdinalIgnoreCase)).Value as JsonArray;
        var ports = Enumerable.Range(0, cases?.Count ?? 0)
            .Select(i => new PipePort(CasePort(i), PipeConditions.ToText(cases![i])))
            .ToList();
        ports.Add(new PipePort(FallbackPort, "Fallback"));
        return ports;
    }
}
