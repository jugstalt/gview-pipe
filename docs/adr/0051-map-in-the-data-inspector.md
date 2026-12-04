# 51. A map in the data inspector

Date: 2026-12-04 · Status: accepted

## Context

The Input and Output tabs of a node show items as a table, as JSON or as text ([ADR 0015](0015-execution-history-and-replay.md)). Features of the GIS nodes, a FeatureCollection from an API or points made by Geometry Fields are hard to judge as numbers: whether a buffer is too wide, a clip cut the right side, or a reprojection put the points into the sea is seen at a glance on a map and hardly at all in a table. FME has the Data Inspector for this, and it is the tool FME users miss first.

The Abstraction is about to get its own version line (step 7 of the GIS roadmap). Until then the map has to work without new contracts, which means without projection: Pipe itself has no geometry library, and the GIS plugin is optional.

## Decision

### A fourth view of the items

- The views **Table**, **JSON** and **Text** of the item tabs get a fourth, **Map**. Its button shows only when at least one item of the tab has a geometry, so workflows without geodata see nothing new. The choice is kept in the browser like the others.
- The map shows **one layer per port**, each in its own colour, with a layer switch to hide one; the outputs Valid and Invalid of Validate Geometry, or Added, Changed and Deleted of Compare Datasets, can be compared on one map. The view zooms to all features when it opens.
- Below the map the table of the selected port stays. **Clicking a feature selects its row**, and clicking a row highlights its feature and zooms to it. There are no popups: the table already shows the properties.
- It is the same component in the editor, the live output of a running node and the executions, so it shows the items the history kept.

### What counts as a geometry

- An item that is a GeoJSON **Feature** with a geometry, as the GIS nodes make them.
- An item that is a **FeatureCollection**, e.g. the body of a WFS or an API from HTTP Request: its features are drawn, all in the row of that item.
- An item with a field **`geometry`** that is a GeoJSON geometry, as Geometry Fields gives it with *Keep geometry*.
- Nothing else is guessed: two fields `lat` and `lon` are no geometry until Geometry Fields makes one.

### Coordinates: 4326 first

- Items with `srs` 4326, or without `srs` and with all coordinates inside ±180/±90, are drawn. That is the GeoJSON default and what APIs send.
- Items in another srs, e.g. 31256, are not drawn. The map says how many and why: *12 features in EPSG:31256 can't be drawn; add Geometry (Reproject, 4326) to see them.* Step 2 of the roadmap made that one node.
- In step 7 the GIS plugin projects for the map through a new contract (`IPipeGeometryPreview`). This ADR adds no contract and no field to the Abstraction.
- Record sets ([ADR 0049](0049-record-sets.md)) are not drawn: their preview holds the geometry as `wkb, 123 bytes`, not as GeoJSON. The map shows the `bbox` of a set in 4326 as a frame and points to Record Set with *To items* and *Limit*. Drawing the preview comes with step 7 as well.

### Limits

- At most **5,000 features** per view are drawn (`Pipe:Map:MaxFeatures`); the map says when it shows fewer. Leaflet draws them on a canvas, not as SVG elements, so 5,000 polygons stay smooth.
- Coordinates go to the browser as they are in the items, without simplification. The history limits of a workflow ([ADR 0045](0045-execution-history-limits.md)) already bound what is there.

### Leaflet, bundled and loaded when needed

- The map is **Leaflet**, as in gView.Carte, and nothing else: no MapLibre or OpenLayers. Leaflet is small, has no build step, and Pipe needs no vector tiles, 3D or projections in the browser.
- Leaflet (`leaflet.js`, `leaflet.css` and its images) is **bundled** in `gView.Pipe.Razor/wwwroot/lib/leaflet` as static web assets, in a fixed version. The Shell, the docs screenshots and any embedding host get it without a CDN and without extra tags in their `App.razor`.
- A module `gview-pipe-map.js` loads Leaflet **the first time a map opens** and adds its CSS then. Who never opens a map never loads it.
- Leaflet is listed in `THIRD-PARTY-NOTICES.md` (BSD 2-Clause).

### Basemaps are the administrator's choice

- Basemaps come from **`Pipe:Map:Basemaps`**, a list of `{ name, url, attribution, maxZoom }` with an XYZ template, e.g. basemap.at or an own gView tile cache. The first one is the default, and the layer switch offers the others.
- The list is **empty by default**: then the features are drawn on a plain background. A Pipe server inside a network must not send requests to a tile server on the internet, with the extent of the data in them, unless someone decided it. The docs show OpenStreetMap as an example together with its tile usage policy.
- The dark mode of the editor darkens the background, not the tiles.

## Considered options

- **A map node or a map page**: a map is a way to look at the items of a node, not a step of the workflow; as a view it needs no node to be added and removed again.
- **MapLibre GL or OpenLayers**: MapLibre brings WebGL and vector styles nobody needs here; OpenLayers would bring projections into the browser, but a second mapping library next to gView.Carte's Leaflet, and gView projects better than proj4js with the datum grids of step 2. One library, Leaflet.
- **Leaflet from a CDN**: no files in the repository, but no map without internet and a third party that sees every editor. Bundling costs about 150 KB.
- **Projecting in Pipe with proj4net or similar**: a second projection library next to gView's, with different results for the same srs. The map waits for the GIS plugin instead (step 7).
- **OpenStreetMap as default basemap**: a map that looks finished out of the box, but requests to the internet that no administrator agreed to, and the OSM tile policy doesn't allow heavy use by applications.
- **Popups with the properties**: they cover the map and repeat the table; selecting the row shows the same with more room.

## Consequences

- Geodata in 4326 can be checked by eye right in the editor; data in a national srs needs a Reproject in front until step 7.
- `gView.Pipe.Razor` gets the Leaflet files, `gview-pipe-map.js` and a component for the map; `PipeItemsView` gets the Map mode. The Abstraction and Core don't change. Settings: `Pipe:Map:Basemaps` and `Pipe:Map:MaxFeatures` in `_setup/proto/pipe.config` and the admin docs.
- bUnit tests cover when the Map button shows, which items count as geometries, the 4326 check and the limit; the drawing itself is Leaflet's.
- The editor page of the user guide (en and de) describes the Map view, the admin guide the basemaps; `DocsScreenshots` gets a picture of the map with a few features in 4326, e.g. pinned on a Code node, on a plain background.
