# gView GIS plugin

The plugin `gView.Pipe.Plugins.Gis` adds the nodes **Read Features**, **Write Features**, **Feature Class** and **Copy Feature Class**, the spatial nodes **Geometry**, **Spatial Aggregate** and **Spatial Join**, and the credential type **gView Datasource**. They read and write geodata through gView GIS: PostGIS, SQL Server geometry, SDE, GeoPackage, shape files and gView feature databases. A feature travels as a GeoJSON item.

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

The connection string is a secret field: it can come from a secret source (see [Secrets](secrets.md)).

Shape files can be read and added to, but gView can't change or remove features in them.

Data sources through GDAL/OGR (*Other* with the OGR plugin GUID) need the GDAL libraries as in gView itself: set `GVIEW_GDAL_PATH` for the Pipe process. Without it the log shows `GDAL 3.x Exception` at start; the other data sources work anyway.

## Schema changes

The node **Feature Class** lists and describes feature classes, and creates, truncates and deletes them. A Describe followed by a Create copies the structure of a feature class to another data source, e.g. to test Write Features against a copy.

To change the structure while copying, set **Additional fields** (an array such as `[{ "name": "status", "type": "text", "size": 20 }]`; types `boolean`, `smallInteger`, `integer`, `bigInteger`, `float`, `double`, `text`, `date`, `guid`, `binary`) and **Exclude fields** (comma-separated names) on Create. A field that is in the schema already is an error. The new fields stay empty; there are no default values.

Creating, replacing, truncating and deleting work only when **Allow schema changes** is on in the credential. It is off by default: switch it on for test databases, not for production data. Reading and writing single features with Read Features and Write Features don't need it.

The target decides details of the new feature class: its own id and geometry columns (e.g. `gid` and `the_geom` in PostGIS) and the case of names. The output of Create is the schema as it was created. A data source whose gView plugin can't create feature classes gives an error.

## Copy Feature Class

**Copy Feature Class** copies a feature class with its schema and features from one data source to the same or another. The features go from the source to the target inside gView, in batches, and never pass through the workflow as items, so it suits volumes far beyond what items are made for. The output is one item with `source`, `target`, `copied` and `seconds`.

- *Mode*: **Create** (stops if the target exists), **Append** (adds to an existing target; fields it doesn't have are left out) or **Replace** (deletes the target and creates it anew). Create and Replace need **Allow schema changes** in the credential of the target.
- *Where* and *Spatial filter* select the features to copy, as in Read Features. *Additional fields* and *Exclude fields* change the schema of the target as in Feature Class.
- The geometries are projected into the coordinate system of the target (*Target SRS*, else that of the source).
- Source and target must not be the same feature class of the same data source.

## Reading and writing

The feature class of Read Features, Write Features and Copy Feature Class is a **choice list** of the selected data source. If the list stays empty, the data source can't be reached from the Pipe server; check the credential. A choice list takes no expressions, so the feature class of these nodes is fixed in the workflow.

**Read Features** has these options besides the filters:

- *Output*: **Features**, **Distinct values** (one item per combination of the *Fields*, without geometry, e.g. a list of feeders) or **Count** (one item `{ featureClass, count }`).
- *Order by*: fields with `asc` or `desc`, e.g. `voltage desc, line_id`; *Offset* with *Limit* reads page by page. Not every data source sorts or skips: shape files don't.
- *Filter geometry* is a GeoJSON geometry or feature, or a bounding box `[minx, miny, maxx, maxy]`.

**Write Features** has these options:

- *Write fields* limits the fields written (comma-separated, e.g. `status`); other properties of the item stay out. *Write geometry* is **If present**, **Never** (only attributes) or **Always** (an item without geometry can't be written). *Key field* names the field that identifies a feature, with its value in the item's properties; empty, `id` or the id field of the feature class (e.g. `FDB_OID`) uses the object id in the item's `id`, which Read Features sets, so features read and changed in the workflow are updated by their object id. An update changes nothing it doesn't get: with `status` and no geometry only that field changes.
- *Field mapping* renames properties on the way: field of the feature class → property of the item. *Unknown properties* ignores properties the feature class has no field for (the log names them once per run) or makes them an error.
- *On error*: **Stop** fails the node at the first item that can't be written; batches written before stay written, because gView has no transaction across calls. **Skip item** gives the node an **Error** output with the items that failed and `error.message`, and writes the others; a batch that fails is written again item by item.

## Spatial operations

**Geometry** changes each item (buffer, offset curve, smooth, point at distance, centroid, hull, simplify, make valid, densify, area and length), **Spatial Aggregate** computes from all items together (dissolve by fields with aggregates, union, Voronoi, Delaunay, hulls, line merge, polygonize), and **Spatial Join** combines the items of its inputs `main` and `overlay` (intersect, clip, difference, cut, join of properties, locate along line). They need no data source: they work on the GeoJSON items, e.g. the output of Read Features.

- They compute in the coordinates of the items. Buffers, areas, lengths and distances need a projected coordinate system in meters: items with a geographic `srs` such as 4326 are refused. Read them with a *Target SRS* such as 31256.
- Items with different `srs` in one node are an error; nothing is projected silently.
- An empty result, e.g. the clip of a line outside the overlay, drops the item unless *Keep empty results* is on.
- Dissolve's *Aggregates* map an output property to a function: `count`, `sum(length)`, `min(…)`, `max(…)`, `avg(…)`, `first(…)`, `list(…)`. The functions read the properties of the items; `id` stands for the object id of the item (e.g. `min(id)`, `list(id)`) when it has no property of that name. Use `count` without a field to count the features of a group.
- *Offset curve* moves a line, or the rings of a polygon, to the side: a positive *Distance* is left of the direction of the line, a negative one right. *Point at distance* gives the point at a distance from the start of a line or at a fraction of its length, optionally beside the line (*Side offset*, positive left). *Smooth* cuts the corners (Chaikin); every iteration doubles the vertices.
- *Polygonize* builds one polygon per area the lines enclose; lines that enclose nothing give no polygon.
- *Voronoi* cells can be cut to a *Clip geometry*, a polygon or a bounding box `[minx, miny, maxx, maxy]` in the `srs` of the items.
- *Cut* splits the polygons or lines of `main` along the lines of `overlay`, one item per piece with the properties of its main feature. *Locate along line* finds the nearest overlay line of each main point and adds `position` (distance from the start of the line), `fraction`, `offset` (positive left of the line) and `distance`, with the *Prefix*; the point can snap to the line (*Point on the line*), and *Locate max distance* limits the search.
- 3D coordinates (Z) are not supported: items are 2D.

## Features as items

One item is one feature:

```json
{ "type": "Feature", "id": 101, "geometry": { "type": "LineString", "coordinates": [[-68210.5, 214033.2], [-68180.1, 214051.9]] },
  "properties": { "line_id": "L-1", "voltage": 400 }, "srs": 31256 }
```

- `id` is the object id of the feature.
- The geometry stays in the coordinate system of the source; `srs` is its EPSG code (empty when gView doesn't know it). Unlike plain GeoJSON it isn't converted to WGS 84 unless *Target SRS* asks for it.
- Dates become ISO text; binary fields are left out.

Pipe keeps items in memory. Read some ten thousand features per run, not millions.
