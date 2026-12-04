using gView.Pipe.Abstraction.Data;
using gView.Pipe.Razor.Editor;
using MudBlazor.Services;
using System.Text.Json.Nodes;

namespace gView.Pipe.Razor.Tests.Editor;

public class PipeRecordSetViewTests : BunitContext
{
    public PipeRecordSetViewTests()
    {
        Services.AddMudServices();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    static private PipeItem Set(JsonObject? extra = null)
    {
        var json = new JsonObject
        {
            ["type"] = "RecordSet",
            ["source"] = "file",
            ["count"] = 1250000,
            ["fields"] = new JsonArray(
                new JsonObject { ["name"] = "id", ["type"] = "integer" },
                new JsonObject { ["name"] = "properties.landuse", ["type"] = "string" }),
            ["preview"] = new JsonArray(
                new JsonObject { ["id"] = 1, ["properties"] = new JsonObject { ["landuse"] = "forest" } },
                new JsonObject { ["id"] = 2, ["properties"] = new JsonObject { ["landuse"] = "meadow" } })
        };
        foreach (var (key, value) in extra ?? [])
        {
            json[key] = value?.DeepClone();
        }
        return new PipeItem(json);
    }

    [Fact]
    public void The_preview_is_a_table_with_a_column_per_field()
    {
        var view = Render<PipeRecordSetView>(ps => ps.Add(p => p.Item, Set()));

        Assert.Contains($"{1250000:N0} records", view.Find(".gview-pipe-record-set-head").TextContent);
        Assert.Equal(["#", "id", "properties.landuse"], view.FindAll("th").Select(th => th.TextContent));
        Assert.Equal(["0", "1", "forest", "1", "2", "meadow"], view.FindAll("td").Select(td => td.TextContent));
        Assert.Contains($"The first 2 of {1250000:N0} records", view.Markup);
    }

    [Fact]
    public void A_set_read_on_demand_says_so()
    {
        var set = new PipeItem(new JsonObject { ["type"] = "RecordSet", ["source"] = "query", ["provider"] = "sql" });

        var view = Render<PipeRecordSetView>(ps => ps.Add(p => p.Item, set));

        Assert.Contains("read on demand · sql", view.Find(".gview-pipe-record-set-head").TextContent);
        Assert.Empty(view.FindAll("table"));
    }

    [Fact]
    public void Items_view_shows_sets_as_their_records()
    {
        var view = Render<PipeItemsView>(ps => ps.Add(p => p.Items, new Dictionary<string, List<PipeItem>> { ["main"] = [Set()] }));

        Assert.Single(view.FindAll(".gview-pipe-record-set"));
        Assert.Contains("forest", view.Markup);
    }
}
