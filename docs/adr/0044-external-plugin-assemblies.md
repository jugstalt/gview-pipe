# 44. External plugin assemblies and Abstraction compatibility

Date: 2026-11-22 · Status: accepted

## Context

Plugins are loaded from the app folder or from `plugins/<Name>/<Name>.dll`, so a plugin brings all its dependencies along. Nodes for gView GIS (read and write geodata through the gView `IDataset` model, spatial operations of SpatialNET, network traces) would need most of gView GIS copied next to Pipe. A gView GIS installation already holds all of it, in the versions that belong together.

## Decision

### Loading

- New setting **`Pipe:ExternalPlugins`** in `_config/pipe.config`: a list of absolute paths to the main assembly of a plugin, e.g. `C:\gView\gView.Pipe.Plugins.Gis.dll`. Each entry gets its own `PipePluginLoadContext`, so its dependencies are resolved from its own folder (through its `.deps.json`, also for native assets) and stay apart from the host and other plugins. A missing file is a warning of the catalog, as for `plugins/`.
- In process, not a worker process: items are JSON anyway, so a second process would add a protocol and start time without saving any conversion. A native crash of the plugin's dependencies takes the host down; that's accepted.
- `SharedAssemblyPrefixes` stay the same for all plugins. When a plugin references a shared assembly (`System.*`, `Microsoft.Extensions.*`) in a higher version than the host loads, the catalog warns. An override per plugin follows only when it's needed.
- Plugins are not unloaded; a change of `ExternalPlugins` needs a restart.
- An assembly the plugin's `.deps.json` doesn't list is still taken from the plugin's folder when a file of that name is there. The other application may load such assemblies itself (gView scans its folder for data sources), and their dependencies have to resolve in the plugin's context.

### Abstraction compatibility

- `gView.Pipe.Abstraction` is published on nuget.org, so plugins built in other repositories reference it as a package. The host always provides its own copy.
- The catalog compares the Abstraction version a plugin references with the host's: the same major and not newer loads; a newer minor loads with a warning; another major is skipped with a warning. Contracts are only added to, never changed, within a major.
- While the version is `0.x`, the minor counts as the major. `1.0.0` follows with the first productive use of an external plugin.

### gView GIS plugin

- `gView.Pipe.Plugins.Gis` lives in the gview-gis repository, is built with gView GIS and published into its app folder (with its `.deps.json`). Pipe knows nothing of gView.
- Its `IPipePluginStartup` initializes gView with its own folder as root. That needs a change in gView: the `PlugInManager` takes a configurable root instead of the folder of the entry assembly and loads into the load context of its caller instead of `Assembly.LoadFrom`; the same for `SystemVariables.ApplicationDirectory` and similar places. Without configuration gView behaves as before.
- Credential **gView Datasource**: the dataset type (a gView plugin) and a connection string, which may hold `secret:` references ([ADR 0033](0033-external-secrets.md)).
- An item is one GeoJSON feature: `id` is the object id, `properties` the attributes, the geometry stays in the coordinate system of the source, whose EPSG code is in `srs`. Nodes reproject only when asked to. Dates become ISO strings, blobs are left out, curves are densified.
- Node **Feature Class** (List, Describe, Create, CreateIfNotExists, Truncate, Delete). The schema is an item with neutral type names (`text`, `integer`, `double`, `date`, …), so Describe → Create copies a structure between data sources; Create reads the schema from the input item unless *Schema* is set, and outputs the schema as the target created it. Create (with *If it exists* Fail or Replace), Truncate and Delete need *Allow schema changes* in the credential (default off): whoever sets up a data source decides whether workflows may change its structure. Truncate is gView's delete of all features, not an SQL TRUNCATE.
- Stage 2, the spatial nodes **Geometry** (per item), **Spatial Aggregate** (all items) and **Spatial Join** (inputs `main` and `overlay`), are part of the gView GIS plugin, not a plugin of their own: who wants GIS functions includes gView. They work on the GeoJSON items with SpatialNET only (gView ADR 0004). Distances and areas on a geographic `srs` and inputs with different `srs` are errors. Empty results are dropped unless *Keep empty results* is on. The aggregates of Dissolve are a map `output property → function(field)` (`count`, `sum`, `min`, `max`, `avg`, `first`, `list`), because the forms have no list of objects.
- Volumes up to about 100,000 features go through Pipe as items; larger work, above all network traces, runs inside one node, and only its result goes on as items.
- Stages: 1. Read Features (once per input item; where clause, spatial filter, fields, limit, target SRS) and Write Features (insert, update, upsert, delete by a key field). gView's write interface has no transaction across calls, so each batch (*Batch size*, default the suggestion of the source) is one transaction where the source supports it, not the whole run. The feature class is a text field for now; a choice from the data source would need the credential in `IPipeParameterOptions`. gView filters take no parameters: the where clause is fixed code text, values of items go through *Match field*/*Match value* and the key field, quoted by the node (numbers and text only). 2. Geometry (per item), Spatial Aggregate (all items) and Spatial Join / Overlay (two inputs). 3. Network Trace on `gView.Framework.NetworkModel`: start points from the input items, one output item per edge found.
- Later additions of the plugin (gView ADR 0004): the feature class of Read Features, Write Features and Copy Feature Class is a choice list of the data source. No change in Pipe was needed: the node takes `IServiceProvider` and reads the credential from `IPipeCredentialStore` and `IPipeSecretResolver`, which `ActivatorUtilities` supplies when the registry creates the node for `IPipeParameterOptions`. A parameter with a choice list takes no expressions. Write Features gets an Error output when *On error* is Skip item (`IPipeDynamicPorts`, port `error`, items with `error.message`). New node **Copy Feature Class** copies a feature class with its schema inside gView, from a cursor in batches, for volumes too large for items. Feature Class gets *Additional fields* and *Exclude fields* for Create. Read Features gets order by, offset, a bounding box, distinct values and a count; Write Features gets write fields, write geometry and field mapping. Geometry gets offset curve, smooth and point at distance, Spatial Aggregate polygonize and the Voronoi clip, Spatial Join cut and locate along line. Z values stay unsupported.
- Tests are in gview-gis (gView ADR 0004): the nodes run with a fake node context against a gView FDB in a SQLite file. The examples of the nodes are `"verified": false`, because the Pipe host can't run them without a data source. The Pipe docs have an admin page on installing the plugin; the node reference is generated when `gView.Pipe.Docs` runs with `ExternalPlugins` configured.

## Consequences

- The gView GIS plugin works only where gView GIS is installed on the same host. The Docker image of Pipe has no gView; the docs only describe mounting a gView folder and listing the plugin in `ExternalPlugins`.
- Breaking changes of `gView.Pipe.Abstraction` now cost a major version and break plugins built elsewhere.
