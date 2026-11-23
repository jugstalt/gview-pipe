using gView.Pipe.Razor.Forms;
using System.Text.Json.Nodes;

namespace gView.Pipe.Razor.Tests.Forms;

public class PipeJsonTextTests
{
    [Fact]
    public void Long_arrays_are_cut_for_display_and_the_original_stays()
    {
        var coordinates = new JsonArray(Enumerable.Range(0, 100).Select(i => (JsonNode?)new JsonArray(i, i)).ToArray());
        var item = new JsonObject { ["geometry"] = new JsonObject { ["type"] = "LineString", ["coordinates"] = coordinates } };

        var shown = PipeJsonText.Shorten(item, out var shortened, maxArray: 3)!;

        Assert.True(shortened);
        var shownCoordinates = shown["geometry"]!["coordinates"]!.AsArray();
        Assert.Equal(4, shownCoordinates.Count);
        Assert.Equal("[2,2]", shownCoordinates[2]!.ToJsonString());
        Assert.Equal("… 97 more entries", shownCoordinates[3]!.GetValue<string>());
        Assert.Equal(100, item["geometry"]!["coordinates"]!.AsArray().Count);
    }

    [Fact]
    public void Long_texts_are_cut_and_small_values_stay()
    {
        var item = new JsonObject { ["text"] = new string('a', 30), ["n"] = 1, ["list"] = new JsonArray(1, 2) };

        var shown = PipeJsonText.Shorten(item, out var shortened, maxArray: 5, maxText: 10)!;

        Assert.True(shortened);
        Assert.Equal("aaaaaaaaaa… (20 more characters)", shown["text"]!.GetValue<string>());
        Assert.Equal("[1,2]", shown["list"]!.ToJsonString());

        PipeJsonText.Shorten(new JsonObject { ["n"] = 1 }, out var unchanged);
        Assert.False(unchanged);
    }
}
