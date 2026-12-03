using System.Text.Json.Nodes;

namespace gView.Pipe.Abstraction.Nodes;

/// <summary>
/// A node that names itself after its parameters, e.g. "lv_lines (Update)". The editor uses the title as the node's
/// name as long as the user hasn't named it (<see cref="Workflows.PipeWorkflowNode.AutoName"/>).
/// </summary>
public interface IPipeNodeTitle
{
    /// <param name="parameters">The node's current parameters, expressions not evaluated.</param>
    /// <returns>The title, or null when the parameters don't give one yet (the type name is used).</returns>
    string? GetTitle(JsonObject parameters);
}
