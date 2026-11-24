using gView.Pipe.Abstraction;
using gView.Pipe.Abstraction.Data;
using gView.Pipe.Abstraction.Expressions;
using gView.Pipe.Abstraction.Nodes;
using gView.Pipe.Abstraction.Serialization;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace gView.Pipe.Plugins.Nodes.Transform;

public enum CodeNodeMode
{
    [PipeEnumValue("Runs once: items holds all input items, return an array of objects", Label = "Once for all items")]
    AllItems,

    [PipeEnumValue("Runs per item with $json: return an object, or null to drop the item", Label = "Once per item")]
    EachItem
}

public sealed class CodeNodeParameters
{
    public const string DefaultCode = """
        // items: array with the JSON of all input items
        // return an array of objects; console.log writes to the log
        return items.map(item => ({ ...item, processed: true }));
        """;

    [PipeParameter(Label = "Mode", Order = 1, Expressions = false, Description = "How often the code runs")]
    public CodeNodeMode Mode { get; set; } = CodeNodeMode.AllItems;

    [PipeParameter(Label = "JavaScript", Order = 2, Code = true, CodeLanguage = "javascript",
        Description = "Available: items (once for all), $json, $itemIndex (per item), $input, $node, $workflow, $execution, $now")]
    public string Code { get; set; } = DefaultCode;
}

[PipeNode(PipeBuiltInNodes.Code, "Code",
    Category = "Transform",
    Description = "Transforms items with JavaScript, once for all items or once per item.")]
[PipeNodeExamples]
public sealed class CodeNode : IPipeNode<CodeNodeParameters>
{
    private readonly IPipeScriptRunner _scripts;

    public CodeNode(IPipeScriptRunner scripts)
    {
        _scripts = scripts;
    }

    public Task<PipeNodeResult> ExecuteAsync(IPipeNodeContext context, CancellationToken cancellationToken)
    {
        // read raw: the code must not go through {{ }} evaluation
        var parameters = context.RawParameters.Deserialize<CodeNodeParameters>(PipeJson.Options) ?? new CodeNodeParameters();
        var items = context.GetInput();
        Action<string> log = message => context.Logger.LogInformation("[{Workflow}/{Node}] {Message}", context.WorkflowName, context.NodeName, message);

        var output = parameters.Mode == CodeNodeMode.EachItem
            ? RunEachItem(context, parameters.Code, items, log, cancellationToken)
            : RunAllItems(context, parameters.Code, items, log, cancellationToken);

        return Task.FromResult(PipeNodeResult.FromMain(output));
    }

    private List<PipeItem> RunAllItems(IPipeNodeContext context, string code, IReadOnlyList<PipeItem> items, Action<string> log, CancellationToken cancellationToken)
    {
        // the items are lent to the array only while the script gets them (as JSON text) instead of being copied first;
        // the node received its own copies, and Clear detaches them again
        var array = new JsonArray();
        JsonNode? result;
        try
        {
            foreach (var item in items)
            {
                array.Add(item.Json);
            }
            result = _scripts.Run(code, context.CreateExpressionScope(), new Dictionary<string, JsonNode?> { ["items"] = array }, log, cancellationToken);
        }
        finally
        {
            array.Clear();
        }

        var objects = result switch
        {
            null => [],
            JsonArray returned => returned.Select((node, index) => node as JsonObject
                ?? throw new PipeException($"Code returned an array whose element {index} is not an object")).ToList(),
            JsonObject single => [single],
            _ => throw new PipeException("Code must return an array of objects")
        };
        // the result was parsed for this node alone: detach the objects instead of copying them
        (result as JsonArray)?.Clear();

        // with an unchanged item count, binary attachments stay with their item
        var keepBinary = objects.Count == items.Count;
        return objects.Select((json, index) => new PipeItem(json)
        {
            Binary = keepBinary ? items[index].Binary : new()
        }).ToList();
    }

    private List<PipeItem> RunEachItem(IPipeNodeContext context, string code, IReadOnlyList<PipeItem> items, Action<string> log, CancellationToken cancellationToken)
    {
        var output = new List<PipeItem>(items.Count);

        for (var i = 0; i < items.Count; i++)
        {
            var result = _scripts.Run(code, context.CreateExpressionScope(items[i], i), log: log, cancellationToken: cancellationToken);
            switch (result)
            {
                case null:
                    break;
                case JsonObject json:
                    // parsed for this item alone, so no copy is needed
                    output.Add(new PipeItem(json) { Binary = items[i].Binary });
                    break;
                default:
                    throw new PipeException($"Code must return an object or null (item {i})");
            }
        }

        return output;
    }
}
