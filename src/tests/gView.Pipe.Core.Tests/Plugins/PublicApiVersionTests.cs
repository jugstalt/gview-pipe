using gView.Pipe.Abstraction.Nodes;
using System.Xml.Linq;

namespace gView.Pipe.Core.Tests.Plugins;

/// <summary>
/// Every change of the contracts raises the version of the Abstraction (ADR 0052). PublicApiAnalyzers keeps
/// PublicAPI.*.txt in step with the code; these tests keep the version in step with the files.
/// </summary>
public class PublicApiVersionTests
{
    [Fact]
    public void The_assembly_carries_the_version_of_its_project_file()
    {
        var (version, _) = ReadVersions();
        var assembly = typeof(IPipeNode).Assembly.GetName().Version!;

        Assert.Equal(version, new Version(assembly.Major, assembly.Minor, assembly.Build));
    }

    [Fact]
    public void The_version_matches_the_unshipped_contracts()
    {
        var (version, shipped) = ReadVersions();
        var unshipped = ReadEntries("PublicAPI.Unshipped.txt");
        var removed = unshipped.Where(e => e.StartsWith("*REMOVED*", StringComparison.Ordinal)).ToList();

        if (unshipped.Count == 0)
        {
            Assert.True(version == shipped,
                $"Nothing is unshipped, so the version {version} has to be the shipped one {shipped} (PipeApiShippedVersion).");
        }
        else if (removed.Count > 0)
        {
            Assert.True(PipeAbstractionLine(version).CompareTo(PipeAbstractionLine(shipped)) > 0,
                $"Removed or changed contracts need a new line, i.e. a new minor while 0.x: {version} is in the line of {shipped}. "
                + "First removed: " + removed[0]);
        }
        else
        {
            Assert.True(PipeAbstractionLine(version) == PipeAbstractionLine(shipped) && version > shipped,
                $"Added contracts raise the patch in the line of {shipped} (e.g. {shipped.Major}.{shipped.Minor}.{shipped.Build + 1}), not {version}. "
                + "First added: " + unshipped[0]);
        }
    }

    [Fact]
    public void The_shipped_contracts_are_not_empty()
    {
        Assert.True(ReadEntries("PublicAPI.Shipped.txt").Count > 100);
    }

    // the line of plugin compatibility (ADR 0044): major.minor while 0.x, else the major
    static private (int, int) PipeAbstractionLine(Version v) => v.Major == 0 ? (0, v.Minor) : (v.Major, 0);

    static private (Version Version, Version Shipped) ReadVersions()
    {
        var project = XDocument.Load(Path.Combine(AbstractionFolder(), "gView.Pipe.Abstraction.csproj"));
        var version = project.Descendants("Version").Single().Value;
        var shipped = project.Descendants("PipeApiShippedVersion").Single().Value;
        return (Version.Parse(version), Version.Parse(shipped));
    }

    static private List<string> ReadEntries(string file)
        => File.ReadAllLines(Path.Combine(AbstractionFolder(), file))
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .ToList();

    static private string AbstractionFolder()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "gView.Pipe.slnx")))
            {
                return Path.Combine(directory.FullName, "src", "gView.Pipe.Abstraction");
            }
        }
        throw new InvalidOperationException("gView.Pipe.slnx not found above " + AppContext.BaseDirectory);
    }
}
