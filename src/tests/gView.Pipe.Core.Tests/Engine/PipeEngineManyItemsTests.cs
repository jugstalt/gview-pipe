using gView.Pipe.Abstraction.Execution;
using gView.Pipe.Abstraction.Nodes;
using gView.Pipe.Core.Expressions;
using gView.Pipe.Core.Options;
using gView.Pipe.Core.Workflows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Text.Json.Nodes;

namespace gView.Pipe.Core.Tests.Engine;

/// <summary>Runs over many items (ADR 0046).</summary>
public class PipeEngineManyItemsTests(ITestOutputHelper output)
{
    static private object Items(int count) => new { items = Enumerable.Range(0, count).Select(n => new { n }).ToArray() };

    static private async Task<PipeExecution> RunAsync(Abstraction.Workflows.PipeWorkflow workflow, Action<PipeCoreOptions> configure)
    {
        using var services = PipeTestHost.Create();
        // AddPipeCore registers its options instance as it is; the engine reads these values per run
        configure(services.GetRequiredService<Microsoft.Extensions.Options.IOptions<PipeCoreOptions>>().Value);
        return await services.Engine().ExecuteAsync(workflow);
    }

    [Fact]
    public async Task A_node_run_keeps_only_the_input_items_an_execution_would_store()
    {
        var workflow = new PipeWorkflowBuilder()
            .Node("emit", TestNodeIds.Emit, Items(10))
            .Node("tag", TestNodeIds.Tag, new { field = "n", value = "changed" })
            .Connect("emit", "tag")
            .Build();

        var execution = await RunAsync(workflow, o => o.Executions.MaxSavedItems = 3);

        var run = execution.NodeRuns["tag"];
        Assert.Equal(PipeExecutionStatus.Success, execution.Status);
        // a snapshot from before the node changed the items, cut to the limit; the count stays complete
        Assert.Equal([0, 1, 2], run.Inputs![PipePorts.Main].Select(i => i.Json["n"]!.GetValue<int>()));
        Assert.Equal(10, run.InputCounts[PipePorts.Main]);
        // outputs are all there: the API and sub-workflows return them
        Assert.Equal(10, run.Outputs![PipePorts.Main].Count);
    }

    [Fact]
    public async Task Many_JavaScript_evaluations_leave_a_warning_and_references_dont()
    {
        var workflow = new PipeWorkflowBuilder()
            .Node("emit", TestNodeIds.Emit, Items(20))
            .Node("slow", TestNodeIds.Tag, new { field = "double", value = "{{ $json.n * 2 }}" })
            .Node("fast", TestNodeIds.Tag, new { field = "copy", value = "{{ $json.n }}" })
            .Connect("emit", "slow")
            .Connect("slow", "fast")
            .Build();

        var execution = await RunAsync(workflow, o => o.Scripts.ManyEvaluationsWarning = 10);

        Assert.Equal(PipeExecutionStatus.Success, execution.Status);
        var warning = Assert.Single(execution.NodeRuns["slow"].Logs, l => l.Level == LogLevel.Warning);
        Assert.Contains("20 expressions ran as JavaScript", warning.Message);
        Assert.Contains("{{ $json.n * 2 }}", warning.Message);
        Assert.DoesNotContain(execution.NodeRuns["fast"].Logs, l => l.Level == LogLevel.Warning);
        Assert.Equal(38, execution.NodeRuns["fast"].Outputs![PipePorts.Main][19].Json["double"]!.GetValue<int>());
    }

    /// <summary>Prints timings for ADR 0046; asserts nothing about time. Run with --filter-method or from the IDE.</summary>
    [Fact(Explicit = true)]
    public void Benchmark_expressions_over_many_features()
    {
        const int count = 20_000;
        var features = Enumerable.Range(0, count).Select(i =>
        {
            var coordinates = new JsonArray();
            for (var k = 0; k < 20; k++)
            {
                coordinates.Add(new JsonArray(16.3 + k * 0.001, 48.2 + i * 1e-6));
            }
            return new JsonObject
            {
                ["type"] = "Feature",
                ["geometry"] = new JsonObject { ["type"] = "LineString", ["coordinates"] = coordinates },
                ["properties"] = new JsonObject { ["oid"] = i, ["branchOid"] = i % 300, ["name"] = "line " + i, ["feeder"] = "F" + (i % 12) }
            };
        }).ToList();

        var engine = new PipeJavaScriptEngine(Microsoft.Extensions.Options.Options.Create(new PipeCoreOptions()));
        void Measure(string label, string template, bool shared)
        {
            engine.Evaluate(template, new() { Json = features[0], Input = shared ? features : null });
            var watch = Stopwatch.StartNew();
            for (var i = 0; i < count; i++)
            {
                engine.Evaluate(template, new() { Json = features[i], ItemIndex = i, Input = shared ? features : null });
            }
            output.WriteLine($"{label,-60} {watch.Elapsed.TotalMilliseconds * 1000 / count,7:F1} µs/item");
        }

        Measure("reference, fresh engine per evaluation", "{{ $json.properties.branchOid }}", shared: false);
        Measure("reference, shared engine", "{{ $json.properties.branchOid }}", shared: true);
        Measure("$itemIndex + 1, fresh engine per evaluation", "{{ $itemIndex + 1 }}", shared: false);
        Measure("$itemIndex + 1, shared engine", "{{ $itemIndex + 1 }}", shared: true);
        Measure("$json.properties.oid * 2, fresh engine per evaluation", "{{ $json.properties.oid * 2 }}", shared: false);
        Measure("$json.properties.oid * 2, shared engine", "{{ $json.properties.oid * 2 }}", shared: true);
    }
}
