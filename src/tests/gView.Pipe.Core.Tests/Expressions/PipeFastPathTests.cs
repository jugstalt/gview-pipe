using gView.Pipe.Abstraction.Expressions;
using gView.Pipe.Core.Expressions;
using gView.Pipe.Core.Options;
using System.Text.Json.Nodes;

namespace gView.Pipe.Core.Tests.Expressions;

/// <summary>Plain references read without JavaScript and engines shared by a node run (ADR 0046).</summary>
public class PipeFastPathTests
{
    static private readonly JsonObject Item = JsonNode.Parse("""
        {
          "type": "Feature",
          "geometry": { "type": "LineString", "coordinates": [[16.37, 48.21], [16.38, 48.22]] },
          "properties": {
            "oid": 42,
            "branchOid": 7,
            "name": "Line 42",
            "ratio": 1.5,
            "padded": 1.50,
            "tiny": 1e-7,
            "huge": 12345678901234567890,
            "negativeZero": -0,
            "nothing": null,
            "flag": true,
            "with space": "yes",
            "0": "zero",
            "list": [1, "two", null, { "three": 3 }],
            "nested": { "deep": { "value": "x" }, "number": 2.50 }
          }
        }
        """)!.AsObject();

    static private PipeJavaScriptEngine Create(Action<PipeScriptOptions>? configure = null)
    {
        var options = new PipeCoreOptions();
        configure?.Invoke(options.Scripts);
        return new PipeJavaScriptEngine(Microsoft.Extensions.Options.Options.Create(options));
    }

    static private PipeExpressionScope Scope(JsonObject? json, IReadOnlyList<JsonObject>? input = null, int index = 3) => new()
    {
        Json = json,
        ItemIndex = index,
        Environment = "dev",
        Variables = new Dictionary<string, string> { ["SERVER"] = "db01", ["toJSON"] = "odd" },
        Input = input
    };

    static private string Outcome(PipeJavaScriptEngine engine, string template, PipeExpressionScope scope)
    {
        try
        {
            return engine.Evaluate(template, scope)?.ToJsonString() ?? "null";
        }
        catch (PipeExpressionException ex)
        {
            return "error: " + ex.Message;
        }
    }

    [Theory]
    [InlineData("{{ $json }}")]
    [InlineData("{{ $json.type }}")]
    [InlineData("{{ $json.geometry }}")]
    [InlineData("{{ $json.geometry.coordinates[1][0] }}")]
    [InlineData("{{ $json.properties.oid }}")]
    [InlineData("{{ $json.properties.name }}")]
    [InlineData("{{ $json.properties.ratio }}")]
    [InlineData("{{ $json.properties.padded }}")]
    [InlineData("{{ $json.properties.tiny }}")]
    [InlineData("{{ $json.properties.huge }}")]
    [InlineData("{{ $json.properties.negativeZero }}")]
    [InlineData("{{ $json.properties.nothing }}")]
    [InlineData("{{ $json.properties.nothing.more }}")]
    [InlineData("{{ $json.properties.flag }}")]
    [InlineData("{{ $json.properties[\"with space\"] }}")]
    [InlineData("{{ $json.properties['with space'] }}")]
    [InlineData("{{ $json.properties[0] }}")]
    [InlineData("{{ $json.properties.list }}")]
    [InlineData("{{ $json.properties.list[3].three }}")]
    [InlineData("{{ $json.properties.list[2] }}")]
    [InlineData("{{ $json.properties.list[9] }}")]
    [InlineData("{{ $json.properties.list[9].x }}")]
    [InlineData("{{ $json.properties.list.length }}")]
    [InlineData("{{ $json.properties.name.length }}")]
    [InlineData("{{ $json.properties.nested }}")]
    [InlineData("{{ $json.properties.missing }}")]
    [InlineData("{{ $json.properties.missing.deeper }}")]
    [InlineData("{{ $json.properties.toString }}")]
    [InlineData("{{ $json.properties.constructor }}")]
    [InlineData("{{ $json.missing.deeper }}")]
    [InlineData("{{ $itemIndex }}")]
    [InlineData("{{ $vars.SERVER }}")]
    [InlineData("{{ $vars.MISSING }}")]
    [InlineData("{{ $vars.toJSON }}")]
    [InlineData("{{ $vars['SERVER'] }}")]
    [InlineData("id-{{ $json.properties.oid }}/{{ $json.properties.name }}")]
    [InlineData("id-{{ $json.properties.nested }}")]
    [InlineData("{{ $json.properties.missing }}-{{ $json.properties.nothing }}")]
    [InlineData("{{ $json.properties.oid + 1 }}")]
    [InlineData("{{ $json.properties?.oid }}")]
    public void A_reference_gives_what_JavaScript_gives(string template)
    {
        var fast = Create();
        var javaScript = Create();
        javaScript.FastPaths = false;

        Assert.Equal(Outcome(javaScript, template, Scope(Item)), Outcome(fast, template, Scope(Item)));
        Assert.Equal(Outcome(javaScript, template, Scope(null)), Outcome(fast, template, Scope(null)));
    }

