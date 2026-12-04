using gView.Pipe.Abstraction.Data;
using gView.Pipe.Razor.Components;
using gView.Pipe.Razor.Editor;
using MudBlazor.Services;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json.Nodes;

namespace gView.Pipe.Razor.Tests.Editor;

/// <summary>The Map view of the item tabs (ADR 0051): what is drawn, what is explained, and the link to the table.</summary>
public class PipeItemsMapTests : BunitContext
{
    public PipeItemsMapTests()
    {
        Services.AddMudServices();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    static private PipeItem Feature(string geometry, object? srs = null, string properties = "{}")
    {
        var json = new JsonObject
        {
            ["type"] = "Feature",
            ["geometry"] = JsonNode.Parse(geometry),
            ["properties"] = JsonNode.Parse(properties)
        };
        if (srs is not null)
        {
            json["srs"] = JsonValue.Create(srs);
        }
        return new PipeItem(json);
    }

    static private PipeItem Point(double x, double y, object? srs = null)
        => Feature(string.Create(System.Globalization.CultureInfo.InvariantCulture, $$"""{ "type": "Point", "coordinates": [ {{x}}, {{y}} ] }"""), srs);

    static private Dictionary<string, List<PipeItem>> Ports(params (string Port, PipeItem[] Items)[] ports)
        => ports.ToDictionary(p => p.Port, p => p.Items.ToList());

    [Fact]
    public void Features_in_4326_or_lon_lat_without_srs_are_drawn_others_counted_by_srs()
    {
        var result = PipeMapFeatures.Collect(Ports(("main",
        [
            Point(16.37, 48.21, 4326),
            Point(15.39, 47.07, "EPSG:4326"),
            Point(14.29, 48.31),
            Point(2500, 340000, 31256),
            Point(2600, 340100, 31256),
            Point(500000, 5400000)
        ])), 5000);

        var layer = Assert.Single(result.Layers);
        Assert.Equal("main", layer.Port);
        Assert.Equal(3, layer.Count);
        Assert.Equal([0, 1, 2], layer.Features["features"]!.AsArray().Select(f => f!["properties"]!["i"]!.GetValue<int>()));
        Assert.Equal(2, result.OtherSrs[31256]);
        Assert.Equal(1, result.UnknownSrs);
    }

    [Fact]
    public void A_feature_collection_and_a_geometry_field_count_as_geometries()
    {
        var collection = new PipeItem(JsonNode.Parse("""
            { "type": "FeatureCollection", "features": [
              { "type": "Feature", "geometry": { "type": "Point", "coordinates": [ 16, 48 ] }, "properties": {} },
              { "type": "Feature", "geometry": { "type": "LineString", "coordinates": [ [ 16, 48 ], [ 17, 48 ] ] }, "properties": {} } ] }
            """)!.AsObject());
        var row = new PipeItem(JsonNode.Parse("""{ "name": "a", "geometry": { "type": "Point", "coordinates": [ 16, 48 ] } }""")!.AsObject());
        var plain = new PipeItem(JsonNode.Parse("""{ "lat": 48, "lon": 16 }""")!.AsObject());

        Assert.True(PipeMapFeatures.HasGeometry(collection));
        Assert.True(PipeMapFeatures.HasGeometry(row));
        Assert.False(PipeMapFeatures.HasGeometry(plain));

        var result = PipeMapFeatures.Collect(Ports(("main", [collection, row, plain])), 5000);
        Assert.Equal([0, 0, 1], Assert.Single(result.Layers).Features["features"]!.AsArray().Select(f => f!["properties"]!["i"]!.GetValue<int>()));
    }

    [Fact]
    public void One_layer_per_port_and_no_more_than_the_limit()
    {
        var result = PipeMapFeatures.Collect(Ports(
            ("valid", [Point(16, 48), Point(16.1, 48)]),
            ("invalid", [Point(16.2, 48), Point(16.3, 48)])), 3);

        Assert.Equal(["valid", "invalid"], result.Layers.Select(l => l.Port));
        Assert.Equal(3, result.Drawn);
        Assert.Equal(1, result.OverLimit);
    }

    [Fact]
    public void A_record_set_is_drawn_as_the_frame_of_its_bbox()
    {
        var set = new PipeItem(new JsonObject { ["type"] = "RecordSet", ["source"] = "file", ["count"] = 3, ["srs"] = 4326, ["bbox"] = new JsonArray(16, 48, 17, 49) });
        var projected = new PipeItem(new JsonObject { ["type"] = "RecordSet", ["source"] = "file", ["count"] = 3, ["srs"] = 31256, ["bbox"] = new JsonArray(0, 0, 10, 10) });

        var result = PipeMapFeatures.Collect(Ports(("main", [set, projected])), 5000);

        Assert.Equal([16d, 48, 17, 49], Assert.Single(Assert.Single(result.Layers).Boxes));
        Assert.Equal(2, result.Sets);
        Assert.Equal(1, result.OtherSrs[31256]);
    }

    [Fact]
    public void The_map_button_shows_only_with_geometries()
    {
        var plain = Render<PipeItemsView>(ps => ps.Add(p => p.Items, Ports(("main", [new PipeItem(new JsonObject { ["a"] = 1 })]))));
        Assert.Empty(plain.FindAll(".gview-pipe-items-map-mode"));

        var features = Render<PipeItemsView>(ps => ps.Add(p => p.Items, Ports(("main", [Point(16, 48)]))));
        Assert.Single(features.FindAll(".gview-pipe-items-map-mode"));
    }

    [Fact]
    public void The_map_view_shows_map_table_and_why_features_are_missing()
    {
        var view = Render<PipeItemsView>(ps => ps.Add(p => p.Items, Ports(("main", [Point(16, 48), Point(2500, 340000, 31256)]))));

        view.Find(".gview-pipe-items-map-mode").Click();

        Assert.Single(view.FindAll(".gview-pipe-map"));
        Assert.Single(view.FindAll(".gview-pipe-items-table"));
        Assert.Contains("1 feature in EPSG:31256 can't be drawn; add Geometry (Reproject, 4326)", view.Markup);
    }

    [Fact]
    public void Nothing_drawable_gives_no_map_but_the_reason()
    {
        var view = Render<PipeItemsView>(ps => ps.Add(p => p.Items, Ports(("main", [Point(2500, 340000, 31256)]))));

        view.Find(".gview-pipe-items-map-mode").Click();

        Assert.Empty(view.FindAll(".gview-pipe-map"));
        Assert.Contains("EPSG:31256", view.Markup);
    }

    [Fact]
    public async Task A_clicked_feature_selects_its_row_in_its_tab()
    {
        var view = Render<PipeItemsView>(ps => ps.Add(p => p.Items, Ports(
            ("valid", [Point(16, 48)]),
            ("invalid", [Point(16.2, 48), Point(16.3, 48)]))));
        view.Find(".gview-pipe-items-map-mode").Click();

        await view.InvokeAsync(() => view.FindComponent<PipeItemsMap>().Instance.OnFeatureClick("invalid", 1));

        var selected = view.Find("tr.gview-pipe-row-selected");
        Assert.Equal("1", selected.QuerySelector("td")!.TextContent);
        Assert.Contains("16.3", selected.TextContent);
    }

    /// <summary>
    /// A projection for the tests (ADR 0052): coordinates divided by 100 000; EPSG:9999 fails for the x 1 500 000,
    /// other codes are unknown. Counts its calls.
    /// </summary>
    private sealed class FakePreview : IPipeGeometryPreview
    {
        public List<(int Srs, int Count)> Calls { get; } = new();

        public bool CanProject(int srs) => srs is 31256 or 9999;

        public IReadOnlyList<JsonObject?> ToWgs84(IReadOnlyList<JsonObject> geometries, int srs)
        {
            Calls.Add((srs, geometries.Count));
            return geometries.Select(g =>
            {
                var coordinates = Scale(g["coordinates"]!.AsArray());
                if (srs == 9999 && g.ToJsonString().Contains("1500000"))
                {
                    return null;
                }
                return new JsonObject { ["type"] = g["type"]!.GetValue<string>(), ["coordinates"] = coordinates };
            }).ToList();
        }

        static private JsonArray Scale(JsonArray coordinates)
            => coordinates.Count >= 2 && coordinates[0] is JsonValue
                // by the text: a value made from an int is no double for GetValue
                ? new JsonArray(coordinates.Select(c => (JsonNode?)JsonValue.Create(
                    double.Parse(c!.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture) / 100000)).ToArray())
                : new JsonArray(coordinates.Select(c => (JsonNode?)Scale(c!.AsArray())).ToArray());
    }

    [Fact]
    public void Other_srs_are_projected_in_one_call_per_srs_and_failures_counted()
    {
        var preview = new FakePreview();
        var result = PipeMapFeatures.Collect(Ports(("main",
        [
            Point(16, 48, 4326),
            Point(1600000, 4800000, 31256),
            Point(1610000, 4810000, 31256),
            Point(1500000, 4700000, 9999),
            Point(100, 200, 9999),
            Point(1, 2, 2056)
        ])), 5000, preview);

        Assert.Equal([(31256, 2), (9999, 2)], preview.Calls);
        var features = Assert.Single(result.Layers).Features["features"]!.AsArray();
        Assert.Equal([0, 1, 2, 4], features.Select(f => f!["properties"]!["i"]!.GetValue<int>()));
        Assert.Equal(16.1, features[2]!["geometry"]!["coordinates"]![0]!.GetValue<double>(), 6);
        Assert.Equal(2, result.Projected[31256]);
        Assert.Equal(1, result.Projected[9999]);
        Assert.Equal(1, result.Failed[9999]);
        Assert.Equal(1, result.OtherSrs[2056]);
    }

    [Fact]
    public void The_limit_counts_before_projection()
    {
        var preview = new FakePreview();
        var result = PipeMapFeatures.Collect(Ports(("main",
            [Point(1600000, 4800000, 31256), Point(1610000, 4810000, 31256), Point(1620000, 4820000, 31256)])), 2, preview);

        Assert.Equal([(31256, 2)], preview.Calls);
        Assert.Equal(2, result.Drawn);
        Assert.Equal(1, result.OverLimit);
    }

    [Fact]
    public void A_record_set_in_another_srs_is_projected_frame_and_preview_records()
    {
        var set = new PipeItem(new JsonObject
        {
            ["type"] = "RecordSet", ["source"] = "file", ["count"] = 30, ["srs"] = 31256,
            ["bbox"] = new JsonArray(1600000, 4800000, 1700000, 4900000),
            ["preview"] = new JsonArray(
                new JsonObject { ["name"] = "a", ["shape"] = new JsonObject { ["type"] = "Point", ["coordinates"] = new JsonArray(1650000, 4850000) } },
                new JsonObject { ["name"] = "b", ["shape"] = "wkb, 21 bytes" })
        });

        var result = PipeMapFeatures.Collect(Ports(("main", [set])), 5000, new FakePreview());

        var layer = Assert.Single(result.Layers);
        var box = Assert.Single(layer.Boxes);
        Assert.Equal([16d, 48, 17, 49], box.Select(v => Math.Round(v, 6)));
        Assert.Equal(16.5, layer.Features["features"]![0]!["geometry"]!["coordinates"]![0]!.GetValue<double>(), 6);
        Assert.Equal(1, layer.Count);
        Assert.Empty(result.OtherSrs);
    }

    [Fact]
    public void A_record_set_in_4326_draws_its_preview_records()
    {
        var set = new PipeItem(new JsonObject
        {
            ["type"] = "RecordSet", ["source"] = "file", ["count"] = 30, ["srs"] = 4326, ["bbox"] = new JsonArray(16, 48, 17, 49),
            ["preview"] = new JsonArray(new JsonObject { ["geometry"] = new JsonObject { ["type"] = "Point", ["coordinates"] = new JsonArray(16.5, 48.5) } })
        });

        var result = PipeMapFeatures.Collect(Ports(("main", [set])), 5000);

        Assert.Equal(1, Assert.Single(result.Layers).Count);
    }

    [Fact]
    public void With_a_projection_the_map_says_what_it_projected()
    {
        Services.AddSingleton<IPipeGeometryPreview>(new FakePreview());

        var view = Render<PipeItemsView>(ps => ps.Add(p => p.Items, Ports(("main", [Point(1600000, 4800000, 31256)]))));
        view.Find(".gview-pipe-items-map-mode").Click();

        view.WaitForAssertion(() =>
        {
            Assert.Single(view.FindAll(".gview-pipe-map"));
            Assert.Contains("1 feature in EPSG:31256 is projected to EPSG:4326 for the map.", view.Markup);
        });
    }

    [Fact]
    public void The_limit_comes_from_the_options()
    {
        Services.AddSingleton(new PipeMapOptions { MaxFeatures = 1 });

        var view = Render<PipeItemsView>(ps => ps.Add(p => p.Items, Ports(("main", [Point(16, 48), Point(16.1, 48)]))));
        view.Find(".gview-pipe-items-map-mode").Click();

        Assert.Contains("The map shows the first 1 features; 1 more aren't drawn", view.Markup);
    }
}
