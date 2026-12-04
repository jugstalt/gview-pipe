using System.Text.Json.Nodes;

namespace gView.Pipe.Abstraction.Data;

/// <summary>
/// Projects GeoJSON geometries to EPSG:4326 for the map of the data inspector (ADR 0052), e.g. by the GIS plugin
/// with the projections of gView. Registered as a service by the plugin that brings the projections; without one
/// the map draws only EPSG:4326 and geometries without srs. When more than one is registered, the last one wins.
/// Since Abstraction 0.1.2.
/// </summary>
public interface IPipeGeometryPreview
{
    /// <summary>Whether geometries of the EPSG code, e.g. 31256, can be projected to EPSG:4326.</summary>
    bool CanProject(int srs);

    /// <summary>
    /// The GeoJSON geometries of <paramref name="srs"/> in EPSG:4326, in the same order and as new objects;
    /// null for one that can't be read or projected. Called off the UI thread, once for all geometries of an srs.
    /// </summary>
    IReadOnlyList<JsonObject?> ToWgs84(IReadOnlyList<JsonObject> geometries, int srs);
}
