using gView.Pipe.Core.Options;
using gView.Pipe.Core.Plugins;
using gView.Pipe.Docs;

// dotnet run --project src/gView.Pipe.Docs [-- [<output folder>] [--external-plugin <path to dll>]...]
// Writes the node reference (one page per category, an index and the credential types) as Markdown.
// --external-plugin adds the nodes of a plugin outside the app, e.g. of a gView GIS installation (ADR 0044).
var options = new PipeCoreOptions { PluginPath = null };
string? outputArgument = null;
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--external-plugin" && i + 1 < args.Length)
    {
        options.ExternalPlugins.Add(args[++i]);
    }
    else
    {
        outputArgument ??= args[i];
    }
}

var output = outputArgument is not null
    ? Path.GetFullPath(outputArgument)
    : Path.Combine(FindRepositoryRoot(), "docs", "site", "en", "user-guide", "nodes");

var catalog = PipePluginCatalog.Load(options);
foreach (var warning in catalog.Warnings)
{
    Console.Error.WriteLine($"warning: {warning}");
}

if (catalog.Nodes.Count == 0)
{
    Console.Error.WriteLine("error: no nodes found");
    return 1;
}

var files = NodeReferenceWriter.Write(catalog, output);
Console.WriteLine($"{catalog.Nodes.Count} nodes, {catalog.CredentialTypes.Count} credential types: {files} pages in {output}");

// the sample workflows are offered for download on the recipe pages
var downloads = Path.Combine(FindRepositoryRoot(), "docs", "site", "downloads", "workflows");
if (Directory.Exists(downloads))
{
    Directory.Delete(downloads, recursive: true);
}
Directory.CreateDirectory(downloads);
var samples = Directory.GetFiles(Path.Combine(FindRepositoryRoot(), "samples", "workflows"), "*.json");
foreach (var sample in samples)
{
    File.Copy(sample, Path.Combine(downloads, Path.GetFileName(sample)));
}
Console.WriteLine($"{samples.Length} sample workflows copied to {downloads}");
return 0;

static string FindRepositoryRoot()
{
    for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
    {
        if (File.Exists(Path.Combine(directory.FullName, "gView.Pipe.slnx")))
        {
            return directory.FullName;
        }
    }

    throw new InvalidOperationException("gView.Pipe.slnx not found; pass the output folder as an argument");
}
