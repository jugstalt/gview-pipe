# Writing a node

A node is a class that implements `IPipeNode<TParameters>` and carries a `[PipeNode]` attribute. Reference `gView.Pipe.Abstraction` only.

## A first node

```csharp
using gView.Pipe.Abstraction.Data;
using gView.Pipe.Abstraction.Nodes;

namespace MyCompany.PipeNodes;

public sealed class ShoutNodeParameters
{
    [PipeParameter(Label = "Field", Description = "The text field to turn to upper case")]
    public string Field { get; set; } = "name";
}

[PipeNode("9d6c1c3e-6a60-4b3a-9c43-0f6b6a6f2b11", "Shout",
    Category = "Transform",
    Description = "Turns a text field of each item to upper case.")]
public sealed class ShoutNode : PipeItemNodeBase<ShoutNodeParameters>
{
    protected override Task<PipeItem?> ProcessItemAsync(
        PipeItem item, ShoutNodeParameters parameters, IPipeNodeContext context, CancellationToken cancellationToken)
    {
        if (item.Json[parameters.Field]?.GetValue<string>() is { } text)
        {
            item.Json[parameters.Field] = text.ToUpperInvariant();
        }

        return Task.FromResult<PipeItem?>(item);   // null drops the item
    }
}
```

1. **The attribute.** `[PipeNode("<guid>", "Name")]` registers the class. Create a **new GUID** for every node and never change it: workflows store the id, not the class name, so you may rename and move classes freely. `Category` decides the palette group, `Description` the tooltip and the node reference.
2. **The parameters.** A class with a parameterless constructor. The editor generates the form from its public properties ([Parameters and the editor form](parameters.md)).
3. **The logic.** `PipeItemNodeBase<T>` calls `ProcessItemAsync` for every item, with the parameters already evaluated for that item (`{{ }}` expressions resolved). For anything else implement `IPipeNode<T>` yourself:

```csharp
public Task<PipeNodeResult> ExecuteAsync(IPipeNodeContext context, CancellationToken cancellationToken)
{
    var items = context.GetInput();                       // all items of the main input
    var parameters = context.GetParameters<MyParameters>(items.FirstOrDefault());
    // ...
    return Task.FromResult(PipeNodeResult.FromMain(result));
}
```

A **new instance** of the class is created for every execution and constructor injection works, so don't keep state between runs. Services come from the application's container (plugins can add their own, see [Plugins](plugins.md)).

## The context

`IPipeNodeContext` is everything a node needs:

| Member | Purpose |
|---|---|
| `GetInput(port)` | The items that arrived on an input port (default `main`). |
| `GetParameters<T>(item, index)` | The parameters with all `{{ }}` expressions evaluated against `item`. |
| `RawParameters` | The stored parameters, expressions **not** evaluated. |
| `Evaluate(template, item)` | Evaluates a template string such as `"Hello {{ $json.name }}"`. |
| `GetCredentialAsync<T>(id)` | The decrypted data of a credential, bound to your credential class. |
| `Logger` | Writes to the application log and to the node's **Logs** tab. |
| `ReportProgress(progress)` | Tells how far the node is while it runs, e.g. `new PipeNodeProgress(done, total, "group 4")`; the editor shows it as a bar on the node. Call it as often as you like: the engine passes on at most two reports a second, and the last one before a long step still arrives. It isn't stored; log what the history needs. |
| `BinaryStore` | Reads and writes the bytes of binary attachments. `CreateAsync(fileName, mimeType, placement)` writes large content piece by piece without holding it in memory; `placement` keeps it in memory (`Memory`), in a temp file of the run (`File`) or decides by size (`Auto`). |
| `ExecuteWorkflowAsync(id, items)` | Runs another workflow as a sub-workflow. |
| `Environment`, `Variables` | The environment of the run and its resolved [variables](../user-guide/variables.md). Mask `Variables.SecretValues` in anything the node outputs. |
| `WorkflowId`, `WorkflowName`, `ExecutionId`, `NodeId`, `NodeName` | Where you are. |
| `Services` | The services of the current execution scope. |

