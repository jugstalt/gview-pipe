using gView.Pipe.Abstraction.Credentials;
using gView.Pipe.Abstraction.Nodes;
using gView.Pipe.Abstraction.Workflows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Text.Json.Nodes;

namespace gView.Pipe.Core.Plugins;

internal sealed class PipeNodeRegistry : IPipeNodeRegistry
{
    private readonly Dictionary<Guid, PipeNodeDescriptor> _nodes;
    private readonly IServiceProvider _services;

    public PipeNodeRegistry(PipePluginCatalog catalog, IServiceProvider services, ILogger<PipeNodeRegistry> logger)
    {
        _nodes = catalog.Nodes.ToDictionary(n => n.Id);
        _services = services;

        foreach (var warning in catalog.Warnings)
        {
            logger.LogWarning("Plugins: {Warning}", warning);
        }

        logger.LogInformation("Plugins: {NodeCount} node types from {AssemblyCount} assemblies",
            _nodes.Count, catalog.Assemblies.Count);

        // the version line external plugins are checked against (ADR 0044, 0052), and what each was built with
        var abstraction = typeof(IPipeNode).Assembly.GetName();
        logger.LogInformation("Plugins: host provides {Abstraction} {Version}", abstraction.Name, abstraction.Version?.ToString(3));
        foreach (var assembly in catalog.Assemblies.Where(a => a != typeof(IPipeNode).Assembly))
        {
            var referenced = assembly.GetReferencedAssemblies()
                .FirstOrDefault(r => string.Equals(r.Name, abstraction.Name, StringComparison.OrdinalIgnoreCase));
            if (referenced?.Version is not null)
            {
                logger.LogInformation("Plugins: {Assembly} built against {Abstraction} {Version}",
                    assembly.GetName().Name, abstraction.Name, referenced.Version.ToString(3));
            }
        }
    }

    public IReadOnlyCollection<PipeNodeDescriptor> Nodes => _nodes.Values;

    public PipeNodeDescriptor? Find(Guid id) => _nodes.GetValueOrDefault(id);

    public IReadOnlyList<PipePort> GetInputs(PipeNodeDescriptor descriptor, JsonObject parameters)
        => descriptor.HasDynamicPorts
            ? CreatePortProvider(descriptor).GetInputs(parameters)
            : descriptor.Inputs;

    public IReadOnlyList<PipePort> GetOutputs(PipeNodeDescriptor descriptor, JsonObject parameters, PipeNodeSettings? settings = null)
    {
        var outputs = descriptor.HasDynamicPorts
            ? CreatePortProvider(descriptor).GetOutputs(parameters)
            : descriptor.Outputs;

        if (settings?.OnError == PipeNodeErrorMode.ErrorOutput && outputs.All(p => p.Name != PipePorts.Error))
        {
            outputs = [.. outputs, new PipePort(PipePorts.Error, "Error")];
        }

        return outputs;
    }

    public IReadOnlyList<PipeNodeHint> GetHints(PipeNodeDescriptor descriptor, JsonObject parameters)
        => descriptor.HasHints
            ? ((IPipeNodeHints)ActivatorUtilities.CreateInstance(_services, descriptor.NodeType)).GetHints(parameters)
            : [];

    public string? GetTitle(PipeNodeDescriptor descriptor, JsonObject parameters)
    {
        if (!descriptor.HasTitle)
        {
            return null;
        }

        var node = (IPipeNodeTitle)ActivatorUtilities.CreateInstance(_services, descriptor.NodeType);
        try
        {
            var title = node.GetTitle(parameters)?.Trim();
            return string.IsNullOrEmpty(title) ? null : title;
        }
        catch (Exception)
        {
            return null;   // a title is a convenience; a broken one must not stop the editor
        }
        finally
        {
            (node as IDisposable)?.Dispose();
        }
    }

    public async Task<IReadOnlyList<PipeParameterOption>> GetParameterOptionsAsync(PipeNodeDescriptor descriptor, string parameter, JsonObject parameters,
        bool refresh = false, CancellationToken cancellationToken = default)
    {
        if (!descriptor.HasParameterOptions)
        {
            return [];
        }

        var provider = (IPipeParameterOptions)ActivatorUtilities.CreateInstance(_services, descriptor.NodeType);
        try
        {
            return await provider.GetOptionsAsync(parameter, parameters, refresh, cancellationToken);
        }
        finally
        {
            (provider as IDisposable)?.Dispose();
        }
    }

    private IPipeDynamicPorts CreatePortProvider(PipeNodeDescriptor descriptor)
        => (IPipeDynamicPorts)ActivatorUtilities.CreateInstance(_services, descriptor.NodeType);
}

internal sealed class PipeCredentialTypeRegistry : IPipeCredentialTypeRegistry
{
    private readonly Dictionary<Guid, PipeCredentialTypeDescriptor> _types;

    public PipeCredentialTypeRegistry(PipePluginCatalog catalog)
    {
        _types = catalog.CredentialTypes.ToDictionary(t => t.Id);
    }

    public IReadOnlyCollection<PipeCredentialTypeDescriptor> CredentialTypes => _types.Values;

    public PipeCredentialTypeDescriptor? Find(Guid id) => _types.GetValueOrDefault(id);
}
