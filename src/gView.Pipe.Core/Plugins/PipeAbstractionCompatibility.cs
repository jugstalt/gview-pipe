namespace gView.Pipe.Core.Plugins;

public enum PipeAbstractionCompatibilityResult
{
    /// <summary>Built against the host's version or an older one of the same line.</summary>
    Compatible,

    /// <summary>Built against a newer version of the same line; loaded, but contracts the host lacks fail at run time.</summary>
    Newer,

    /// <summary>Built against another line (major, or minor while the major is 0); not loaded.</summary>
    Incompatible
}

/// <summary>
/// Compares the version of <c>gView.Pipe.Abstraction</c> a plugin was built against with the host's (ADR 0044).
/// Within a line contracts are only added to. While the major is 0 the minor counts as the major.
/// </summary>
static public class PipeAbstractionCompatibility
{
    static public PipeAbstractionCompatibilityResult Check(Version plugin, Version host)
    {
        if (Line(plugin) != Line(host))
        {
            return PipeAbstractionCompatibilityResult.Incompatible;
        }

        return plugin > host
            ? PipeAbstractionCompatibilityResult.Newer
            : PipeAbstractionCompatibilityResult.Compatible;
    }

    static private (int Major, int Minor) Line(Version version)
        => version.Major == 0 ? (0, version.Minor) : (version.Major, 0);
}