    [Theory]
    [InlineData("{{ $json.properties.oid }}", 0)]
    [InlineData("{{ $json.properties[\"with space\"] }}", 0)]
    [InlineData("{{ $json.geometry.coordinates[0] }}", 0)]
    [InlineData("{{ $json.properties.missing }}", 0)]
    [InlineData("{{ $itemIndex }}", 0)]
    [InlineData("{{ $vars.SERVER }}", 0)]
    [InlineData("a{{ $json.properties.oid }}b", 0)]
    [InlineData("{{ $json.properties.padded }}", 1)]
    [InlineData("{{ $json.properties.missing.deeper }}", 1)]
    [InlineData("{{ $json.properties.oid * 2 }}", 1)]
    public void Only_what_the_fast_path_cant_answer_goes_to_JavaScript(string template, int javaScriptEvaluations)
    {
        var engine = Create();
        var input = new List<JsonObject>();

        try
        {
            engine.Evaluate(template, Scope(Item, input));
        }
        catch (PipeExpressionException) { }

        Assert.Equal(javaScriptEvaluations, engine.JavaScriptEvaluations(input).Count);
    }

    [Fact]
    public void Scopes_of_one_node_run_share_an_engine_and_still_see_their_own_item()
    {
        var engine = Create();
        var input = Enumerable.Range(0, 50).Select(i => new JsonObject { ["n"] = i }).ToList();

        for (var i = 0; i < input.Count; i++)
        {
            var scope = Scope(input[i], input, i);
            Assert.Equal(i * 2, engine.Evaluate("{{ $json.n * 2 }}", scope)!.GetValue<int>());
            Assert.Equal($"{i}/50", engine.Evaluate("{{ $itemIndex + '/' + $input.all().length }}", scope)!.GetValue<string>());
        }

        var (count, first) = engine.JavaScriptEvaluations(input);
        Assert.Equal(100, count);
        Assert.Equal("$json.n * 2", first);
    }

    [Fact]
    public void A_script_changing_json_doesnt_reach_the_next_item()
    {
        var engine = Create();
        var input = new List<JsonObject> { new() { ["n"] = 1 }, new() { ["n"] = 2 } };

        var first = engine.Run("$json.n = 100; return $json;", Scope(input[0], input, 0));
        var second = engine.Run("return $json;", Scope(input[1], input, 1));

        Assert.Equal(100, first!["n"]!.GetValue<int>());
        Assert.Equal(2, second!["n"]!.GetValue<int>());
        Assert.Equal(1, input[0]["n"]!.GetValue<int>());
    }

    [Fact]
    public void Limits_count_per_evaluation_in_a_shared_engine()
    {
        var engine = Create(o => o.ExpressionMaxStatements = 1_000);
        var input = new List<JsonObject>();

        // 600 statements each: together far above the limit, each one below it
        for (var i = 0; i < 5; i++)
        {
            var result = engine.Evaluate("{{ (function () { var s = 0; for (var k = 0; k < 200; k++) { s += k; } return s; })() }}", Scope(Item, input, i));
            Assert.Equal(19900, result!.GetValue<int>());
        }

        Assert.Throws<PipeExpressionException>(() =>
            engine.Evaluate("{{ (function () { var s = 0; for (var k = 0; k < 2000; k++) { s += k; } return s; })() }}", Scope(Item, input)));
        Assert.Equal(7, engine.Evaluate("{{ $json.properties.branchOid * 1 }}", Scope(Item, input))!.GetValue<int>());
    }

    [Fact]
    public void Scripts_have_their_own_memory_limit()
    {
        var engine = Create(o =>
        {
            o.MemoryLimitBytes = 2 * 1024 * 1024;
            o.CodeMemoryLimitBytes = 0;
        });
        const string allocate = "var a = []; for (var i = 0; i < 200000; i++) { a.push({ i: i }); }";

        Assert.Throws<PipeExpressionException>(() => engine.Evaluate($"{{{{ (function () {{ {allocate} return a.length; }})() }}}}", Scope(Item)));
        Assert.Equal(200000, engine.Run($"{allocate} return a.length;", Scope(Item))!.GetValue<int>());
    }
}
