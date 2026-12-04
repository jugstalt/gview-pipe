using gView.Pipe.Abstraction.Credentials;
using gView.Pipe.Abstraction.Nodes;
using gView.Pipe.Abstraction.Plugins;
using gView.Pipe.Abstraction.Triggers;
using gView.Pipe.Core.Options;
using System.Reflection;
using System.Runtime.Loader;

namespace gView.Pipe.Core.Plugins;

/// <summary>
/// Everything found in the plugin assemblies. Built once while services are configured,
/// because plugin startups have to register their services before the container is built.
/// </summary>
public sealed class PipePluginCatalog
{
    private PipePluginCatalog(
        IReadOnlyList<Assembly> assemblies,
        IReadOnlyList<PipeNodeDescriptor> nodes,
        IReadOnlyList<PipeCredentialTypeDescriptor> credentialTypes,
        IReadOnlyList<IPipePluginStartup> startups,
        IReadOnlyList<string> warnings)
    {
        Assemblies = assemblies;
        Nodes = nodes;
        CredentialTypes = credentialTypes;
        Startups = startups;
        Warnings = warnings;
    }

    public IReadOnlyList<Assembly> Assemblies { get; }
    public IReadOnlyList<PipeNodeDescriptor> Nodes { get; }
    public IReadOnlyList<PipeCredentialTypeDescriptor> CredentialTypes { get; }
    public IReadOnlyList<IPipePluginStartup> Startups { get; }

    /// <summary>Load problems; logged by the registry once logging is available.</summary>
    public IReadOnlyList<string> Warnings { get; }

    static public PipePluginCatalog Load(PipeCoreOptions options)
    {
        var warnings = new List<string>();
        var assemblies = new List<Assembly>();

        void Add(Assembly assembly)
        {
            if (!assemblies.Contains(assembly))
            {
                assemblies.Add(assembly);
            }
        }

        options.PluginAssemblies.ForEach(Add);

        if (options.ScanApplicationDirectory)
        {
            foreach (var file in Directory.GetFiles(AppContext.BaseDirectory, options.ApplicationPluginPattern))
            {
                try
                {
                    Add(AssemblyLoadContext.Default.LoadFromAssemblyName(AssemblyName.GetAssemblyName(file)));
                }
                catch (Exception ex)
                {
                    warnings.Add($"Can't load plugin assembly {file}: {ex.Message}");
                }
            }
        }

        var contexts = new List<(PipePluginLoadContext Context, string MainAssembly)>();

        void LoadIsolated(string mainAssembly)
        {
            try
            {
                var context = new PipePluginLoadContext(mainAssembly, options.SharedAssemblyPrefixes);
                var assembly = context.LoadFromAssemblyPath(mainAssembly);
                if (IsAbstractionCompatible(assembly, mainAssembly, warnings))
                {
                    Add(assembly);
                    contexts.Add((context, mainAssembly));
                }
            }
            catch (Exception ex)
            {
                warnings.Add($"Can't load plugin {mainAssembly}: {ex.Message}");
            }
        }

        if (!string.IsNullOrWhiteSpace(options.PluginPath) && Directory.Exists(options.PluginPath))
        {
            foreach (var folder in Directory.GetDirectories(Path.GetFullPath(options.PluginPath)))
            {
                var mainAssembly = Path.Combine(folder, $"{Path.GetFileName(folder)}.dll");
                if (!File.Exists(mainAssembly))
                {
                    warnings.Add($"Plugin folder {folder} contains no {Path.GetFileName(mainAssembly)}; skipped");
                    continue;
                }

                LoadIsolated(mainAssembly);
            }
        }

        // plugins outside the plugin folder, e.g. in a gView GIS installation (ADR 0044)
        foreach (var path in options.ExternalPlugins.Where(p => !string.IsNullOrWhiteSpace(p)))
        {
            var mainAssembly = Path.GetFullPath(path);
            if (!File.Exists(mainAssembly))
            {
                warnings.Add($"External plugin {mainAssembly} doesn't exist; skipped");
                continue;
            }

            LoadIsolated(mainAssembly);
        }

        var nodes = new Dictionary<Guid, PipeNodeDescriptor>();
        var credentialTypes = new Dictionary<Guid, PipeCredentialTypeDescriptor>();
        var startups = new List<IPipePluginStartup>();

        foreach (var assembly in assemblies)
        {
            var source = assembly.GetName().Name ?? assembly.FullName ?? "unknown";

            foreach (var type in GetLoadableTypes(assembly, warnings))
            {
                try
                {
                    AddType(type, source);
                }
                catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or TypeLoadException or BadImageFormatException)
                {
                    // a plugin whose dependencies the host can't provide must not stop the host
                    warnings.Add($"Can't read {type.FullName} of {source}: {ex.Message}; skipped");
                }
            }
        }