## Items

A `PipeItem` is a `JsonObject` (`item.Json`) plus `Binary`, a dictionary of attachment references by name. The engine clones items on their way into a node, so changing them doesn't affect other branches. To produce a new item, build a new `PipeItem(new JsonObject { ... })`. Keep `Binary` when the item still stands for the same file.

## Record sets

A [record set](../user-guide/expressions.md#record-sets) is one item that stands for many records (ADR 0049). Inject `IPipeRecordSets` to work with them:

- A node derived from `PipeItemNodeBase<T>` learns sets by overriding `SupportsRecordSets => true`: each record then goes through `ProcessItemAsync` like an item, and the results go into a new set. Override `OutputFields` when the node changes the schema. Only do it for logic that suits millions of records, not for a request or a mail per record.
- Other nodes check `AreSets(items)`, read with `ReadAsync(context, sets)` (it reports the progress), evaluate with `GetParameters<T>(context, record)` (`$set` included) and write with `CreateOutputs(context, sets)`: `AddAsync(port, record)` per record, `FailAsync(record, error)` when one fails (it applies the error setting of the node), `CompleteAsync()` for the result, one set per port that got records.
- A source of its own (a query run when a node reads the set) implements `IPipeRecordSource` and is registered as a singleton in an `IPipePluginStartup`; the node makes its sets with `CreateQuerySet(provider, query)`, which signs them, so made-up set items never reach the source.
- A plugin with a binary format for fields (e.g. WKB) registers an `IPipeRecordBinaryConverter`: to JSON for expressions, from JSON when a node assigns the field, to text for files, and optionally a summary such as the bounding box.

## Ports

By default a node has one input and one output, `main`. Declare others on the attribute:

```csharp
[PipeNode("…", "Split by Size", Outputs = new[] { "small", "large" })]
```

and return the items per port:

```csharp
return PipeNodeResult.FromPorts(("small", small), ("large", large));
```

A port that gets no items stays empty, and nodes behind it are skipped. If the number of ports depends on the parameters (like Switch), implement `IPipeDynamicPorts`: `GetInputs` and `GetOutputs` receive the stored parameters and return the ports. Nodes with the error mode *Route items to an error output* get an extra `error` port from the engine.

## Expressions in code

Parameters are evaluated for you. To run **JavaScript** from a node (a Code-like node), inject `IPipeScriptRunner`:

```csharp
var scope = context.CreateExpressionScope(item, index);
var result = _scripts.Run(code, scope, log: line => context.Logger.LogInformation("{Line}", line), cancellationToken: cancellationToken);
```

Don't reference the JavaScript engine (Jint) from plugins. A **code** field must not be evaluated as an expression: mark it `[PipeParameter(Code = true)]` and read it from `context.RawParameters`, because `GetParameters` evaluates `{{ }}` in every string.

## Triggers

A trigger starts executions. Implement `IPipeTriggerNode` next to `IPipeNode<T>`:

```csharp
public Task<IAsyncDisposable?> ActivateAsync(IPipeTriggerContext context, CancellationToken cancellationToken)
{
    var parameters = context.GetParameters<MyTriggerParameters>();
    var registration = context.Host.RegisterSchedule("*/5 * * * *", TimeZoneInfo.Utc,
        ct => context.FireAsync([new PipeItem()], ct));
    // registration is an IDisposable that removes the schedule; wrap it in an IAsyncDisposable
    return Task.FromResult<IAsyncDisposable?>(new Handle(registration));
}
```

- `ActivateAsync` is called when an active workflow is saved or the app starts. Return a handle that disarms the trigger.
- `context.Host` offers `RegisterSchedule` (cron) and `RegisterWebhook` (HTTP, served by `MapPipeWebhooks()`).
- `FireAsync` starts an execution at this trigger and completes when it has finished. It returns `null` when the workflow's limit of concurrent runs skipped the run, or when it left the queue. Pass a `PipeQueueTicket` in `PipeTriggerFireOptions` to learn whether the run started, waits or was skipped, and to take it out of the queue with `TryAbandon` (see the Webhook Trigger).
- `ExecuteAsync` of a trigger usually just passes the trigger items on: `PipeNodeResult.FromMain(context.GetInput())`.
- `IPipeSubWorkflowTrigger` and `IPipeErrorTrigger` are markers for the entry points of sub-workflows and error workflows.

## Errors

- Throw `PipeException` for expected problems with a message the user can act on ("Select a connection"). The message appears on the node.
- Throw `PipeNodeException(message, items)` when you have result items worth keeping even though the node failed (for example the output of scripts that ran). With the error mode *Continue* or *Error output* the engine passes those items on instead of the input items.
- Respect `cancellationToken`; the user can stop a run.
- Retries and timeouts are done by the engine according to the node's settings.

## Hints

`IPipeNodeHints.GetHints(parameters)` returns notes the editor shows above the parameters, for example the URL of a webhook or a warning about a missing credential.

## Changing parameters later

Increase `Version` on the attribute when you rename or restructure parameters, and implement `IPipeNodeMigration`. The engine calls `MigrateParameters(fromVersion, parameters)` before running a node whose workflow was saved with an older `typeVersion`.

## Values that depend on the server

A parameter can offer values that the server computes from the other parameters (for example the files of a folder): mark it with `[PipeOptions]` and implement `IPipeParameterOptions` on the node. A `string` becomes a choice of one option, a `List<PipeSelection>` an ordered list whose entries can be switched on and off. `Refreshable = true` adds a refresh button. With `AllowCustomValue = true` the options of a `string` are only suggestions while typing: any other text is kept, e.g. the name of something that doesn't exist yet.

A node can name itself after its parameters: implement `IPipeNodeTitle.GetTitle(parameters)` and return e.g. `"lv_lines (Update)"`, or null when the parameters give no title yet. The editor uses it as the node's name until the user renames the node (`PipeWorkflowNode.AutoName`), adds a number when the name is taken, and moves `$node["…"]` references in the other nodes along.

## Examples

Every node shows examples in the **Examples** tab of the editor and in the node reference. Put them into a file `<NodeClass>.examples.json` next to the class and mark the class with `[PipeNodeExamples]`; the build of this repository embeds every `*.examples.json` (`Directory.Build.props`). In an own project add `<EmbeddedResource Include="**\*.examples.json" />`.

```json
[
  {
    "title": "Shout the name",
    "description": "Each item keeps its fields; the name is in capitals.",
    "parameters": { "field": "name" },
    "input": [ { "name": "Anna", "city": "Graz" } ],
    "output": [ { "name": "ANNA", "city": "Graz" } ]
  }
]
```

| Key | Meaning |
|---|---|
| `title`, `description` | What the example shows, for people. |
| `parameters` | The parameters, as stored in a workflow; the editor offers **Use these parameters**. |
| `given` | What the example needs. `files` (path → text) are put into the folder `files` before it runs; other keys belong to a plugin and its fake, e.g. `ai` with the `answer` of the model. |
| `input`, `output` | Items: an array for the port `main`, or an object with an array per port (`{ "true": […], "false": […] }`). Attachments go into the reserved key `$binary`: `{ "data": { "fileName": "a.csv", "mimeType": "text/csv", "text": "…" } }`; without `text` only the name is compared. |
| `ignore` | Fields of the output whose value changes, e.g. `modifiedAt` or `usage`. |
| `verified` | `false` for examples that can't run in a test (triggers, servers); they are shown only. |

The node guide tests of the repository (`NodeGuideTests`) run every verified example with the engine and compare the output, so an example can't go stale. They also fail when a node has no example or a field no description.

## Testing

`src/tests/gView.Pipe.Plugins.Tests/PluginTestHost.cs` builds a host with the built-in nodes, in memory, and runs workflows. Use the same approach for your plugin: register your assembly in `PipeCoreOptions.PluginAssemblies` and run a workflow made with the `PipeWorkflowBuilder` of `gView.Pipe.Core` or loaded from a JSON file.
