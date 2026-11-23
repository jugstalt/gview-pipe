# gView GIS plugin

The plugin `gView.Pipe.Plugins.Gis` adds the nodes **Read Features**, **Write Features** and **Feature Class**, the spatial nodes **Geometry**, **Spatial Aggregate** and **Spatial Join**, and the credential type **gView Datasource**. They read and write geodata through gView GIS: PostGIS, SQL Server geometry, SDE, GeoPackage, shape files and gView feature databases. A feature travels as a GeoJSON item.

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

Creating, replacing, truncating and deleting work only when **Allow schema changes** is on in the credential. It is off by default: switch it on for test databases, not for production data. Reading and writing single features with Read Features and Write Features don't need it.

The target decides details of the new feature class: its own id and geometry columns (e.g. `gid` and `the_geom` in PostGIS) and the case of names. The output of Create is the schema as it was created. A data source whose gView plugin can't create feature classes gives an error.

## Spatial operations

**Geometry** changes each item (buffer, centroid, hull, simplify, make valid, densify, area and length), **Spatial Aggregate** computes from all items together (dissolve by fields with aggregates, union, Voronoi, Delaunay, hulls, line merge), and **Spatial Join** combines the items of its inputs `main` and `overlay` (intersect, clip, difference, join of properties). They need no data source: they work on the GeoJSON items, e.g. the output of Read Features.

- They compute in the coordinates of the items. Buffers, areas, lengths and distances need a projected coordinate system in meters: items with a geographic `srs` such as 4326 are refused. Read them with a *Target SRS* such as 31256.
- Items with different `srs` in one node are an error; nothing is projected silently.
- An empty result, e.g. the clip of a line outside the overlay, drops the item unless *Keep empty results* is on.
- Dissolve's *Aggregates* map an output property to a function: `count`, `sum(length)`, `min(…)`, `max(…)`, `avg(…)`, `first(…)`, `list(…)`.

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
