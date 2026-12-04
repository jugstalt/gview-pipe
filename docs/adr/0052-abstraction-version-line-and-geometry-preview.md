# 52. A version line of its own for the Abstraction, and projection for the map

Date: 2026-12-04 · Status: accepted

## Context

External plugins are checked against the version of `gView.Pipe.Abstraction` they were built with ([ADR 0044](0044-external-plugin-assemblies.md)): the same line loads, a newer version of the line loads with a warning, another line is skipped. While the version is `0.x` the minor is the line. The gView GIS plugin is such a plugin: gview-gis references the Abstraction as a package from a local `dotnet pack` (`GViewPipePackages.props`, version `0.1.1`).

The project file of the Abstraction already has a `<Version>` of its own (`0.1.1`, since [ADR 0049](0049-record-sets.md)), apart from the `0.1.0` of the app in `Directory.Build.props`. But it doesn't hold where it counts:

- The deploy build (`build/Build.cs`) publishes the Shell and the plugins with `-p:Version=<app version>`. A global property wins over the one in the project file, so the shipped `gView.Pipe.Abstraction.dll` carries the **app's** version. Today that is `0.1.0`, and the gView GIS plugin built against `0.1.1` loads only as "newer". The first app release `0.2.0` would make every external plugin incompatible, although no contract changed.
- Nothing notices when a contract is changed or added without raising the version. Within a line contracts may only be added to; a change that breaks plugins is found when a plugin fails at run time.
- There is no build target that packs the Abstraction; gview-gis depends on someone running `dotnet pack` by hand with the right version.

The map in the data inspector ([ADR 0051](0051-map-in-the-data-inspector.md)) draws only EPSG:4326 and waits for this step: Pipe has no geometry library, and the GIS plugin, which has gView's projections, can only help through a new contract. The same holds for record sets, whose preview shows geometries as `wkb, 123 bytes`.

## Decision

### The version of the Abstraction is its own

- `src/gView.Pipe.Abstraction/gView.Pipe.Abstraction.csproj` is the one place of the Abstraction's version. The app keeps its version in `Directory.Build.props`.
- The deploy build no longer sets `Version` globally. It passes `-p:PipeVersion=<app version>`, and `Directory.Build.props` takes it as `Version` of every project; the Abstraction's project file sets its own `Version` after that and so keeps it. A step of the Compile target checks the published `gView.Pipe.Abstraction.dll` (app and each plugin folder) against the project file and fails the build on a difference.
- The host writes the Abstraction version into the log at start, and for each plugin the version it was built against. (The app has no admin page of the plugins; the log is where their warnings are too.)

### Every change of the contracts raises the version

- The public API of the Abstraction is recorded in `PublicAPI.Shipped.txt` and `PublicAPI.Unshipped.txt` with `Microsoft.CodeAnalysis.PublicApiAnalyzers` (a build-only analyzer, nothing ships). A public type or member that isn't listed is a build error; so is one that is listed but gone.
- The rules while `0.x`: an addition raises the patch (`0.1.1` → `0.1.2`), a change or removal raises the minor, i.e. starts a new line. A test compares the version in the project file with the files: an unshipped entry needs a version above the last shipped one, a removed entry (`*REMOVED*`) a new minor, and with nothing unshipped the version is the shipped one. The shipped version is the property `PipeApiShippedVersion` of the project file (`0.1.1`); the analyzer allows no comments in its files.
- Shipping is moving the unshipped lines into the shipped file and setting `PipeApiShippedVersion`; that happens with the version bump, in the same commit.
- `1.0.0` stays tied to publishing on nuget.org (ADR 0044 said "the first productive use of an external plugin"; that is when other people build plugins). Until then the gView GIS plugin is the only external one and is built from a checkout next to gview-pipe.

### A pack target

- `./build.cmd PackAbstraction` packs the Abstraction into `artifacts/packages/gView.Pipe.Abstraction.<version>.nupkg`, where `GViewPipePackages.props` of gview-gis looks for it. gview-gis raises `GViewPipeAbstractionVersion` when it uses a new contract.
- Publishing on nuget.org (trusted publishing from GitHub Actions) stays postponed.

