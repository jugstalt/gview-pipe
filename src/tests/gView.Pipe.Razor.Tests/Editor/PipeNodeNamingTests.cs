using gView.Pipe.Abstraction.Workflows;
using gView.Pipe.Razor.Editor;
using System.Text.Json.Nodes;

namespace gView.Pipe.Razor.Tests.Editor;

public class PipeNodeNamingTests
{
    [Fact]
    public void Rename_follows_references_in_expressions_and_code()
    {
        var parameters = new JsonObject
        {
            ["text"] = "Hello {{ $node[\"Feature Class\"].json.name }}",
            ["code"] = "return $node['Feature Class'].all.length;",
            ["list"] = new JsonArray("{{ $node[\"Feature Class\"].json.id }}", "{{ $node[\"Feature Class 2\"].json.id }}"),
            ["n"] = 1
        };

        var changed = PipeNodeReferences.Rename(parameters, "Feature Class", "lines (Truncate)");

        Assert.True(changed);
        Assert.Equal("Hello {{ $node[\"lines (Truncate)\"].json.name }}", parameters["text"]!.GetValue<string>());
        Assert.Equal("return $node['lines (Truncate)'].all.length;", parameters["code"]!.GetValue<string>());
        Assert.Equal("{{ $node[\"lines (Truncate)\"].json.id }}", parameters["list"]![0]!.GetValue<string>());
        // another node whose name only starts the same stays
        Assert.Equal("{{ $node[\"Feature Class 2\"].json.id }}", parameters["list"]![1]!.GetValue<string>());
    }

    [Fact]
    public void Rename_without_references_changes_nothing()
        => Assert.False(PipeNodeReferences.Rename(new JsonObject { ["a"] = "$json.x" }, "Old", "New"));

    [Theory]
    [InlineData("Feature Class", 1)]
    [InlineData("BEN_DISOLVED (Truncate)", 2)]
    [InlineData("BEN_DISOLVED (Create if not exists)", 3)]
    [InlineData("A very long node name that goes on and on and on and on", 3)]
    [InlineData("AVeryLongNameWithoutAnyBlanksAtAll", 2)]
    public void Title_lines_are_estimated_up_to_three(string name, int lines)
    {
        var model = new PipeNodeModel(new PipeWorkflowNode { Id = "n", Name = name }, null);

        Assert.Equal(lines, model.TitleLines);
        Assert.Equal(PipeNodeModel.HeaderHeight + (lines - 1) * PipeNodeModel.TitleLineHeight, model.PortsTop);
    }
}
