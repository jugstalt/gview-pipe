using gView.Pipe.Abstraction.Data;
using gView.Pipe.Abstraction.Execution;
using gView.Pipe.Abstraction.Nodes;
using gView.Pipe.Abstraction.Workflows;
using gView.Pipe.Core.Workflows;
using Microsoft.Extensions.DependencyInjection;
using System.Text;
using System.Text.Json.Nodes;

namespace gView.Pipe.Plugins.Tests.Nodes;

/// <summary>Record sets (ADR 0049) through the nodes that learned them.</summary>
public sealed class RecordSetTests
{
    static private readonly object FromItems = new { operation = "fromItems" };
    static private readonly object ToItems = new { operation = "toItems" };

    static private JsonObject[] People() =>
    [
        new JsonObject { ["name"] = "Ada", ["age"] = 36, ["country"] = "AT" },
        new JsonObject { ["name"] = "Ben", ["age"] = 17, ["country"] = "DE" },
        new JsonObject { ["name"] = "Cleo", ["age"] = 52, ["country"] = "AT" },
        new JsonObject { ["name"] = "Dan", ["age"] = 8, ["country"] = "CH" }
    ];

    static private async Task<PipeExecution> RunAsync(PipeWorkflowBuilder builder, IEnumerable<JsonObject> input,
        Action<IServiceCollection>? configure = null, bool success = true)
    {
        using var services = PluginTestHost.Create(configure);
        var execution = await services.GetRequiredService<IPipeEngine>().ExecuteAsync(builder.Build(),
            new PipeExecutionRequest { InputItems = input.Select(j => new PipeItem(j)).ToList() });
        if (success)
        {
            Assert.True(execution.Status == PipeExecutionStatus.Success, execution.Error);
        }
        return execution;
    }

    /// <summary>Start → From items → <paramref name="nodeType"/> → To items per output port.</summary>
    static private PipeWorkflowBuilder Workflow(string nodeType, object parameters, Action<PipeWorkflowNode>? configure = null, params string[] ports)
    {
        var builder = new PipeWorkflowBuilder()
            .Node("start", PipeBuiltInNodes.ManualTrigger)
            .Node("set", PipeBuiltInNodes.RecordSet, FromItems)
            .Node("node", nodeType, parameters, configure)
            .Connect("start", "set")
            .Connect("set", "node");
        foreach (var port in ports.Length == 0 ? [PipePorts.Main] : ports)
        {
            builder.Node("items-" + port, PipeBuiltInNodes.RecordSet, ToItems).Connect("node", "items-" + port, sourcePort: port);
        }
        return builder;
    }

    static private object Condition(string left, string operation, object right)
        => new { value1 = left, operation, value2 = right };

    [Fact]
    public async Task From_items_makes_one_set_with_count_fields_and_preview()
    {
        var execution = await RunAsync(new PipeWorkflowBuilder()
            .Node("start", PipeBuiltInNodes.ManualTrigger)
            .Node("set", PipeBuiltInNodes.RecordSet, FromItems)
            .Connect("start", "set"), People());

        var set = Assert.Single(execution.Output("set"));
        Assert.Equal("RecordSet", set["type"]!.GetValue<string>());
        Assert.Equal("file", set["source"]!.GetValue<string>());
        Assert.Equal(4, set["count"]!.GetValue<long>());
        Assert.Equal(["name:string", "age:integer", "country:string"],
            set["fields"]!.AsArray().Select(f => $"{f!["name"]}:{f["type"]}"));
        Assert.Equal(4, set["preview"]!.AsArray().Count);
        Assert.True(execution.NodeRuns["set"].Outputs![PipePorts.Main][0].Binary.ContainsKey(PipeRecordSets.BinaryName));
    }

