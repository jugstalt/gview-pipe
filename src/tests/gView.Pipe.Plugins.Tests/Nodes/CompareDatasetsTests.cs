using gView.Pipe.Abstraction.Data;
using gView.Pipe.Abstraction.Execution;
using gView.Pipe.Abstraction.Nodes;
using gView.Pipe.Abstraction.Serialization;
using gView.Pipe.Abstraction.Workflows;
using gView.Pipe.Core.Workflows;
using gView.Pipe.Plugins.Nodes.Transform;
using Microsoft.Extensions.DependencyInjection;
using System.Text;
using System.Text.Json.Nodes;

namespace gView.Pipe.Plugins.Tests.Nodes;

/// <summary>Compare Datasets (ADR 0050) on items and on record sets.</summary>
public sealed class CompareDatasetsTests
{
    static private readonly string[] AllPorts =
    [
        CompareDatasetsNode.AddedPort, CompareDatasetsNode.ChangedPort, CompareDatasetsNode.DeletedPort,
        CompareDatasetsNode.UnchangedPort, PipePorts.Error
    ];

    static private JsonObject Row(int no, string city) => new() { ["no"] = no, ["city"] = city };

    static private JsonObject Line(string lineId, string status, double y, int id = 1) => new()
    {
        ["type"] = "Feature",
        ["id"] = id,
        ["properties"] = new JsonObject { ["line_id"] = lineId, ["status"] = status },
        ["geometry"] = new JsonObject
        {
            ["type"] = "LineString",
            ["coordinates"] = new JsonArray(new JsonArray(0, y), new JsonArray(100, y))
        }
    };

    /// <summary>
    /// Old and New come from two branches of the start items (<c>side</c> old/new), each turned into a record set
    /// when <paramref name="oldAsSet"/> / <paramref name="newAsSet"/>; every output goes through To items.
    /// </summary>
    static private async Task<PipeExecution> RunAsync(IEnumerable<JsonObject> oldRecords, IEnumerable<JsonObject> newRecords, object parameters,
        bool oldAsSet = false, bool newAsSet = false, PipeNodeErrorMode onError = PipeNodeErrorMode.Stop, bool success = true,
        Dictionary<string, string>? binaryFields = null)
    {
        var input = oldRecords.Select(r => { r["side"] = "old"; return r; })
            .Concat(newRecords.Select(r => { r["side"] = "new"; return r; }))
            .ToList();

        var builder = new PipeWorkflowBuilder()
            .Node("start", PipeBuiltInNodes.ManualTrigger)
            .Node("old", PipeBuiltInNodes.Filter, new { value1 = "{{ $json.side }}", operation = "isEqual", value2 = "old" })
            .Node("new", PipeBuiltInNodes.Filter, new { value1 = "{{ $json.side }}", operation = "isEqual", value2 = "new" })
            .Node("compare", PipeBuiltInNodes.CompareDatasets, IgnoringSide(parameters), n => n.Settings.OnError = onError)
            .Connect("start", "old")
            .Connect("start", "new");

        foreach (var (side, asSet) in new[] { ("old", oldAsSet), ("new", newAsSet) })
        {
            if (asSet)
            {
                builder.Node(side + "-set", PipeBuiltInNodes.RecordSet, new { operation = "fromItems", binaryFields = binaryFields ?? new() })
                    .Connect(side, side + "-set")
                    .Connect(side + "-set", "compare", targetPort: side);
            }
            else
            {
                builder.Connect(side, "compare", targetPort: side);
            }
        }
        foreach (var port in AllPorts)
        {
            builder.Node("items-" + port, PipeBuiltInNodes.RecordSet, new { operation = "toItems" })
                .Connect("compare", "items-" + port, sourcePort: port);
        }

        using var services = PluginTestHost.Create(s => s.AddSingleton<IPipeRecordBinaryConverter>(new GeoJsonTextConverter()));
        var execution = await services.GetRequiredService<IPipeEngine>().ExecuteAsync(builder.Build(),
            new PipeExecutionRequest { InputItems = input.Select(j => new PipeItem(j)).ToList() });
        if (success)
        {
            Assert.True(execution.Status == PipeExecutionStatus.Success, execution.Error);
        }
        return execution;
    }

    /// <summary>The parameters with <c>side</c>, which only splits the start items, among the ignored fields.</summary>
    static private JsonObject IgnoringSide(object parameters)
    {
        var json = PipeJson.ToJsonObject(parameters);
        if (json["ignoreFields"] is not JsonArray ignore)
        {
            json["ignoreFields"] = ignore = new JsonArray();
        }
        ignore.Add("side");
        return json;
    }

    /// <summary>The items of a port: straight from the node with items, through To items with sets.</summary>
    static private List<JsonObject> Port(PipeExecution execution, string port, bool sets)
        => sets ? execution.Output("items-" + port) : execution.Output("compare", port);

