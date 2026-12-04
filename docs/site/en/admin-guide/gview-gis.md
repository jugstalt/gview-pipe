# gView GIS plugin

The plugin `gView.Pipe.Plugins.Gis` adds the nodes **Read Features**, **Write Features**, **Feature Class** and **Copy Feature Class**, the spatial nodes **Geometry**, **Spatial Aggregate** and **Spatial Join**, the nodes **Geometry Fields**, **Validate Geometry** and **Check Topology**, the node **Network Trace**, the node **Raster Value** for heights and other raster values, the nodes **Render Map** and **Seed Tile Cache** for a gView Server, and the credential types **gView Datasource**, **gView Network**, **Raster** and **gView Server**. They read and write geodata through gView GIS: PostGIS, SQL Server geometry, SDE, GeoPackage, shape files, gView feature databases, GML, WFS, KML and DXF. A feature travels as a GeoJSON item.

The plugin is part of gView GIS, not of the Pipe download. It uses the gView assemblies next to it, so gView GIS has to be installed on the same machine.

## Installation

1. Install gView GIS (server or web apps) in the same .NET version as Pipe. The app folder of both contains `gView.Pipe.Plugins.Gis.dll`; it does nothing in gView itself.
2. List the DLL in `_config/pipe.config`:

    ```json
    "Pipe": {
      "ExternalPlugins": [ "C:\\gView\\gView.Pipe.Plugins.Gis.dll" ]
    }
    ```

3. Restart Pipe. The log shows warnings starting with `Plugins:` if the plugin doesn't fit (see [Plugins](plugins.md#warnings-while-loading)).

In Docker, mount the gView folder into the container and list the path inside the container. The gView images have the plugin in `/app`; the folder of a Linux image needs a Linux Pipe, a Windows folder a Windows Pipe, because of the native libraries.

## Data sources

Create a credential of the type **gView Datasource**: the type of the data source and the connection string in the form gView uses, e.g.

| Type | Connection string |
|---|---|
| PostGIS | `server=db;port=5432;database=gis;user id=pipe;password=…` |
| SQL Server (geometry), SDE | `Server=db;Database=gis;Trusted_Connection=True` |
| Shape files | the folder, e.g. `D:\data\shapes` |
| GeoPackage | the file, e.g. `D:\data\gis.gpkg` |
| gView FDB (SQLite) | `Data Source=D:\data\grid.fdb;dsname=grid` |
| GeoJSON | the file or a URL, e.g. `D:\data\stops.geojson`; read only, always EPSG:4326, all fields text |
| GML | a GML file (2.1 to 3.2), e.g. `D:\data\parcels.gml`, or a folder of them; a schema (`.xsd`) next to it gives the field types, else the values do |
| WFS | the URL, e.g. `https://example.com/wfs`, or `url=https://example.com/wfs;user=pipe;password=…`; read only |
| KML | a `.kml` or `.kmz` file, e.g. `D:\data\stops.kmz`, or a folder of them; always EPSG:4326 |
| DXF | `path=D:\data\plan.dxf;srs=31256`, or a folder; a DXF has no coordinate system, `srs` gives it |

**GML** is read as a stream, also large files, GML 2.1, 3.1 and 3.2, several feature types in one file (each a feature class). Without a schema the field types are guessed from the first 1,000 features, like Write Features does. Coordinates in a URN srs such as `urn:ogc:def:crs:EPSG::4326` are northing first and turned around. New GML files are GML 3.2 (simple features) with their schema.

**WFS** speaks 2.0 first, else 1.1 or 1.0; the options of the connection string are `url`, `version` (`2.0.0`, `1.1.0`, `1.0.0`, or `auto`), `user` and `password` (Basic), `header` (e.g. `X-Api-Key: …`) and `pagesize`. A server that pages (WFS 2.0 *ImplementsResultPaging*) is read page by page, at most 10,000 features each. The bounding box and the *Where* of Read Features go to the server as a filter: comparisons, `AND`, `OR`, `NOT`, `LIKE`, `IN`, `BETWEEN` and `IS NULL`; anything else is an error instead of reading the whole feature type. A server that doesn't page and cuts the answer gives a warning.

**KML** and **KMZ** have the feature classes `points`, `lines` and `polygons`; a placemark with a mixed *MultiGeometry* is in each class it has parts of. The fields are `name`, `description`, `folder` (the folders around it, e.g. `Austria/Vienna`) and the extended data, typed by its *Schema* or by the values. New files get a *Schema* with the fields, and a field `folder` puts the features into folders.