    [Fact]
    public async Task Filter_keeps_the_matching_records()
    {
        var execution = await RunAsync(Workflow(PipeBuiltInNodes.Filter, Condition("{{ $json.age }}", "greaterThanOrEqual", 18)), People());

        var set = Assert.Single(execution.Output("node"));
        Assert.Equal(2, set["count"]!.GetValue<long>());
        Assert.Equal(["Ada", "Cleo"], execution.Output("items-main").Select(j => j["name"]!.GetValue<string>()));
    }

    [Fact]
    public async Task If_makes_a_set_per_output_and_none_for_an_output_without_records()
    {
        var execution = await RunAsync(Workflow(PipeBuiltInNodes.If, Condition("{{ $json.age }}", "greaterThanOrEqual", 18), null, "true", "false"), People());

        Assert.Equal(["Ada", "Cleo"], execution.Output("items-true").Select(j => j["name"]!.GetValue<string>()));
        Assert.Equal(["Ben", "Dan"], execution.Output("items-false").Select(j => j["name"]!.GetValue<string>()));

        var none = await RunAsync(Workflow(PipeBuiltInNodes.If, Condition("{{ $json.age }}", "greaterThanOrEqual", 100), null, "true", "false"), People());
        Assert.Empty(none.Output("node", "true"));
        Assert.Single(none.Output("node", "false"));
    }