### `IPipeGeometryPreview`: the GIS plugin projects for the map

The first contract of the new rules, in `gView.Pipe.Abstraction.Data` (version `0.1.2`):

```csharp
public interface IPipeGeometryPreview
{
    /// <summary>Whether geometries of the EPSG code can be projected to EPSG:4326.</summary>
    bool CanProject(int srs);

    /// <summary>GeoJSON geometries of <paramref name="srs"/> in EPSG:4326, in the same order; null for one that fails.</summary>
    IReadOnlyList<JsonObject?> ToWgs84(IReadOnlyList<JsonObject> geometries, int srs);
}
```

- The GIS plugin registers it in `GisPluginStartup`, with the projections of gView (the same as the Geometry node's Reproject, grids included). Without the plugin there is no service, and the map behaves as in ADR 0051.
- The map collects the geometries by `srs` and projects each group in one call, off the UI thread. Features whose srs can't be projected, or without srs and outside ±180/±90, stay counted and explained as before. The limit of features (`Pipe:Map:MaxFeatures`) counts before projection, so a large output costs no more than it does now.
- One service, not one per srs or per format: a second plugin with projections (none is planned) would replace it, the last registration wins.

### Record sets show their geometries in the preview

- `PipeRecordSetWriter` writes a binary field into the preview records as JSON when a converter for its type is registered (`IPipeRecordBinaryConverter.ToJson`), e.g. the WKB of the GIS plugin as GeoJSON; other binary fields stay `wkb, 123 bytes`. The preview counts the JSON in its 64 KB as it counts everything else, so sets of large polygons have fewer preview records.
- The map draws these preview records like items (with the `srs` of the set and through `IPipeGeometryPreview`), and the bbox frame of the set stays, so it is clear that only the first records are drawn. The records themselves are gone after the run ([ADR 0049](0049-record-sets.md)); the map doesn't read them.

## Considered options

- **`TreatAsLocalProperty="Version"` in the project file of the Abstraction**: keeps the global `-p:Version` and lets the Abstraction override it. Works, but hides the rule in an attribute few know; a property of our own (`PipeVersion`) says what it is.
- **Versioning the Abstraction by Git tags (MinVer) of its own**: one repository with two tag series is easy to get wrong, and the app has no tags yet either.
- **No API files, review only**: the failure it prevents (a plugin loads and fails at run time) is found by users, not by the build.
- **Projecting in the browser (proj4js) or in Pipe (proj4net)**: a second projection library beside gView's, with other results for the same srs (ADR 0051 rejected it for the same reason).
- **Reading the records of a set for the map**: they live in the binary store of the run, which is gone when the run ends; the preview is what stays.
- **A converter method `ToWgs84Json` on `IPipeRecordBinaryConverter`**: would serve sets only; items with GeoJSON in other srs need projection too.

## Consequences

- The shipped app and the GIS plugin agree on `0.1.2`, and a release of the app no longer changes the line of external plugins.
- Every pull request that touches a public contract of the Abstraction changes the API files and, at the next release, the version; the build says so.
- `Build.cs` gets the property `PipeVersion`, the check of the published version and the target `PackAbstraction`; `Directory.Build.props` maps `PipeVersion` to `Version`. `Directory.Packages.props` gets `Microsoft.CodeAnalysis.PublicApiAnalyzers`.
- The Abstraction gets `IPipeGeometryPreview` (`0.1.2`). Core changes in `PipeRecordSetWriter` only; Razor in `PipeMapFeatures` and `PipeItemsMap`, which take the optional service. gview-gis implements it in the GIS plugin and raises `GViewPipeAbstractionVersion` to `0.1.2`.
- Tests: the version check of the build and the API files (Abstraction), the preview with a fake converter (Core), the map with a fake projection: groups by srs, counts what fails, the limit before projection (bUnit), the projection of the GIS plugin against the Geometry node (gview-gis).
- Docs (en and de): the plugin guide for developers (English only, like the whole developer guide) gets the version rules and the pack target, the editor page says that the map draws other srs when the gView GIS plugin is installed, and the admin pages name the versions in the log. The screenshots stay as they are: the Shell of `DocsScreenshots` runs without the GIS plugin.
