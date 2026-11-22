using gView.Pipe.Core.Plugins;

namespace gView.Pipe.Core.Tests.Plugins;

public class PipeAbstractionCompatibilityTests
{
    [Theory]
    // 1.x: the major is the line
    [InlineData("1.2.0", "1.4.0", PipeAbstractionCompatibilityResult.Compatible)]
    [InlineData("1.4.0", "1.4.0", PipeAbstractionCompatibilityResult.Compatible)]
    [InlineData("1.5.0", "1.4.0", PipeAbstractionCompatibilityResult.Newer)]
    [InlineData("2.0.0", "1.4.0", PipeAbstractionCompatibilityResult.Incompatible)]
    [InlineData("1.0.0", "2.0.0", PipeAbstractionCompatibilityResult.Incompatible)]
    // 0.x: the minor is the line
    [InlineData("0.1.0", "0.1.3", PipeAbstractionCompatibilityResult.Compatible)]
    [InlineData("0.1.4", "0.1.3", PipeAbstractionCompatibilityResult.Newer)]
    [InlineData("0.1.0", "0.2.0", PipeAbstractionCompatibilityResult.Incompatible)]
    [InlineData("0.2.0", "0.1.0", PipeAbstractionCompatibilityResult.Incompatible)]
    [InlineData("0.9.0", "1.0.0", PipeAbstractionCompatibilityResult.Incompatible)]
    public void Plugin_version_is_checked_against_the_line_of_the_host(string plugin, string host, PipeAbstractionCompatibilityResult expected)
        => Assert.Equal(expected, PipeAbstractionCompatibility.Check(Version.Parse(plugin), Version.Parse(host)));
}