**DXF** (ASCII, R12 and later; DWG and binary DXF aren't read) has the feature classes `points`, `lines`, `polygons` (closed polylines, circles, full ellipses), `texts` (TEXT and MTEXT with `text`, `height`, `rotation`) and `inserts` (block references with `block`, `rotation`, `scale_x`, `scale_y` and their attributes). All have `layer`, `color` (ACI, BYLAYER resolved through the layer), `linetype` and `handle`. Arcs and bulges become lines with a deviation of at most 0.5 % of the radius. Paper space and other entities (SPLINE, HATCH, DIMENSION, …) are skipped and counted. New files are DXF R2000: points, polylines and each ring of a polygon as a closed polyline, the layer from a field `layer` (else the feature class), the color from `color`.

For files that arrive during a run, e.g. by mail, no credential is needed: see [Files as source and target](#files-as-source-and-target).

The connection string is a secret field: it can come from a secret source (see [Secrets](secrets.md)).

Shape files can be read and added to, but gView can't change or remove features in them.

Data sources through GDAL/OGR (*Other* with the OGR plugin GUID) need the GDAL libraries as in gView itself: set `GVIEW_GDAL_PATH` for the Pipe process. Without it the log shows `GDAL 3.x Exception` at start; the other data sources work anyway.

## Schema changes

The node **Feature Class** lists and describes feature classes, creates, truncates and deletes them, and rebuilds their spatial index (see [Spatial index](#spatial-index-of-gview-feature-databases)). A Describe followed by a Create copies the structure of a feature class to another data source, e.g. to test Write Features against a copy.

To change the structure while copying, set **Additional fields** (an array such as `[{ "name": "status", "type": "text", "size": 20 }]`; types `boolean`, `smallInteger`, `integer`, `bigInteger`, `float`, `double`, `text`, `date`, `guid`, `binary`) and **Exclude fields** (comma-separated names) on Create. A field that is in the schema already is an error. The new fields stay empty; there are no default values.

Creating, replacing, truncating and deleting work only when **Allow schema changes** is on in the credential. It is off by default: switch it on for test databases, not for production data. Reading and writing single features with Read Features and Write Features don't need it.

The target decides details of the new feature class: its own id and geometry columns (e.g. `gid` and `the_geom` in PostGIS) and the case of names. The output of Create is the schema as it was created. A data source whose gView plugin can't create feature classes gives an error.

## Copy Feature Class

**Copy Feature Class** copies a feature class with its schema and features from one data source to the same or another. The features go from the source to the target inside gView, in batches, and never pass through the workflow as items, so it suits volumes far beyond what items are made for. The output is one item with `source`, `target`, `copied` and `seconds`.

- *Mode*: **Create** (stops if the target exists), **Append** (adds to an existing target; fields it doesn't have are left out) or **Replace** (deletes the target and creates it anew). Create and Replace need **Allow schema changes** in the credential of the target.
- *Where* and *Spatial filter* select the features to copy, as in Read Features. *Additional fields* and *Exclude fields* change the schema of the target as in Feature Class.
- The geometries are projected into the coordinate system of the target (*Target SRS*, else that of the source).
- Source and target must not be the same feature class of the same data source.
- Source and target can be files attached to the items, e.g. to turn a zipped shape file into a GeoPackage; see [Files as source and target](#files-as-source-and-target).

## Spatial index of gView feature databases

A feature class in a gView feature database (FDB) needs a spatial index, or map queries read all of its features. With the classic storage this is a BinaryTree2 with bounds and a depth (levels); with a native storage it is the database's own index (PostGIS GiST, SQL Server grid, SpatiaLite or GeoPackage R-Tree). The nodes create and keep it; other data sources keep their index themselves, and the settings below don't apply to them (a log warning says so when they are set).

- **Feature Class** (Create, Create if not exists) and **Copy Feature Class** (Create, Replace) define the index when the feature class is created. *Index bounds* are `[minx, miny, maxx, maxy]` in the coordinate system of the feature class; empty takes, in this order, the index of a gView FDB source with the same storage and coordinate system (Copy), the extent of the source (Copy, same coordinate system), the default of the dataset. *Index levels* 0 follow the number of features (about 500 per node, 8 to 30 levels, 62 on SQL Server). Without bounds a BinaryTree2 stays undefined until features are written.
- **Write Features** (Insert, Update, Upsert) and **Copy Feature Class** keep the index after writing, as *Spatial index* (Advanced) says. **Auto** rebuilds it when the feature class has none, e.g. one created without bounds or by an older version, or when new features lie outside its bounds; else only the extent of the feature class grows. **Always** rebuilds every time, **Never** only lets the extent grow. A feature outside the bounds still lands in the index, in its root node, which every query reads: many of them make queries slow.
- Operation **Rebuild spatial index** of **Feature Class** calculates the extent and places every feature anew, with *Index bounds* and *Index levels* or, when empty, from the data. Its output is `{ name, storage, seconds, bounds, levels }`. It needs no *Allow schema changes*.
- A rebuild reads all features of the feature class and shows its progress on the node. Don't use **Always** in workflows that write the same feature class at the same time: features written during a rebuild may be placed by the old index.
- **Create if not exists** leaves an existing feature class as it is, with or without index.

## Reading and writing

The feature class of Read Features, Write Features, Feature Class and Copy Feature Class (source and target) **suggests** the feature classes of the selected data source while you type; any other name can be entered too, e.g. one that a Create makes first. A name not in the list is marked *New*. If the list stays empty, the data source can't be reached from the Pipe server; check the credential. The nodes name themselves after feature class and operation, e.g. `BEN_DISSOLVED (Create if not exists)`, until you rename them.

**Read Features** has these options besides the filters:

- *Output*: **Features**, **Distinct values** (one item per combination of the *Fields*, without geometry, e.g. a list of feeders), **Count** (one item `{ featureClass, count }`), **Record set** (one item that stands for the features, read now into the temp folder of the run) or **Record set (read on demand)** (the same, read by every node that takes it; see [Record sets](#record-sets)).
- *Order by*: fields with `asc` or `desc`, e.g. `voltage desc, line_id`; *Offset* with *Limit* reads page by page. Not every data source sorts or skips: shape files don't.
- *Filter geometry* is a GeoJSON geometry or feature, or a bounding box `[minx, miny, maxx, maxy]`.

**Write Features** has these options:

- *Write fields* limits the fields written (comma-separated, e.g. `status`); other properties of the item stay out. *Write geometry* is **If present**, **Never** (only attributes) or **Always** (an item without geometry can't be written). *Key field* names the field that identifies a feature, with its value in the item's properties; empty, `id` or the id field of the feature class (e.g. `FDB_OID`) uses the object id in the item's `id`, which Read Features sets, so features read and changed in the workflow are updated by their object id. An update changes nothing it doesn't get: with `status` and no geometry only that field changes.
- *Field mapping* renames properties on the way: field of the feature class → property of the item. *Unknown properties* ignores properties the feature class has no field for (the log names them once per run) or makes them an error.
- *On error*: **Stop** fails the node at the first item that can't be written; batches written before stay written, because gView has no transaction across calls. **Skip item** gives the node an **Error** output with the items that failed and `error.message`, and writes the others; a batch that fails is written again item by item.
- Mode **Update where** needs no items: it sets fixed *Values* (field → value, e.g. `SOURCE_CLASS` → `999`) on every feature of the *Where* clause (e.g. `SOURCE_CLASS IS NULL`; empty: all features). It runs inside gView in batches and outputs one item with `updated`, the number of features. Use it for a default before a workflow writes the computed values, e.g. lines that no feeder reaches (see [Network trace](#network-trace)).

To **keep a feature class in step** with another one, read both (as record sets for many features, in the same coordinate system) into [Compare Datasets](../user-guide/data.md#compare-datasets): the target into *Old*, the source into *New*, matched by a key such as `line_id`. Then write Added with **Insert**, Changed with **Update** and Deleted with **Delete**. For the update set *Key field* to that key, not the object id: changed features come from the source and carry its object ids. Deleted features come from the target, so Delete finds them by their object id.

## Files as source and target

Read Features, Write Features and Copy Feature Class also work on **files that travel with the items**, e.g. a zipped shape file from the [Email Trigger](../user-guide/triggers.md#email-trigger), a GeoPackage from SFTP or an upload in the portal. No folder on the server and no credential is needed.

- **Source File** (Read Features, Copy Feature Class) reads the attachment *Attachment* (`data` by default) of every input item, one after the other. *Feature class* may stay empty when the file has one feature class; with several, the error lists them. Copy makes one copy per input item.
- **Target File** (Write Features, Copy Feature Class) makes a **new file** and attaches it as `data` to the output item, under *File name* (e.g. `stops.gpkg`, expressions allowed); empty takes the feature class as GeoPackage. Write Features gives one item `{ featureClass, written, failed, fileName }`, Copy its usual item with `fileName`. A new file starts empty: Write Features writes it with **Insert**, Copy with **Create** or **Replace**.
- Write Features makes the feature class of the new file from the items: the geometry type of the geometries (points and multipoints become multipoints, other mixes are an error: split them first, e.g. with Switch on `$json.geometry.type`), the `srs` of the items (or *Item SRS*) and one field per property. With a record set the text and date fields of the set stay; the other types are guessed from the first 1,000 features: whole numbers as integer or big integer, other numbers as double, `true`/`false` as boolean, the rest as text of the longest length seen. *Schema* (Advanced) takes a schema as Describe of Feature Class gives it and wins over the guess, e.g. to keep a code `007` as text. Copy takes the schema of its source.

The format comes from the extension of the file name, or from *Format* (Advanced):

| Extension | Format | Read | Write |
|---|---|---|---|
| `.gpkg` | GeoPackage | yes | yes |
| `.fdb` | gView FDB (SQLite) | yes | yes |
| `.zip` with `.shp` | shape files, each `.shp` a feature class | yes | yes, as a ZIP with `.shp`, `.shx`, `.dbf` |
| `.geojson`, `.json` | GeoJSON (EPSG:4326, all fields text) | yes | no: the items are GeoJSON already, use Convert to File |
| `.gml`, `.xml` | GML, with or without its `.xsd` | yes, also in a ZIP with the `.xsd` | yes, as a ZIP with `.gml` and `.xsd` |
| `.kml`, `.kmz` | KML (EPSG:4326) | yes | yes, as `.kml`, or `.kmz` when the file name ends in `.kmz` |
| `.dxf` | DXF (ASCII) | yes, with *File SRS* | yes, as DXF R2000 |

A file without a coordinate system, e.g. a DXF, gets one from *File SRS* (Advanced), e.g. `31256`; 0 leaves it as the file says.

A ZIP is unpacked first: with `.shp` files it is a shape folder, with exactly one `.gpkg`, `.fdb`, `.geojson`, `.gml`, `.kml`, `.kmz` or `.dxf` it is that file. Entries outside the archive (`..`, absolute paths) are refused, and so is an archive that unpacks to more than 4 GB or 10,000 entries.

The plugin writes the files into a folder of its own in the temp folder of the system, `gview-pipe-gis/<execution>/<guid>`, and deletes it when the node ends, also when it fails; folders older than a day are deleted when the plugin starts. *Output* **Record set (read on demand)** is not offered for a file, because it is gone when the node ends; **Record set** reads it now.

A **format conversion** needs no data source at all, e.g. a GeoJSON from an API into a GeoPackage:

1. **Read File** (or HTTP Request) with the GeoJSON as attachment `data`.
2. **Copy Feature Class**: *Source* File, *Target* File, *Target file name* `stops.gpkg`.
3. **Write File** (or Send Email, SFTP) with the attachment `data`.

The GeoJSON dataset of gView has text fields only, and Copy takes the schema of its source. To keep numbers, take the features as items from the JSON itself (e.g. HTTP Request and Split Out on `features`) and write them with Write Features (*Target* File), which guesses the types from the values.

## Spatial operations

**Geometry** changes each item (buffer, offset curve, smooth, point at distance, centroid, hull, simplify, make valid, densify, remove holes, reproject, bounding box, snap to grid, area, length and vertex count) or splits it into its parts, vertices or grid cells, **Spatial Aggregate** computes from all items together (dissolve by fields with aggregates, union, Voronoi, Delaunay, hulls, line merge, polygonize, node lines, snap together, overlay areas), and **Spatial Join** combines the items of its inputs `main` and `overlay` (intersect, clip, difference, cut, join of properties, locate along line, snap). They need no data source: they work on the GeoJSON items, e.g. the output of Read Features, or on [record sets](#record-sets).

- They compute in the coordinates of the items. Buffers, areas, lengths and distances need a projected coordinate system in meters: items with a geographic `srs` such as 4326 are refused. Read them with a *Target SRS* such as 31256, or project them with *Reproject* (see [Converting, projecting and checking](#converting-projecting-and-checking)).
- Items with different `srs` in one node are an error; nothing is projected silently.
- An empty result, e.g. the clip of a line outside the overlay, drops the item unless *Keep empty results* is on.
- Dissolve's *Aggregates* map an output property to a function: `count`, `sum(length)`, `min(…)`, `max(…)`, `avg(…)`, `first(…)`, `list(…)`. The functions read the properties of the items; `id` stands for the object id of the item (e.g. `min(id)`, `list(id)`) when it has no property of that name. Use `count` without a field to count the features of a group.
- *Offset curve* moves a line, or the rings of a polygon, to the side: a positive *Distance* is left of the direction of the line, a negative one right. *Point at distance* gives the point at a distance from the start of a line or at a fraction of its length, optionally beside the line (*Side offset*, positive left). *Smooth* cuts the corners (Chaikin); every iteration doubles the vertices.
- *Polygonize* builds one polygon per area the lines enclose; lines that enclose nothing give no polygon.
- *Split parts* makes one item per part: a polygon of several parts one per part with its holes, a line of several paths one per path, a multipoint one per point; the properties go with every part. *Min area* drops smaller polygon parts (slivers), *Property* numbers the parts. *Remove holes* fills holes smaller than *Min area*, or all with 0.
- For a layer to show at every scale, e.g. forests from the land use of a cadastre: Read Features (record set) → Spatial Aggregate (Dissolve, Group by landuse) → Geometry (Split parts, Min area 1) → Geometry (Remove holes, e.g. 500) → Geometry (Simplify, *Preserve topology*) → Write Features; for small scales the same with a larger tolerance and Min area into a feature class of its own.
- *Voronoi* cells can be cut to a *Clip geometry*, a polygon or a bounding box `[minx, miny, maxx, maxy]` in the `srs` of the items.
- *Cut* splits the polygons or lines of `main` along the lines of `overlay`, one item per piece with the properties of its main feature. *Locate along line* finds the nearest overlay line of each main point and adds `position` (distance from the start of the line), `fraction`, `offset` (positive left of the line) and `distance`, with the *Prefix*; the point can snap to the line (*Point on the line*), and *Locate max distance* limits the search.
- 3D coordinates (Z) are not supported: items are 2D.

### Relations of Join

*Relation* says when a feature of `overlay` belongs to a feature of `main`. The relations follow the OGC simple features:

| Relation | Matches when | Example |
|---|---|---|
| Intersects | the geometries share any point | lines in a district |
| Within | main lies inside overlay, not on its boundary | stations in their district |
| Contains | main contains overlay | districts with their stations |
| Touches | the boundaries meet, the interiors don't | parcels next to a road parcel |
| Crosses | a line runs through the other geometry | lines that cross a district boundary |
| Overlaps | both have a part the other hasn't, of the same dimension | planning zones that overlap partly |
| Equals | the same point set, whatever the order of vertices or the start of a ring | unchanged features of two deliveries |
| Covers | like Contains, but a point on the boundary counts | parcels and the connections ending on their line |
| Covered by | like Within, but a point on the boundary counts | a house connection that ends exactly on the parcel line |
| Nearest | the nearest overlay features | the two nearest hydrants of each house |

- Equals is exact. For data that differs in the last digits, put Geometry with *Snap to grid* in front of both inputs.
- *Unmatched* says what happens to main features without a partner: **Keep** (in Main without overlay properties), **Drop**, or **Output**, an output **Unmatched** of its own, e.g. the house connections that touch no main. It applies to Join and Locate along line. There is no relation Disjoint: its pairs would be almost every pair; Unmatched answers the actual question.
- *Nearest* gives *Count* matches (1 by default), one item each with `<prefix>distance` and `<prefix>rank` (1 is the nearest); equal distances keep the order of the overlay. *Max distance* needs a projected srs; without it, Nearest also works in EPSG:4326, but the distance is then in degrees. *First match only* doesn't apply to Nearest.
- Workflows saved with *Keep unmatched* are migrated: on becomes Keep, off Drop.

### Snapping and noding

Data from surveys and conversions rarely fits together exactly. Tolerances are in units of the srs and need a projected srs. Snapping never adds or removes features, and it never moves the overlay; a geometry that becomes invalid stays in the output, so put Validate Geometry behind it.

- **Snap** (Spatial Join) moves the main geometries onto the overlay within *Tolerance*. *Snap to* **Vertices** moves vertices onto the overlay and inserts overlay vertices into nearby segments, e.g. the parcels of a new survey onto the existing ones. **Ends** moves only the loose ends of lines, e.g. connection lines onto the mains; *Ends* chooses **Nearest** (to the nearest point), **Extend** (the last segment is extended up to the target) or **Extend or nearest**. `<prefix>snapped` says whether the geometry moved.
- **Cut** (Spatial Join) also takes points in `overlay`: lines are split at the points that lie on them within *Tolerance*, e.g. mains at their valves.
- **Snap together** (Spatial Aggregate) snaps the features of one input among each other, in input order: each snaps to those before it, so the result depends only on the order.
- **Node lines** (Spatial Aggregate) splits each line where another line of the input crosses it or ends on it, one item per piece with `part` (from 1, in the direction of the line). Lines that meet only at their ends stay whole; polygons and points go through unchanged. *Tolerance* (0 by default) first moves loose ends that stop short of another line onto it. Self-crossings of one line are not split, and collinear parts that two lines share stay in both.
- **Snap to grid** (Geometry) rounds the coordinates to multiples of *Grid size*, e.g. 0.01 for centimetres, and removes parts that collapse. It needs no projected srs.

A network for Network Trace from lines that were drawn without nodes: `Read Features (lines)` → `Spatial Aggregate (Node lines, Tolerance 0.05)` → `Validate Geometry` → `Write Features (Target File)` or `Network Trace`.

### Overlay of all areas

**Overlay areas** (Spatial Aggregate) lays all polygons of the input on top of each other: every piece of the plane that a different set of polygons covers becomes one feature. Two zones that overlap give three pieces: zone A only, A and B, B only.

| Property | Value |
|---|---|
| `overlaps` | how many polygons cover the piece |
| `ids` | their item ids, in input order |
| `sources` | with *Properties* **List** (default): `[{ "id": 1, "properties": { "zone": "residential" } }, …]`, the polygons above the piece |

- *Properties* **First** puts the properties of the first polygon above the piece into it, flat, e.g. after sorting by priority; **None** leaves only `overlaps` and `ids`.
- *Gaps* also gives the areas enclosed by the polygons but covered by none, with `overlaps` 0 and the ids of the polygons around them in `ids`. A hole that no other polygon fills counts too.
- To overlay several layers, merge them in front with a property that names the layer; it comes along in `sources`.
- *Group by* overlays each group by itself, e.g. per cadastral district; the group values come first in the properties. Lines and points are left out, with a warning.
- *Grid size* (Advanced, e.g. 0.001) is the grid the borders are noded on, so borders that differ in the last digits give no slivers. Pieces are never dropped by size.
- All polygons of a group are in memory; a group with more than *Max features* (Advanced, default 200,000) fails before the overlay. Overlay large data per group.
- Point on area and line on area need no overlay: Spatial Join with Join (Within) and Intersect do them.

Conflicts of planning zones: `Read Features (zones)` → `Spatial Aggregate (Overlay areas)` → `If (overlaps > 1)` → `Write Features` of a conflict layer.

## Converting, projecting and checking

Data from a CSV or Excel file, a SQL table or an API has no geometry yet, and some targets want none. **Geometry Fields** converts between geometry and plain fields, **Geometry** projects, and **Validate Geometry** tells which geometries are broken and why. All three work on items and on [record sets](#record-sets).

**Geometry Fields** has these operations:

- **Point from X/Y** makes a point from *X field* and *Y field*, e.g. `lon` and `lat`; *Srs* is the EPSG code of the coordinates, e.g. 4326. Numbers are read with a decimal point; a decimal comma is accepted when the text has no point, as in many CSV files from Excel.
- **From WKT** and **From WKB** read the geometry from a *Field* (WKB as hex or Base64, as SQL tools give it). EWKT (`SRID=31256;POLYGON (…)`) and EWKB with an SRID set the `srs`; otherwise *Srs* does, or the `srs` the item has.
- **To X/Y**, **To WKT** and **To WKB (hex)** write the geometry into fields. To X/Y needs points: put a Geometry node with *Centroid* or *Point on surface* in front for other geometries.
- A plain row becomes a feature with the row as its properties. The To operations go the other way with *Flatten* (on by default): the properties become the item, so Convert to File or the SQL node see plain columns. *Keep geometry* keeps the geometry beside the new fields, *Remove source fields* drops the X/Y, WKT or WKB fields after reading them.
- An empty value gives a feature without geometry; the row is not dropped. A value that is neither a number nor WKT fails the item by the error setting of the node, with the value and the row in the message.

**Geometry** has these operations for it:

- **Reproject** projects into *Target srs* (an EPSG code, e.g. 4326) and sets the `srs` of the item. The source is the `srs` of the item; *Source srs* (Advanced) is only for items without one, e.g. from Geometry Fields without *Srs*. An item with neither fails, because a guess would move it to the wrong place. The projection is that of gView, the same as the *Target SRS* of Read Features. The map of the data inspector uses the same projection: with this plugin installed it draws items in any EPSG code gView knows.
- *Source grid* and *Target grid* (Advanced) choose a datum grid shift for the source or the target, e.g. `AT_GIS_GRID.gsb` for MGI to ETRS89, which is accurate to the centimetre. The list offers the `.gsb` files that gView finds in its `PROJ_LIB` folder; to use another grid, put its file there and restart Pipe. Empty keeps the datum of the gView definition of the srs.
- **Bounding box** replaces the geometry with the rectangle around it, e.g. as a *Filter geometry* of Read Features; a single point stays a point, and an extent without width or height becomes a line.
- **Vertices** makes one point per vertex, with `vertex` (from 1) and `part` (each path and each ring counts as a part); *Property* is a prefix for both, e.g. `p_` gives `p_vertex` and `p_part`. The closing point of a ring is left out. **Vertex count** writes the number of vertices into *Property* (`vertex_count` by default).
- **Grid** covers each geometry with cells of *Cell size*, **Rectangle** or **Hexagon** (pointed tops), one item per cell with `row`, `col` and the properties of the item. Rows and columns are counted from the origin of the srs, so the grids of neighbouring districts fit together. *Only intersecting cells* (on by default) keeps only the cells that touch the geometry; *Max cells* (Advanced, default 100,000) stops a cell size that is too small. Grid needs a projected srs; for one grid over many items, unite them first with Spatial Aggregate.

**Validate Geometry** sends the valid items to **Valid** and the others to **Invalid**, with the reason in *Reason property* (`invalid_reason` by default), e.g. `SelfIntersection at 512301.2 5401200.7`.

- *Issue points* makes one item per issue instead, with the point where it is: write them into an error layer to see the errors on a map.
- *Require geometry* (on by default) counts an item without geometry as invalid (`NoGeometry`).
- *Duplicate vertices* and *Min segment length* (Advanced) add checks that are valid for the OGC but trouble a network or a CAD export: `DuplicateVertex` and `ShortSegment`. Min segment length needs a projected srs.
- Validate only reports. To repair, put Geometry with *Make valid* in front of it or behind Invalid, and check again.

A CSV of shafts with GPS coordinates into a gView feature class: `Extract from File (CSV)` → `Geometry Fields (Point from X/Y, lon/lat, 4326)` → `Geometry (Reproject, 31256)` → `Validate Geometry` → `Write Features`. A check of a feature class: `Read Features (Record set)` → `Validate Geometry (Issue points)` → Invalid into `Write Features` of an error layer.

## Checking topology

Validate Geometry checks each feature by itself. **Check Topology** checks the features of one input against each other: the faults that lie *between* features. Switch on the rules you rely on; each is off by default.

| Rule | Geometry | Finds | Issue geometry |
|---|---|---|---|
| *Overlaps* | polygons | areas covered by more than one polygon | the overlap |
| *Gaps* | polygons | areas enclosed by the polygons but covered by none | the gap |
| *Dangles* | lines | ends that touch no other line | the end point |
| *Undershoots* | lines | dangles within *Tolerance* of another line, e.g. 3 cm short of the main | the line from the end to the nearest point |
| *Overshoots* | lines | ends that run less than *Tolerance* past the last line they cross | the piece beyond |
| *Missing nodes* | lines | lines that cross, or a line that ends on another one, without a vertex of both there | the point |
| *Overlapping lines* | lines | parts that two lines share | the shared part |
| *Pseudo nodes* | lines | a point where exactly two line ends meet and nothing else | the point |
| *Duplicates* | all | features with an equal geometry; with *Tolerance* after rounding to it | the geometry |

The outputs:

- **Valid**: the features without an issue, as they came in.
- **Invalid**: the features with at least one issue, with the rules they break in *Issues property* (`topology_issues` by default), e.g. `["Overlaps", "Dangles"]`.
- **Issues**: one item per issue, the issue geometry with `rule`, `ids` (the features involved) and `area` or `length`. An issue between two features is one issue with both ids. Write it into an error layer, or look at it in the data inspector.

```json
{ "type": "Feature", "geometry": { "type": "LineString", "coordinates": [[5, 0.03], [5, 0]] },
  "properties": { "rule": "Undershoots", "ids": [1, 2], "length": 0.03 }, "srs": 31256 }
```

- *Tolerance* is in units of the srs and needs a projected srs, e.g. 0.05 for 5 cm. Undershoots and Overshoots need it.
- The input **End points** takes features at which a line may end, e.g. cabinets, buildings or end devices: a line ending there (within *Tolerance*) is no dangle, and a feature there explains a pseudo node, e.g. a valve between two pipe sections.
- *Min area* (Advanced) ignores smaller overlaps and gaps, e.g. 0.01 m² of rounding noise; *Grid size* (Advanced) is the grid of the overlay behind Overlaps and Gaps. Gaps are only enclosed areas: whether the polygons fill a municipality is Spatial Join *Difference* of the municipality and the dissolved polygons.
- Rules between two layers, such as "every valve lies on a main", are Spatial Join with *Covered by* and *Unmatched* **Output**.
- All features are in memory, record sets too (sets in give sets out). *Max issues* (Advanced, default 100,000) stops a run on data that is broken through and through.
- Check Topology never changes geometry. To repair: Snap and Snap together for undershoots and gaps, Node lines for missing nodes, Line merge for pseudo nodes, Overlay areas with an If and Dissolve to give an overlap to one polygon. Check again afterwards.

A network before the build: `Read Features (lines)` → `Check Topology (Dangles, Undershoots, Missing nodes, Tolerance 0.05; End points: the house connections)` → Issues into `Write Features` of an error layer, Valid → `Network Trace` or the build in gView.

## Network trace

**Network Trace** searches a network built with gView GIS (in Carto, the server administration or with gView.Cmd). The search runs inside gView, so networks of millions of edges never pass through the workflow; only the result goes on as items. Pipe doesn't build networks: build again in gView when the data has changed.

Create a credential of the type **gView Network** with the folder of the built network on the Pipe machine, the one holding `network.json`, e.g. `D:\gview\maps\grid.network`.

Operation **Feeders** labels every line with the source and the branch it hangs on, e.g. to colour a low voltage network by transformer and connector. The examples use a network whose types are named `[tier,kind,*]`:

| Parameter | Example |
|---|---|
| *Sources* | `[MediumVoltage,Transformer,*]`: the transformers; empty takes the sources of the tier |
| *Branches* | `[LowVoltage,Connector,*]`: the edges at a transformer that start a branch |
| *Tier* | `LowVoltage` |
| *Output types* | `[LowVoltage,Line,*]`: the edges that become items; empty: all but the branches |

The search starts at the far end of each connector and stops at the transformers, so the connectors of one transformer stay apart. Each item is one line:

```json
{ "type": "Feature", "id": 88, "geometry": null,
  "properties": { "layer": "Grid/Line", "oid": 88, "type": "LowVoltage.Line.Cable", "kind": "Edge",
                  "source": "Grid/Transformer#4711", "sourceOid": 4711, "branch": "Grid/Connector#123", "branchOid": 123,
                  "cost": 41.5, "length": 63.2, "parts": 2 }, "srs": 31256 }
```

- `id` is the object id of the line, as with Read Features, so **Write Features** (mode Update, no key field) updates the line feature class by it.
- `kind` is **Edge** for a line on exactly one branch, **Multiple** for a line reached from more than one branch (a closed ring, double supply or a data error) and **Open** for an open line (see below). For Multiple, `source` and `branch` list all of them, cheapest first; `sourceOid`, `branchOid` and `cost` are those of the cheapest.
- `cost` is the length (or the *Weight*) from the transformer to the near end of the line; `length` is the length of the line.
- A line split at nodes in the network is one item (`parts` counts the pieces); *Group parts* off gives one item per piece with `part`.
- *Open lines* adds the lines that hang on a reached node but that no branch went along, typically switched off at the separation point of a ring: kind Open, with the ends that were reached in `source` and `branch`. Lines that aren't connected in the network at all, e.g. by a data error, get no item: no branch reaches them.

**Output fields** write what the feature class needs straight into the item, without a Code or Set node. A field whose name is empty isn't written.

| Parameter | Value |
|---|---|
| *Source id field*, *Branch id field* | the object id of the transformer and of the connector; for Multiple and Open the cheapest |
| *Source ids field*, *Branch ids field* | all object ids as text, comma separated and cheapest first, e.g. `4711,4712` and `2,3` for Multiple; one id for Edge |
| *Kind field* | `Edge`, `Multiple` or `Open` |
| *Source class field*, *Branch class field* | a class from 0 to *Classes*−1 derived from the object id (id modulo *Classes*), the same in every run: for a renderer with a fixed number of colours. Neighbouring branches may get the same class |
| *Multiple class* | the class of both class fields for kind Multiple, e.g. `997`, to show rings and double supply on the map; empty: the class of the cheapest branch |
| *Open class* | the class of both class fields for kind Open, default `998` |
| *Only the output fields* | the items keep only `id` and these fields: connect **Write Features** (mode Update, no key field) directly |

This is much faster than a Code or Set node over hundreds of thousands of lines, and a Code node in *Once for all items* needs a lot of memory and time there (see [Many items](../user-guide/expressions.md#many-items)). Lines that no branch reaches get no item: to give them a value, put a **Write Features** in mode **Update where** first, e.g. `SOURCE_CLASS` → `999` for all lines.

Operation **Feeders of the input items** does the same, but the sources are the input items, e.g. the transformers of one area read with Read Features. *Node* says which network node an item is, as Layer#OID with an expression: `Transformer#{{ $json.id }}` for items read from the transformer layer (the item id is the object id), or `{{ $json.properties.node }}` when a property holds the reference. For a test with one transformer you need no items: use **Feeders** with *Sources* `Transformer#4711`.

Operation **Trace from the input items** runs one trace per input item from its *Node*, e.g. `CableBox#{{ $json.id }}`, and adds `start` to each item. With a tier it stops at the sources of the tier. Items whose node is not in the network are skipped with a warning in the log.

*Block*, *Unblock*, *Disable*, *Filter*, *Weight* and *Max cost* change the search as in gView: e.g. *Disable* `Line#4576` switches a line off for this run. The node fails if the result has more than *Max items* (default 100,000) items, instead of cutting it: split the run with *Feeders of the input items* or raise the limit.

## Raster values and heights

**Raster Value** reads a raster for each feature: the terrain height of a shaft, the height profile of a planned pipe, the share of sealed ground in a parcel from a land cover raster. The rasters are read with RasterNet, as gView reads them: GeoTIFF (also Cloud Optimized GeoTIFF over HTTP), ArcInfo binary and ASCII grids, ESRI `.hdr`, XYZ, SRTM `.hgt` and images with a world file.

Create a credential of the type **Raster**:

| Field | Example |
|---|---|
| *Path* | a file `D:\data\dem.tif`, a folder of tiles `D:\data\dem`, or the URL of a Cloud Optimized GeoTIFF |
| *Pattern* | for a folder: the files that are tiles, subfolders included, default `*.tif`, e.g. `*.asc` |
| *Srs* | the EPSG code of a raster that doesn't say its own (no GeoTIFF keys, no `.prj`), e.g. `31256` |
| *Band* | the band, from 1; default 1 |
| *No data* | the value of cells without data when the file doesn't declare it, e.g. `-9999` |

A **folder of tiles**, e.g. a DEM in 1 km × 1 km tiles, is one raster to the node. The headers of the tiles are read once and kept in memory, again only for files whose size or time changed. A point is read from the tile it falls in; at the seam between two tiles the interpolation takes the cells of the neighbour. The tiles must share srs and cell size: a tile that doesn't, or one that can't be read, is left out with a warning in the log that names it.

With *Source* **File** the raster is an attachment of the input item instead (*Attachment*, default `data`), e.g. a GeoTIFF uploaded with a form; *File SRS*, *Band* and *No data* (Advanced) are those of the credential.

*Operation*:

- **Value at point** (default): the value under each point into *Property* (default `value`), e.g. `height`. A multipoint gets an array; a line or polygon the value at its point on surface.
- **Line profile**: the line is sampled every *Step* (in units of the items' srs, default the cell size of the raster) and at its vertices. *Property* gets an object:

    ```json
    "height": { "min": 410.1, "max": 411.4, "mean": 410.7, "start": 410.6, "end": 410.1, "ascent": 0.8, "descent": 1.3 }
    ```

    `ascent` and `descent` are the sums of the rises and falls from sample to sample. *Profile* adds the samples: **Array** puts `profile: [[distance, value], …]` into the object, e.g. for a chart in a report; **Items** gives one point item per sample instead of the line, with `distance` and the value, e.g. to find the lowest points with Sort and Limit. A profile needs a projected srs.
- **Zonal statistics**: for each polygon the cells whose centre lies inside (holes left out): `count`, `min`, `max`, `mean`, `sum` and `nodata` (cells without a value). *Classes* adds count and share per value, for land cover and other class rasters:

    ```json
    "cover": { "count": 16, "min": 1, "max": 2, "mean": 1.25, "sum": 20, "nodata": 0,
               "classes": { "1": { "count": 12, "share": 0.75 }, "2": { "count": 4, "share": 0.25 } } }
    ```

    *Max cells* (Advanced, default 10,000,000 per polygon) fails before reading, so a polygon over a whole country doesn't read a national DEM.

*Interpolation* is **Bilinear** (default: between the four nearest cell centres, right for heights) or **Nearest** (the cell under the point, as gView's Identify; right for class rasters). Zonal statistics always counts whole cells.

- No data gives `null`, never the no-data number; at the edge of the data, bilinear interpolation weights only the cells that have a value.
- A point outside the raster gives `null` too; the item isn't dropped, and the log counts such points.
- Items in another srs than the raster are projected into the raster's srs point by point; the geometry of the items doesn't change.
- Items and record sets: the node works feature by feature and keeps only the cells read in memory.
- Raster Value doesn't drape lines onto the terrain as Z coordinates: items are 2D. The profile gives the heights.

Recipes:

- Heights of shafts: `Read Features (shafts)` → `Raster Value (DEM, Property height)` → `Write Features (Update, field HEIGHT from height)`.
- Profile of a planned pipe: `Raster Value (Line profile, Step 1, Profile Array)` → a report or a mail with `height.min`, `height.max` and the profile as a chart.
- Sealed ground per parcel: `Read Features (parcels)` → `Raster Value (land cover, Zonal statistics, Property cover, Classes)` → `Write Features`. The share of class 1 is `cover.classes["1"].share`; a parcel without such cells has no entry for it.

## Maps and tile caches

**Render Map** and **Seed Tile Cache** don't draw anything in Pipe: they ask a **gView Server** over HTTP. The map services, their symbols and their tile caches stay on the server, and a map from Pipe looks the same as the one the users see.

Create a credential of the type **gView Server**:

| Field | Example |
|---|---|
| *URL* | `https://maps.example.com/gview-server`, the address of the server without a service |
| *Client id*, *Client secret* | a client of gView Server; the secret may be a reference such as `secret:env/GVIEW_SERVER_SECRET`. Empty for services without access rules |
| *Timeout (s)* | seconds a request may take, default 300; rendering a bundle of a compact cache takes long |

Pipe gets a token from the GeoJSON service of the server with the client id and secret, keeps it until shortly before it expires and gets a new one after a 401. The token and the secret are never logged or written into items. There is no test button: a wrong URL or secret shows in the error of the first run.

### Render Map

**Render Map** attaches a map to the items, by default under the binary property `map`, ready for Send Email, Write File or the portal.

| Parameter | Example |
|---|---|
| *Service* | `cadastre` or `folder/parcels`; *Layers* `0,3,7` (ids, empty: the layers visible in the service) |
| *Extent* | **Per item** (one map around each geometry, e.g. one plan per parcel), **All items** (one map around all) or **Fixed box** (*Bbox* `-30000,200000,-20000,210000` with *Srs*) |
| *Margin (%)*, *Point scale* | space around the geometries, default 10 %; a point is shown at 1:*Point scale*, default 1:1000 |
| *Srs* | the EPSG code of the map, default the `srs` of the items; other items are projected to it |
| *Width*, *Height*, *Dpi* | pixels, default 1200 × 800 at 96 dpi; 150 dpi for print |
| *Format* | **PNG** (*Transparent*), **JPEG** or **PDF**: one page with the map as JPEG and an optional *Title* above, e.g. `Parcel {{ $json.properties.number }}` |
| *Highlight* | **Geometries** (default: the geometries of the items are drawn on top), **Object ids** (*Highlight layer* `3`, *Object id* `{{ $json.id }}`: features of the service, with the symbol of the server) or **None** |
| *Layer filters* (Advanced) | one where clause per layer and line, e.g. `5=STATUS='open'` |
| *File name* (Advanced) | without extension, e.g. `parcel-{{ $json.id }}`; default `map-1`, `map-2` … |

With *Per item* every item goes on with its map; an item without geometry goes on without one, with a warning in the log. *All items* and *Fixed box* give one item `{ "count": 2, "fileName": "map-1.png" }` with the map.

At most 1,000 geometries with 100,000 vertices together are highlighted in one map; more fail before the request. Simplify them with **Geometry** or highlight object ids. Highlighting geometries needs a gView Server with ADR 0013 of gView GIS; object ids work with older servers too.

### Seed Tile Cache

**Seed Tile Cache** renders or refreshes the tiles of a tile cache of the server, e.g. after maintenance of the parcels: `Read Features` (the parcels changed today, or *Changed* and *Added* of Compare Datasets) → `Seed Tile Cache`.

| Parameter | Example |
|---|---|
| *Service*, *Srs* | the service with the cache, e.g. `cadastre`, and the EPSG code of the cache (default: its first) |
| *Orientation*, *Cache format*, *Image format* | upper left (compact caches always), **Compact** bundles or **Explicit** tiles, PNG or JPEG (Default: PNG if the cache has it) |
| *Min scale*, *Max scale* | the scales to seed, e.g. `500` to `10000`; empty: all |
| *Area* | **Items** (the tiles the geometries touch, plus *Margin* tiles around, default 1, for symbols and labels over the edge), **Bbox** or **Whole cache** |
| *Action* | **Refresh** (default: drop the tiles and render them again), **Render missing** (only tiles not cached yet) or **Invalidate only** (drop them; a service that renders on the fly draws them when they are asked for) |
| *Parallel requests*, *Max tiles* (Advanced) | requests at the same time, default 2; more tiles than *Max tiles* (default 100,000) fail before the first request |

A compact cache keeps 128 × 128 tiles in one bundle and drops a bundle as a whole: *Refresh* renders the whole bundle again, *Render missing* only the tiles touched. A bundle that the server is rendering right now counts as `busy` and is left to it. The node gives one item:

```json
{ "service": "cadastre", "srs": 31256, "action": "refresh", "cacheFormat": "compact", "scales": [10000, 5000, 2500, 1000, 500],
  "tiles": 21, "rendered": 5, "renderedUnit": "bundle", "invalidated": 5, "busy": 0, "failed": 0, "seconds": 84.2 }
```

A failed request fails the node after the others are done, with the first errors in the message.

Dropping tiles needs gView Server with ADR 0013 of gView GIS and the access type **TileCache** for the client on the service (or its folder), set in the security settings of the server like *Map* and *Query*. The server refuses it for anonymous users, also on services without access rules. *Render missing* needs neither.

## Features as items

One item is one feature:

```json
{ "type": "Feature", "id": 101, "geometry": { "type": "LineString", "coordinates": [[-68210.5, 214033.2], [-68180.1, 214051.9]] },
  "properties": { "line_id": "L-1", "voltage": 400 }, "srs": 31256 }
```

- `id` is the object id of the feature.
- The geometry stays in the coordinate system of the source; `srs` is its EPSG code (empty when gView doesn't know it). Unlike plain GeoJSON it isn't converted to WGS 84 unless *Target SRS* asks for it.
- Dates become ISO text; binary fields are left out.

Pipe keeps items in memory. As items, read some ten thousand features per run, not millions; for more use record sets.

## Record sets

A **[record set](../user-guide/expressions.md#record-sets)** is one item that stands for many records, so that millions of them never become items. Read Features gives one with *Output* **Record set (read on demand)**:

```json
{ "type": "RecordSet", "source": "query", "provider": "gis", "query": { … }, "signature": "…", "fields": [ … ], "featureClass": "parcel_uses", "srs": 31256 }
```

It reads nothing yet. **Spatial Aggregate**, **Geometry**, **Spatial Join** (`main` and `overlay`) and **Write Features** take a set instead of items and read its features one by one while they run, and so do **Filter**, **If**, **Switch**, **Set** and **Limit**; a set in gives a set out, now with the features in a file of the run:

```json
{ "type": "RecordSet", "source": "file", "count": 14, "srs": 31256, "bbox": [-105211.4, 158032.9, 32115.0, 270114.6], "fields": [ … ], "preview": [ … ] }
```

Each feature is the record `{ type: "Feature", id, properties, srs }` with its geometry beside it in a compact form (WKB, the binary field `geometry`). An expression sees the feature as before, e.g. `{{ $json.properties.landuse }}`; `{{ $json.geometry }}` gives the geometry as GeoJSON, and `{{ $set.srs }}` the set. The **Run** tab shows a set with its count and its first records.

A dissolve of the forests of a cadastre looks like this:

`Read Features (Output Record set (read on demand))` → `Filter (landuse is forest)` → `Spatial Aggregate (Dissolve)` → `Write Features (Insert)`

- Every node that takes a set read on demand reads the data source again: two nodes behind one Read Features read it twice. *Output* **Record set** reads the features once into the temp folder of the run, as does the node **Record Set** with *Cache* behind any set.
- *To items* of Record Set turns a set into GeoJSON items, e.g. for Code or with *Limit* `100` to look at the first features in the editor. *From items* with the binary field `geometry` of type `wkb` turns items into a set.
- The GIS nodes also take sets of other nodes, e.g. rows of the SQL node: the fields become the properties, the geometry is a binary field of type `wkb`.
- A port takes items or sets, not both. Several sets on one port are read one after the other.
- Workflows with the former *Feature set* output and the former **Feature Set** node keep running: the output is now *Record set (read on demand)*, and the node, hidden in the palette, does what Record Set does.
- **Dissolve** keeps per group the aggregates and the geometries in a compact form (WKB). A group is united when it ends: its geometries sorted so that neighbours come together, in blocks of 1,000 on all processors (*Threads*, Advanced), then the results 16 at a time. Borders that neighbours share exactly, as in a cadastre, cost almost nothing. If the *Group by* fields are fields of the feature class, the data source sorts the features by them, and every group is written out as soon as the next one starts; then only the group being read is in memory (about 250 MB for 750,000 parcels). Groups that together hold more than 512 MB are united early. The other operations of Spatial Aggregate need all geometries at once, but hold them compactly, not as GeoJSON.
- Expressions such as *Distance* `{{ $json.properties.width / 2 }}` of Geometry see each feature as an item.
- **Write Features** writes a set in chunks of the *Batch size*. *Main* gets one item `{ featureClass, mode, written, failed }` instead of the written features; with *On error* **Skip item**, *Error* gets a set of the features that failed, each with the reason in the property `error`. If the set comes from the data source it writes to, it is first read into the temp folder of the run: an open cursor would lock a SQLite file, or the rows being changed elsewhere.
- While they run, the nodes show on the canvas how far they are: the number of features, the share once the data source has counted them (it counts at the same time, the node doesn't wait), and what they do just now, e.g. `group 4, 3 done · Uniting the geometries group by group`. Every 10 seconds and at every new step they write a line to the log, e.g. `1,234,567 of 3,400,000 (36 %) features dissolved, 12,300/s, group 4, 3 done`, and at the end the total with the time. *Waiting for the data source to sort by landuse* means the database sorts before the first feature comes; that can take minutes. The history shows the set items and the log, not the features.
- The files of a run are deleted when it ends; if the Pipe service stopped during a run, at its next start. They lie in the temp folder of the system or in `Pipe:TempPath` and need room for the features of all running sets.
- A replay reads a set read on demand from the data source again. A set with a file belongs to its run: replay from the node that made it.

Measured with polygons of 32 vertices in 10 groups (Read → Dissolve → Write, SQLite): 250,000 as items 195 s and 6.3 GB of memory, as record set 33 s and 160 MB; one million as record set 93 s and 220 MB.
