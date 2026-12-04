# 49. Record sets: many records through the nodes as one item

Date: 2026-12-04 · Status: accepted

## Context

Items stay in memory ([ADR 0046](0046-many-items.md)): 100,000 features with a few dozen vertices take about 1 GB for every node they pass. The GIS plugin went around it with feature sets (gView ADR 0006): one item that stands for millions of features, which lie in the data source (`query`) or in a binary of the run (`file`, [ADR 0047](0047-binary-store-for-mass-data.md)). Read → Dissolve → Write of a million features takes 220 MB instead of gigabytes.

The plain nodes don't know them. If, Filter or Set see a feature set as one item and evaluate their expressions once against it; `{{ $json.properties.landuse == 'A' }}` is silently `false`. Logic per feature needs *Feature Set → To items*, and the features are in memory again. Only attribute filters on a `query` set can go into the data source (Where of Read Features); a filter after Geometry, Spatial Join or a dissolve, a branch or a computed field can't.

Mass data isn't GIS only: the SQL node reads tables of millions of rows, and CSV files are as large. Workflow tools like n8n hold all items in memory; processing millions of records with the memory of one is what sets gView.Pipe apart.

## Decision

Feature sets become **record sets**, a concept of Pipe itself. The plain nodes learn them; GIS is one source among others.

### What a record set is

- **One item** `{ type: "RecordSet", source, count, fields, preview, … }` that stands for many records. Engine, history and editor see only this item; the Pipe engine stays as ADR 0046 decided (lists of items, no streaming between nodes).
- **A record** is a JSON object in the shape its source gives it, plus **named binary fields** with a type, e.g. `geometry` of type `wkb`. GIS records stay `{ type: "Feature", id, properties }` with the geometry beside them, so *To items* makes exactly the items of today and existing expressions keep working; SQL records are flat (`{ name, amount, … }`). Plain nodes pass binary fields through without touching them.
- **Converters per binary type**, registered by plugins: to JSON (for `$json.geometry` in expressions and *To items*), from JSON (when Set or Code assign `$json.geometry`) and to text (e.g. WKT in CSV). The GIS plugin registers them for `wkb`, so the Abstraction knows bytes with a name and a type, not geometry. Without a converter, expressions see `null`, CSV leaves the field out with a warning, and assigning the field is an error.
- **An optional schema** `fields: [{ name, type }]`. Sources set it; Set, Code and Aggregate extend it as far as they know. Sinks (SQL, Write Features, CSV header) take it, or infer it from the first records when it is missing.
- **A preview** of the first ~20 records (bounded in size) lies in the set item. Editor and history show it as a table; the set item outlives the run, its records don't.

### Where it lives

- **Abstraction**: only the contracts: reading records (`IAsyncEnumerable`, count), writing a set, registering `query` sources and binary field converters. The contracts are only added (new types, members with default implementations), so the line stays 0.1 and plugins built before keep loading. The Abstraction gets a version of its own, 0.1.1, apart from the 0.1.0 of the other projects: a plugin built against it is loaded by an older host as *newer* (ADR 0044) and fails only where it uses the record sets.
- **Core**: the file format (from `GPFS` of gView ADR 0006, generalized to JSON plus typed binary fields), writer and reader in the binary store of the run, the `file` source, `$set`, the preview and the **Record Set** node (*Cache*, *To items* with *Limit*, *From items*).
- **Plugins**: their `query` sources. A set item names its provider; Core finds the reader the provider registered. GIS: Read Features. Database: the SQL node.

### How nodes use them

- **Implicit set mode**: a node that has a set on its input processes the records and outputs a set again, as the GIS nodes do today. Items and sets mixed on one port are an error; several sets on a port are read one after the other as one sequence.
- **Every node materializes**: it reads its input once and writes its output set with `PipeBinaryPlacement.Auto` (memory up to `Pipe:BinaryMemoryThreshold`, then the temp folder of the run). Progress, log lines and errors belong to the node that does the work; replay works as for any binary (ADR 0045). No lazy views that a later node evaluates.
- **Expressions** are `{{ }}` and JavaScript as everywhere, with `$json` as the record; the plain references of ADR 0046 are read in C#. The geometry is converted only when an expression mentions it. **`$set`** gives the set itself (count, srs, bbox, fields), e.g. `{{ $set.count > 0 }}`; there is no switch to treat a set as one item.
- **An output without records emits no item**, as an empty output does today, so the branch behind doesn't run.
- **Errors per record** follow the error setting of the node: with *Continue (error output)* the failed records go to the error output as a set, each with its reason in `error`, like Write Features with *Skip item*.
- **Nodes that don't learn sets** (HTTP Request, Send Email, Code *Once for all items*, Split in Batches, …) see the set item as one item, as today; *To items* with a *Limit* in front gives them records.
- **End of a run**: Execute Workflow passes sets to the sub-workflow and back, which shares the binary store of the caller. API, portal and Result don't get sets: a workflow that ends with one fails with a hint to *To items* or a file.

### Which nodes, in which order

1. Foundation (contracts, Core, `$set`, converters, preview, Record Set node), then Filter, If, Switch (one set per output), Set, Limit and the SQL node. SQL outputs *Record set (read now)*, a `file` set, by default, and *Record set (read on demand)*, a `query` set run again by every node that reads it, as an option: SQL statements have side effects more often than a feature class query.
2. gView GIS moves to record sets: the Feature Set node keeps its id and migrates to the Record Set node, the output parameters migrate, gView ADR 0006 is superseded where it differs. Sets never outlive a run, so only stored workflows need migrations.
3. Aggregate (result as items), Sort (external, through the temp folder), Remove Duplicates (keys in memory, a warning past a limit), Merge with *Append* only, Code *Once per item*.
4. CSV as source and sink: Extract from File and Convert to File.

The documentation follows each step in both languages, with a page on many records.

## Considered options

- **Teaching every node feature sets**: GIS-specific; plain nodes would know geometry. Record sets carry geometry as a typed binary field instead.
- **Own GIS nodes for sets** (Feature Filter, Feature If, …): a second set of nodes for the same logic, and mass data from SQL or CSV would have nothing.
- **Streaming items between all nodes**: rejected in ADR 0046; it touches every node, the history, replay and the editor. A set is one item, so none of them changes.
- **Records as GeoJSON in the JSON**: loses what made feature sets fast (WKB instead of GeoJSON, 150 MB instead of 2.3 GB).
- **Lazy views** (a Filter behind a `query` set only adds an operator): saves disk, but expressions would run in another node, again for every consumer, with progress and errors in the wrong place. Pushing filters down into the data source may follow as an optimization.
- **A SQL-like condition language**: faster for filters, but a second expression language beside JavaScript.

## Consequences

- If, Filter, Set and the other nodes of step 1 behave differently with a feature set on their input: what evaluated once against the set item now runs per record. Expressions on the set itself move to `$set`.
- Every node of a set workflow writes a copy of its records into the temp folder, kept until the run ends; the temp folder needs room for the sets of all running executions. Giving up sets that no later node reads is the next step ADR 0046 already names.
- `Pipe:BinaryMemoryThreshold` (1 MB by default) applies to sets as to any binary, so sets of more than a few thousand records lie on disk.
- Later, each with its own decision: Merge joining sets by key, Split in Batches over sets, filters pushed down into `query` sources, and releasing sets nobody reads anymore.
