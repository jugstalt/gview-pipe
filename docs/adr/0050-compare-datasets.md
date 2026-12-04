# 50. Compare Datasets: what was added, changed and deleted between two inputs

Date: 2026-12-04 · Status: accepted

## Context

Keeping one data set in step with another is the most common job in data integration: a nightly copy of the grid into a reporting database, a supplier's file against the own table, today's export against yesterday's. Write Features and the SQL node can insert, update, upsert and delete, but nothing tells them *which* records need which. Today that takes a Code node that holds both sides in memory, which fails with record sets ([ADR 0049](0049-record-sets.md)) of millions of records and has to be written again for every workflow.

FME has the ChangeDetector and UpdateDetector for it, n8n has *Compare Datasets*. Both inputs are often features, but just as often plain rows from SQL or CSV.

## Decision

A built-in node **Compare Datasets** in `gView.Pipe.Plugins` (category Transform). It is generic and does not depend on GIS.

### Ports

- Two inputs. **Old** holds what is there now, e.g. the target to update. **New** holds what it should become, e.g. the source of truth.
- Four outputs, named from the point of view of the target: **Added** holds records only in New (to insert). **Changed** holds records in both that differ (to update). **Deleted** holds records only in Old (to delete). **Unchanged** holds records in both that are equal.
- Added, Changed and Unchanged emit the record of **New**. Deleted emits the record of **Old**, because that is the one a Delete needs. An output without records emits no item, as everywhere.
- **Unchanged** is written only when *Output unchanged* is on (off by default). In a sync it is usually by far the largest output and nobody reads it. The node can't know whether a port is connected, so it is a parameter.

### Keys and fields

- **Key fields** (one or more) identify a record on both sides. Field names resolve as in Write Features: in `properties` for features, at the top level for flat records, and `id` is the object id. The key is required. Comparing by position or by whole content is not offered, because neither tells Changed from Added plus Deleted. Keys are compared as text, so `7` and `"7"` match: a key read from CSV must find the row of the database.
- **Compare fields** selects what decides between Changed and Unchanged: *All fields* (with *Ignore fields*, e.g. `updated_at`) or *These fields*. Fields that only one side has count as a difference only when they are compared explicitly. With *All fields* only the fields both sides have are compared, so an extra column in the target doesn't make every record Changed. Of features *All fields* means the properties: the object id is left out, because a copy in another database has other ids. The fields come from the schema of a record set, or from the first 1,000 records when there is none.
- An optional **Changed fields** property (e.g. `changed_fields`) receives the names of the fields that differ on records of Changed, e.g. `status,geometry`. It is empty by default, so the records stay as they were.
- A missing field and `null` are equal. Numbers are compared by value (`1` equals `1.0`). Text is compared exactly, without trimming or case folding. Whoever wants that cleans the data in a Set node first.

### Geometry

- Geometry is compared when **Compare geometry** is on (default). For features that is the `geometry` of the item or the binary field `geometry` of a record.
- Binary fields are compared through the **to-JSON converter** of their type (ADR 0049). The GIS plugin registers it for `wkb`, so the node sees GeoJSON coordinates and knows nothing of GIS. Every coordinate is rounded to **Precision** (e.g. `0.001`, the default) before comparing, so the same line read from PostGIS and from a shape file is equal. A binary field without a converter is compared byte by byte.
- The comparison is by coordinates in order, not topological: the same polygon with another start point of its ring counts as Changed. A topological comparison would need a geometry library in the plain nodes. For a sync it means at most a needless update.
- Both inputs must use the same coordinate system. The node doesn't project. If the `srs` of the inputs differ, the node fails with a hint to project when reading.

### Items and record sets

- With items on both inputs the outputs are items.
- With a record set on either input every output is a record set (implicit set mode), and items on the other input are read as a small set. This mixing across ports is allowed. ADR 0049 forbids mixing only on one port.
- **Matching**: the node reads Old once and keeps, per record, only the key and a hash (128 bit) of the compared values in a dictionary. That is about 60 bytes per record, or 60 MB for a million. Then it reads the keys of New once to find duplicates (see Errors), and streams New a second time, looks up each key and writes Added, Changed or Unchanged. The keys of Old that were never hit are the deleted ones; a second pass over Old writes their records to Deleted. Both inputs must therefore be readable twice, which every `file` and `query` set is; a `query` set runs its query each time.
- **Changed fields** needs the values, not only the hash. In that case the node writes the compared values of Old to a temporary file, deleted when the node ends, keeps the offset next to the hash, and reads them only for records whose hash differs.

### Errors

- A key that is empty, or that occurs twice on one input, makes the record unfit for a sync. With the error setting *Stop* the node fails and names the key. With *Error output* those records go to the error output with the reason, and the other records of that key are left out of the comparison, so that no update or delete is based on a guess. With *Continue* they are left out the same way, with a warning in the log. A record of New whose key occurs twice on Old is left out without an error of its own, because the records of Old already report it. Duplicates of New have to be known before the first record of that key is written, so New is read once for its keys first.

## Considered options

- **Two nodes like FME** (ChangeDetector for attributes, a GIS one for geometry): the same matching twice. A converter per binary type keeps one node for both.
- **Topological geometry comparison in the GIS plugin**: exact, but it would make the node GIS-specific. Rounded coordinates catch the differences that matter for a sync, and a needless update is harmless.
- **Sort-merge through an external sort**: needs no dictionary and would scale beyond memory for keys too. It waits for the external sort of ADR 0049 step 3 and reads both sides sorted, so it costs more for the usual size of a few million records. The dictionary of key and hash may be replaced by it later without changing the node.
- **Outputs Insert, Update and Delete** named after the action: they read well for a sync but wrongly for a pure comparison of two snapshots. Added, Changed and Deleted fit both.
- **Merge with a key mode** (ADR 0049 names *Merge joining sets by key* as a later step): a join puts records together, while a comparison sorts them into outputs. They may share the key index later.

## Consequences

- A sync becomes Read (target) and Read (source) → Compare Datasets → Write Features (Add, Update, Delete), with no Code node. The docs get a recipe and a sample workflow for it.
- The memory of the node grows with the number of keys of both inputs (the hashes of Old, and while looking for duplicates the keys of New), not with the size of the records. Past about 10 million records it should move to the sort-merge above.
- Records of New and Old must use the same field names. Renaming happens in a Set node before the comparison. The node has no field mapping of its own.