        void AddType(Type type, string source)
        {
            if (!type.IsClass || type.IsAbstract)
            {
                return;
            }

            if (type.GetCustomAttribute<PipeNodeAttribute>() is { } nodeAttribute)
            {
                if (!typeof(IPipeNode).IsAssignableFrom(type))
                {
                    warnings.Add($"{type.FullName} has [PipeNode] but does not implement IPipeNode; skipped");
                }
                else if (nodes.TryGetValue(nodeAttribute.Id, out var existing))
                {
                    warnings.Add($"Node id {nodeAttribute.Id} of {type.FullName} is already used by {existing.NodeType.FullName}; skipped");
                }
                else
                {
                    nodes[nodeAttribute.Id] = CreateNodeDescriptor(type, nodeAttribute, source, warnings);
                }
            }

            if (type.GetCustomAttribute<PipeCredentialTypeAttribute>() is { } credentialAttribute)
            {
                if (credentialTypes.TryGetValue(credentialAttribute.Id, out var existing))
                {
                    warnings.Add($"Credential type id {credentialAttribute.Id} of {type.FullName} is already used by {existing.DataType.FullName}; skipped");
                }
                else
                {
                    credentialTypes[credentialAttribute.Id] = new PipeCredentialTypeDescriptor
                    {
                        Id = credentialAttribute.Id,
                        Name = credentialAttribute.Name,
                        Description = credentialAttribute.Description,
                        DataType = type,
                        Source = source
                    };
                }
            }

            if (typeof(IPipePluginStartup).IsAssignableFrom(type))
            {
                try
                {
                    startups.Add((IPipePluginStartup)Activator.CreateInstance(type)!);
                }
                catch (Exception ex)
                {
                    warnings.Add($"Can't create plugin startup {type.FullName}: {ex.Message}");
                }
            }
        }

        // after the types are read, the contexts hold the dependencies the plugins needed so far
        foreach (var (context, mainAssembly) in contexts)
        {
            try
            {
                foreach (var (reference, hostVersion) in context.FindOlderHostAssemblies(except: AbstractionName))
                {
                    warnings.Add($"Plugin {mainAssembly} was built against {reference.Name} {reference.Version}, but the host provides {hostVersion}; it may fail at run time");
                }
            }
            catch (Exception ex)
            {
                warnings.Add($"Can't check the shared assemblies of plugin {mainAssembly}: {ex.Message}");
            }
        }

        return new PipePluginCatalog(assemblies, nodes.Values.ToList(), credentialTypes.Values.ToList(), startups, warnings);
    }

    static private readonly string AbstractionName = typeof(IPipeNode).Assembly.GetName().Name!;

    static private bool IsAbstractionCompatible(Assembly assembly, string mainAssembly, List<string> warnings)
    {
        var referenced = assembly.GetReferencedAssemblies()
            .FirstOrDefault(r => AbstractionName.Equals(r.Name, StringComparison.OrdinalIgnoreCase))
            ?.Version;
        var host = typeof(IPipeNode).Assembly.GetName().Version;
        if (referenced is null || host is null)
        {
            return true;  // no contracts used, nothing to compare
        }

        switch (PipeAbstractionCompatibility.Check(referenced, host))
        {
            case PipeAbstractionCompatibilityResult.Incompatible:
                warnings.Add($"Plugin {mainAssembly} was built against {AbstractionName} {referenced}, which doesn't fit the host's {host}; skipped");
                return false;
            case PipeAbstractionCompatibilityResult.Newer:
                warnings.Add($"Plugin {mainAssembly} was built against {AbstractionName} {referenced}, newer than the host's {host}; contracts the host lacks will fail");
                return true;
            default:
                return true;
        }
    }

    static private PipeNodeDescriptor CreateNodeDescriptor(Type type, PipeNodeAttribute attribute, string source, List<string> warnings)
    {
        IReadOnlyList<PipeNodeExample> examples = [];
        try
        {
            examples = PipeNodeExample.Load(type);
        }
        catch (Exception ex)  // broken examples must not cost the node
        {
            warnings.Add(ex.Message);
        }

        var isTrigger = typeof(IPipeTriggerNode).IsAssignableFrom(type);
        var parametersType = type.GetInterfaces()
            .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IPipeNode<>))
            ?.GetGenericArguments()[0];

        return new PipeNodeDescriptor
        {
            Id = attribute.Id,
            Name = attribute.Name,
            Description = attribute.Description,
            Category = attribute.Category,
            Version = attribute.Version,
            NodeType = type,
            ParametersType = parametersType,
            IsTrigger = isTrigger,
            HasDynamicPorts = typeof(IPipeDynamicPorts).IsAssignableFrom(type),
            HasHints = typeof(IPipeNodeHints).IsAssignableFrom(type),
            HasParameterOptions = typeof(IPipeParameterOptions).IsAssignableFrom(type),
            HasTitle = typeof(IPipeNodeTitle).IsAssignableFrom(type),
            Obsolete = attribute.Obsolete,
            Examples = examples,
            Inputs = isTrigger ? [] : attribute.Inputs.Select(p => new PipePort(p)).ToList(),
            Outputs = attribute.Outputs.Select(p => new PipePort(p)).ToList(),
            Source = source
        };
    }

    static private IEnumerable<Type> GetLoadableTypes(Assembly assembly, List<string> warnings)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            warnings.Add($"Some types of {assembly.GetName().Name} could not be loaded: {ex.LoaderExceptions.FirstOrDefault()?.Message}");
            return ex.Types.Where(t => t is not null)!;
        }
    }
}
