using gView.Pipe.Abstraction.Nodes;
using gView.Pipe.Core.Options;
using gView.Pipe.Core.Plugins;
using System.Reflection;

namespace gView.Pipe.Core.Tests.Plugins;

public class PipePluginLoadContextTests
{
    [Fact]
    public void A_plugin_built_against_newer_contracts_gets_those_of_the_host()
    {
        // e.g. a plugin built against gView.Pipe.Abstraction 0.1.1 in a host with 0.1.0: the default context
        // wouldn't bind the lower version, and the host crashed while reading the attributes of the plugin
        var context = new PipePluginLoadContext(typeof(PipePluginLoadContextTests).Assembly.Location, new PipeCoreOptions().SharedAssemblyPrefixes);
        var host = typeof(IPipeNode).Assembly;
        var newer = new AssemblyName(host.GetName().Name!) { Version = new Version(host.GetName().Version!.Major, host.GetName().Version!.Minor, 99, 0) };

        Assert.Same(host, context.LoadFromAssemblyName(newer));
    }
}