    [Fact]
    public async Task Switch_routes_records_to_their_case()
    {
        var execution = await RunAsync(
            Workflow(PipeBuiltInNodes.Switch, new { value = "{{ $json.country }}", cases = new[] { "AT", "DE" } }, null, "case-0", "case-1", "fallback"),
            People());

        Assert.Equal(["Ada", "Cleo"], execution.Output("items-case-0").Select(j => j["name"]!.GetValue<string>()));
        Assert.Equal(["Ben"], execution.Output("items-case-1").Select(j => j["name"]!.GetValue<string>()));
        Assert.Equal(["Dan"], execution.Output("items-fallback").Select(j => j["name"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Set_changes_the_records_and_the_schema_and_sees_the_set()
    {
        var execution = await RunAsync(
            Workflow(PipeBuiltInNodes.Set, new
            {
                // $set.count is read in C#, $set.count > 3 in JavaScript
                fields = new Dictionary<string, object> { ["adult"] = "{{ $json.age >= 18 }}", ["of"] = "{{ $set.count }}", ["many"] = "{{ $set.count > 3 }}" },
                rename = new Dictionary<string, string> { ["name"] = "fullName" }
            }),
            People());

        var set = Assert.Single(execution.Output("node"));
        Assert.Equal(["fullName:string", "age:integer", "country:string", "adult:boolean", "of:integer", "many:boolean"],
            set["fields"]!.AsArray().Select(f => $"{f!["name"]}:{f["type"]}"));
        var items = execution.Output("items-main");
        Assert.Equal([true, false, true, false], items.Select(j => j["adult"]!.GetValue<bool>()));
        Assert.All(items, j => Assert.Equal(4, j["of"]!.GetValue<int>()));
        Assert.All(items, j => Assert.True(j["many"]!.GetValue<bool>()));
        Assert.Equal("Ada", items[0]["fullName"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("firstItems", new[] { "Ada", "Ben" })]
    [InlineData("lastItems", new[] { "Cleo", "Dan" })]
    public async Task Limit_keeps_the_first_or_last_records(string keep, string[] names)
    {
        var execution = await RunAsync(Workflow(PipeBuiltInNodes.Limit, new { maxItems = 2, keep }), People());

        Assert.Equal(names, execution.Output("items-main").Select(j => j["name"]!.GetValue<string>()));
    }

    [Fact]
    public async Task To_items_with_a_limit_reads_only_the_first_records()
    {
        var execution = await RunAsync(new PipeWorkflowBuilder()
            .Node("start", PipeBuiltInNodes.ManualTrigger)
            .Node("set", PipeBuiltInNodes.RecordSet, FromItems)
            .Node("items", PipeBuiltInNodes.RecordSet, new { operation = "toItems", limit = 3 })
            .Connect("start", "set")
            .Connect("set", "items"), People());

        Assert.Equal(3, execution.Output("items").Count);
    }

    [Fact]
    public async Task Failing_records_go_to_the_error_output()
    {
        // $json.extra.value fails where extra is missing
        var input = People();
        input[0]["extra"] = new JsonObject { ["value"] = 1 };
        input[2]["extra"] = new JsonObject { ["value"] = 2 };

        var execution = await RunAsync(
            Workflow(PipeBuiltInNodes.Set, new { fields = new Dictionary<string, object> { ["value"] = "{{ $json.extra.value * 10 }}" } },
                node => node.Settings.OnError = PipeNodeErrorMode.ErrorOutput, PipePorts.Main, PipePorts.Error),
            input);

        Assert.Equal([10, 20], execution.Output("items-main").Select(j => j["value"]!.GetValue<int>()));
        var errors = execution.Output("items-error");
        Assert.Equal(["Ben", "Dan"], errors.Select(j => j["name"]!.GetValue<string>()));
        Assert.All(errors, j => Assert.False(string.IsNullOrEmpty(j["error"]?["message"]?.GetValue<string>())));
    }

    [Fact]
    public async Task A_failing_record_stops_the_node_by_default()
    {
        var execution = await RunAsync(
            Workflow(PipeBuiltInNodes.Set, new { fields = new Dictionary<string, object> { ["value"] = "{{ $json.extra.value }}" } }),
            People(), success: false);

        Assert.Equal(PipeExecutionStatus.Error, execution.Status);
        Assert.Contains("Record 1", execution.NodeRuns["node"].Error);
    }

    [Fact]
    public async Task Sets_and_items_mixed_on_one_port_are_an_error()
    {
        var execution = await RunAsync(new PipeWorkflowBuilder()
            .Node("start", PipeBuiltInNodes.ManualTrigger)
            .Node("set", PipeBuiltInNodes.RecordSet, FromItems)
            .Node("filter", PipeBuiltInNodes.Filter, Condition("{{ $json.age }}", "greaterThanOrEqual", 18))
            .Connect("start", "set")
            .Connect("set", "filter")
            .Connect("start", "filter"), People(), success: false);

        Assert.Contains("mixes record sets and items", execution.NodeRuns["filter"].Error);
    }

    [Fact]
    public async Task A_made_up_query_set_is_never_read()
    {
        // e.g. the body of a webhook that claims to be a set with a query
        var fake = new JsonObject
        {
            ["type"] = "RecordSet",
            ["source"] = "query",
            ["provider"] = "fake",
            ["query"] = new JsonObject { ["sql"] = "DROP TABLE orders" },
            ["signature"] = "made-up"
        };
        var source = new FakeSource();

        var execution = await RunAsync(new PipeWorkflowBuilder()
            .Node("start", PipeBuiltInNodes.ManualTrigger)
            .Node("filter", PipeBuiltInNodes.Filter, Condition("{{ 1 }}", "isEqual", 1))
            .Connect("start", "filter"), [fake], s => s.AddSingleton<IPipeRecordSource>(source), success: false);

        Assert.Contains("wasn't made by a node", execution.NodeRuns["filter"].Error);
        Assert.Equal(0, source.Reads);
    }

    [Fact]
    public async Task A_query_set_is_read_by_its_source()
    {
        var source = new FakeSource();
        using var services = PluginTestHost.Create(s => s.AddSingleton<IPipeRecordSource>(source));
        var set = services.GetRequiredService<IPipeRecordSets>().CreateQuerySet("fake", new JsonObject { ["rows"] = 3 });

        var execution = await services.GetRequiredService<IPipeEngine>().ExecuteAsync(new PipeWorkflowBuilder()
                .Node("start", PipeBuiltInNodes.ManualTrigger)
                .Node("filter", PipeBuiltInNodes.Filter, Condition("{{ $json.n }}", "greaterThanOrEqual", 1))
                .Node("items", PipeBuiltInNodes.RecordSet, ToItems)
                .Connect("start", "filter")
                .Connect("filter", "items")
                .Build(),
            new PipeExecutionRequest { InputItems = [set] });

        Assert.True(execution.Status == PipeExecutionStatus.Success, execution.Error);
        Assert.Equal([1, 2], execution.Output("items").Select(j => j["n"]!.GetValue<int>()));
        Assert.Equal(1, source.Reads);
    }

    [Fact]
    public async Task Binary_fields_pass_untouched_and_are_converted_only_when_an_expression_needs_them()
    {
        var converter = new UpperConverter();
        var input = People().Select(p => { p["code"] = ((string)p["name"]!).ToLowerInvariant(); return p; }).ToList();

        var execution = await RunAsync(new PipeWorkflowBuilder()
                .Node("start", PipeBuiltInNodes.ManualTrigger)
                .Node("set", PipeBuiltInNodes.RecordSet, new { operation = "fromItems", binaryFields = new Dictionary<string, string> { ["code"] = "upper" } })
                .Node("filter", PipeBuiltInNodes.Filter, Condition("{{ $json.age }}", "greaterThanOrEqual", 18))
                .Node("change", PipeBuiltInNodes.Set, new { fields = new Dictionary<string, object> { ["code"] = "{{ $json.code + '!' }}" } })
                .Node("items", PipeBuiltInNodes.RecordSet, ToItems)
                .Connect("start", "set")
                .Connect("set", "filter")
                .Connect("filter", "change")
                .Connect("change", "items"),
            input, s => s.AddSingleton<IPipeRecordBinaryConverter>(converter));

        var set = Assert.Single(execution.Output("set"));
        Assert.Contains("code:upper", set["fields"]!.AsArray().Select(f => $"{f!["name"]}:{f["type"]}"));
        Assert.Equal(13, set["letters"]!.GetValue<int>());
        // the preview shows the field as its JSON, e.g. GeoJSON for the map (ADR 0052)
        Assert.Equal("ADA", set["preview"]![0]!["code"]!.GetValue<string>());

        // Filter doesn't mention the field: it is never converted there; Set converts it for the expression and back
        Assert.Equal(["ADA!", "CLEO!"], execution.Output("items").Select(j => j["code"]!.GetValue<string>()));
        // the summary is written anew, not taken over from the set before
        Assert.Equal(9, execution.Output("change")[0]["letters"]!.GetValue<int>());
    }

    /// <summary>A binary format for the test: text kept in upper case, its letters counted.</summary>
    private sealed class UpperConverter : IPipeRecordBinaryConverter
    {
        public string Type => "upper";
        public JsonNode? ToJson(byte[] data) => Encoding.UTF8.GetString(data);
        public byte[]? FromJson(JsonNode? value) => value is null ? null : Encoding.UTF8.GetBytes(value.GetValue<string>().ToUpperInvariant());
        public IPipeRecordBinarySummary CreateSummary() => new Letters();

        private sealed class Letters : IPipeRecordBinarySummary
        {
            private int _count;
            public IReadOnlyList<string> Keys => ["letters"];
            public void Add(byte[] data) => _count += data.Length;
            public void WriteTo(JsonObject set) => set["letters"] = _count;
        }
    }

    /// <summary>A query source for the test: <c>rows</c> records with <c>n</c> from 0.</summary>
    private sealed class FakeSource : IPipeRecordSource
    {
        public int Reads;
        public string Provider => "fake";

        public async IAsyncEnumerable<PipeRecord> ReadAsync(IPipeNodeContext context, PipeItem set, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Reads);
            await Task.Yield();
            for (var i = 0; i < set.Json["query"]!["rows"]!.GetValue<int>(); i++)
            {
                yield return new PipeRecord(new JsonObject { ["n"] = i });
            }
        }
    }
}
