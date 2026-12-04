namespace gView.Pipe.Razor.Components;

/// <summary>
/// The Map view of the item tabs (ADR 0051), from <c>Pipe:Map</c>. The host registers it; without one the map has
/// no basemap and draws at most <see cref="DefaultMaxFeatures"/> features.
/// </summary>
public sealed class PipeMapOptions
{
    public const int DefaultMaxFeatures = 5000;

    /// <summary>
    /// The basemaps to choose from, the first shown by default. Empty: the features on a plain background, so no
    /// request goes to a tile server that no administrator chose.
    /// </summary>
    public List<PipeMapBasemap> Basemaps { get; set; } = new();

    /// <summary>Most features one map draws; the map says when there are more.</summary>
    public int MaxFeatures { get; set; } = DefaultMaxFeatures;
}

/// <summary>An XYZ tile layer, e.g. <c>https://tile.openstreetmap.org/{z}/{x}/{y}.png</c>.</summary>
public sealed class PipeMapBasemap
{
    public string Name { get; set; } = "";

    /// <summary>The URL template with <c>{z}</c>, <c>{x}</c>, <c>{y}</c> and optionally <c>{s}</c>.</summary>
    public string Url { get; set; } = "";

    /// <summary>The attribution the tile provider asks for; HTML is allowed.</summary>
    public string Attribution { get; set; } = "";

    public int MaxZoom { get; set; } = 19;

    /// <summary>The values of <c>{s}</c>, e.g. <c>abc</c> or <c>1234</c>; empty when the URL has none.</summary>
    public string? Subdomains { get; set; }
}
