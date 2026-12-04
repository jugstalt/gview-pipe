using System.Reflection;
using System.Runtime.Loader;

namespace gView.Pipe.Core.Plugins;

/// <summary>
/// Isolates one plugin folder. Shared assemblies (the gView.Pipe contracts and framework packages)
/// fall through to the default context so plugin and host agree on the types, as long as the host has them.
/// A shared-prefix assembly only the plugin brings (e.g. a <c>System.*</c> package of a database driver)
/// is loaded from the plugin folder.
/// </summary>
internal sealed class PipePluginLoadContext : AssemblyLoadContext
{
    // assemblies the default context can load (framework and app folder): name → path
    static private readonly Dictionary<string, string> HostAssemblies = ((AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string) ?? "")
        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
        .GroupBy(path => Path.GetFileNameWithoutExtension(path), StringComparer.OrdinalIgnoreCase)
        .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

    private readonly AssemblyDependencyResolver _resolver;
    private readonly IReadOnlyList<string> _sharedPrefixes;
    private readonly string _folder;

    public PipePluginLoadContext(string mainAssemblyPath, IReadOnlyList<string> sharedPrefixes)
        : base($"gView.Pipe.Plugin:{Path.GetFileNameWithoutExtension(mainAssemblyPath)}", isCollectible: false)
    {
        _resolver = new AssemblyDependencyResolver(mainAssemblyPath);
        _sharedPrefixes = sharedPrefixes;
        _folder = Path.GetDirectoryName(mainAssemblyPath)!;
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (IsShared(assemblyName))
        {
            // the host's version, also when the plugin was built against a newer one: the default context binds
            // only equal or higher versions and would fail, while within a line the contracts are only added (ADR 0044)
            return assemblyName.Name is { } name && HostAssemblies.ContainsKey(name)
                ? Default.LoadFromAssemblyName(new AssemblyName(name))
                : null;
        }

        var path = _resolver.ResolveAssemblyToPath(assemblyName) ?? NextToMainAssembly(assemblyName);
        return path is null ? null : LoadFromAssemblyPath(path);
    }

    // an assembly next to the plugin that its deps.json doesn't list, e.g. a data source of the
    // application the plugin lives in, which that application loads by scanning its folder (ADR 0044)
    private string? NextToMainAssembly(AssemblyName assemblyName)
    {
        if (assemblyName.Name is not { } name)
        {
            return null;
        }

        var path = Path.Combine(_folder, $"{name}.dll");
        return File.Exists(path) ? path : null;
    }

    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
    {
        var path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        return path is null ? IntPtr.Zero : LoadUnmanagedDllFromPath(path);
    }

    /// <summary>
    /// References of the assemblies loaded so far that the host provides in a lower version than the plugin was built against.
    /// Such a plugin may fail at run time with <see cref="MissingMethodException"/> or <see cref="TypeLoadException"/>.
    /// </summary>
    public IEnumerable<(AssemblyName Reference, Version HostVersion)> FindOlderHostAssemblies(string except)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var assembly in Assemblies)
        {
            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                if (reference.Name is not { } name
                    || name.Equals(except, StringComparison.OrdinalIgnoreCase)
                    || reference.Version is null
                    || !seen.Add(name)
                    || !IsShared(reference)
                    || !HostAssemblies.TryGetValue(name, out var hostPath))
                {
                    continue;
                }

                if (AssemblyName.GetAssemblyName(hostPath).Version is { } hostVersion && reference.Version > hostVersion)
                {
                    yield return (reference, hostVersion);
                }
            }
        }
    }

    private bool IsShared(AssemblyName assemblyName)
        => assemblyName.Name is { } name
           && _sharedPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
           && (HostAssemblies.ContainsKey(name) || _resolver.ResolveAssemblyToPath(assemblyName) is null);
}