    static private IEnumerable<int> Numbers(IEnumerable<JsonObject> items) => items.Select(i => i["no"]!.GetValue<int>());

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Sorts_the_records_into_added_changed_deleted_and_unchanged(bool oldAsSet, bool newAsSet)
    {
        var execution = await RunAsync(
            [Row(1, "Graz"), Row(2, "Linz"), Row(3, "Wien")],
            [Row(1, "Graz"), Row(2, "Salzburg"), Row(4, "Wels")],
            new { keyFields = new[] { "no" }, outputUnchanged = true },
            oldAsSet, newAsSet);

        var sets = oldAsSet || newAsSet;
        Assert.Equal([4], Numbers(Port(execution, CompareDatasetsNode.AddedPort, sets)));
        Assert.Equal(["Salzburg"], Port(execution, CompareDatasetsNode.ChangedPort, sets).Select(i => i["city"]!.GetValue<string>()));
        Assert.Equal(["Wien"], Port(execution, CompareDatasetsNode.DeletedPort, sets).Select(i => i["city"]!.GetValue<string>()));
        Assert.Equal([1], Numbers(Port(execution, CompareDatasetsNode.UnchangedPort, sets)));
        if (sets)
        {
            Assert.Equal("RecordSet", execution.Output("compare", CompareDatasetsNode.AddedPort)[0]["type"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task Unchanged_is_left_out_unless_asked_for()
    {
        var execution = await RunAsync([Row(1, "Graz")], [Row(1, "Graz")], new { keyFields = new[] { "no" } });

        Assert.Empty(execution.Output("compare", CompareDatasetsNode.UnchangedPort));
        Assert.Contains("1 unchanged", string.Join("\n", execution.NodeRuns["compare"].Logs.Select(l => l.Message)));
    }

    [Fact]
    public async Task Without_old_records_everything_is_added()
    {
        var execution = await RunAsync([], [Row(1, "Graz"), Row(2, "Linz")], new { keyFields = new[] { "no" } });

        Assert.Equal([1, 2], Numbers(execution.Output("compare", CompareDatasetsNode.AddedPort)));
    }

    [Fact]
    public async Task Numbers_compare_by_value_and_missing_equals_null_but_text_is_exact()
    {
        var execution = await RunAsync(
            [new JsonObject { ["no"] = 1, ["amount"] = 1 }, new JsonObject { ["no"] = 2, ["note"] = null }, new JsonObject { ["no"] = 3, ["name"] = "Anna" }],
            [new JsonObject { ["no"] = 1, ["amount"] = 1.0 }, new JsonObject { ["no"] = 2 }, new JsonObject { ["no"] = 3, ["name"] = "anna" }],
            new { keyFields = new[] { "no" }, compare = "theseFields", fields = new[] { "amount", "note", "name" }, outputUnchanged = true });

        Assert.Equal([1, 2], Numbers(execution.Output("compare", CompareDatasetsNode.UnchangedPort)));
        Assert.Equal([3], Numbers(execution.Output("compare", CompareDatasetsNode.ChangedPort)));
    }

    [Fact]
    public async Task All_fields_compares_only_the_fields_both_inputs_have_except_ignored_ones()
    {
        var execution = await RunAsync(
            [new JsonObject { ["no"] = 1, ["city"] = "Graz", ["updated_at"] = "2026-01-01", ["internal"] = "x" }],
            [new JsonObject { ["no"] = 1, ["city"] = "Graz", ["updated_at"] = "2026-12-04" }],
            new { keyFields = new[] { "no" }, ignoreFields = new[] { "updated_at" }, outputUnchanged = true });

        Assert.Equal([1], Numbers(execution.Output("compare", CompareDatasetsNode.UnchangedPort)));
    }

    [Fact]
    public async Task Keys_match_across_number_and_text()
    {
        var execution = await RunAsync([new JsonObject { ["no"] = 7, ["city"] = "Graz" }], [new JsonObject { ["no"] = "7", ["city"] = "Graz" }],
            new { keyFields = new[] { "no" }, outputUnchanged = true });

        Assert.Single(execution.Output("compare", CompareDatasetsNode.UnchangedPort));
        Assert.Empty(execution.Output("compare", CompareDatasetsNode.AddedPort));
    }

    [Fact]
    public async Task Geometries_are_compared_to_the_precision_and_object_ids_are_ignored()
    {
        var execution = await RunAsync(
            [Line("L1", "active", 0, id: 10), Line("L2", "active", 10, id: 11)],
            [Line("L1", "active", 0.0004, id: 501), Line("L2", "active", 10.002, id: 502)],
            new { keyFields = new[] { "line_id" }, precision = 0.001, outputUnchanged = true, changedFieldsProperty = "changed_fields" });

        var unchanged = Assert.Single(execution.Output("compare", CompareDatasetsNode.UnchangedPort));
        Assert.Equal("L1", unchanged["properties"]!["line_id"]!.GetValue<string>());
        var changed = Assert.Single(execution.Output("compare", CompareDatasetsNode.ChangedPort));
        Assert.Equal("geometry", changed["properties"]!["changed_fields"]!.GetValue<string>());
    }

    [Fact]
    public async Task Compare_geometry_off_looks_at_the_attributes_only()
    {
        var execution = await RunAsync([Line("L1", "active", 0)], [Line("L1", "active", 50)],
            new { keyFields = new[] { "line_id" }, compareGeometry = false, outputUnchanged = true });

        Assert.Single(execution.Output("compare", CompareDatasetsNode.UnchangedPort));
    }

    [Fact]
    public async Task Binary_geometries_of_record_sets_are_compared_through_their_converter()
    {
        var binary = new Dictionary<string, string> { ["geometry"] = GeoJsonTextConverter.TypeName };
        var execution = await RunAsync(
            [Line("L1", "active", 0), Line("L2", "active", 10)],
            [Line("L1", "active", 0.0001), Line("L2", "planned", 20)],
            new { keyFields = new[] { "line_id" }, outputUnchanged = true, changedFieldsProperty = "changed_fields" },
            oldAsSet: true, newAsSet: true, binaryFields: binary);

        Assert.Equal(["L1"], execution.Output("items-" + CompareDatasetsNode.UnchangedPort).Select(i => i["properties"]!["line_id"]!.GetValue<string>()));
        var changed = Assert.Single(execution.Output("items-" + CompareDatasetsNode.ChangedPort));
        Assert.Equal("status,geometry", changed["properties"]!["changed_fields"]!.GetValue<string>());
        Assert.Equal(20, changed["geometry"]!["coordinates"]![0]![1]!.GetValue<double>());
    }

    [Fact]
    public async Task Duplicate_and_empty_keys_go_to_the_error_output_and_are_neither_updated_nor_deleted()
    {
        var execution = await RunAsync(
            [Row(1, "Graz"), Row(1, "Graz 2"), Row(2, "Linz"), Row(3, "Wien")],
            [Row(1, "Graz"), Row(2, "Linz"), Row(2, "Linz 2"), new JsonObject { ["city"] = "Nowhere" }],
            new { keyFields = new[] { "no" } },
            oldAsSet: true, newAsSet: true, onError: PipeNodeErrorMode.ErrorOutput);

        var errors = execution.Output("items-" + PipePorts.Error);
        Assert.Equal(5, errors.Count);
        Assert.Contains(errors, e => e["error"]!["message"]!.GetValue<string>().Contains("occurs more than once on Old"));
        Assert.Contains(errors, e => e["error"]!["message"]!.GetValue<string>().Contains("occurs more than once on New"));
        Assert.Contains(errors, e => e["error"]!["message"]!.GetValue<string>().Contains("no value in the key field"));
        Assert.Equal(["Wien"], execution.Output("items-" + CompareDatasetsNode.DeletedPort).Select(i => i["city"]!.GetValue<string>()));
        Assert.Empty(execution.Output("items-" + CompareDatasetsNode.ChangedPort));
        Assert.Empty(execution.Output("items-" + CompareDatasetsNode.AddedPort));
    }

    [Fact]
    public async Task A_duplicate_key_stops_the_node_by_default()
    {
        var execution = await RunAsync([Row(1, "Graz"), Row(1, "Linz")], [Row(1, "Graz")], new { keyFields = new[] { "no" } }, success: false);

        Assert.Equal(PipeExecutionStatus.Error, execution.Status);
        Assert.Contains("occurs more than once on Old", execution.Error);
    }

    [Fact]
    public async Task Different_srs_of_the_sets_fail()
    {
        var execution = await RunAsync([new JsonObject { ["no"] = 1, ["srs"] = 31256 }], [new JsonObject { ["no"] = 1, ["srs"] = 4326 }],
            new { keyFields = new[] { "no" } }, success: false);
        Assert.Equal(PipeExecutionStatus.Error, execution.Status);
        Assert.Contains("srs", execution.Error);
    }

    [Fact]
    public async Task Without_key_fields_the_node_fails()
    {
        var execution = await RunAsync([Row(1, "Graz")], [Row(1, "Graz")], new { }, success: false);

        Assert.Contains("key field", execution.Error);
    }

    [Fact]
    public void Unchanged_port_shows_only_when_asked_for()
    {
        var node = new CompareDatasetsNode(null!, []);

        Assert.Equal(["added", "changed", "deleted"], node.GetOutputs(new JsonObject()).Select(p => p.Name));
        Assert.Equal(["added", "changed", "deleted", "unchanged"], node.GetOutputs(new JsonObject { ["outputUnchanged"] = true }).Select(p => p.Name));
        Assert.Equal(["old", "new"], node.GetInputs(new JsonObject()).Select(p => p.Name));
    }

    /// <summary>A binary format for the test: GeoJSON as UTF-8 text, as a stand-in for WKB.</summary>
    private sealed class GeoJsonTextConverter : IPipeRecordBinaryConverter
    {
        public const string TypeName = "geojsontext";
        public string Type => TypeName;
        public JsonNode? ToJson(byte[] data) => JsonNode.Parse(Encoding.UTF8.GetString(data));
        public byte[]? FromJson(JsonNode? value) => value is null ? null : Encoding.UTF8.GetBytes(value.ToJsonString());
    }
}
