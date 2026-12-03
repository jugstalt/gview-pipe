# 46. Many items: cheaper expressions and execution data

Date: 2026-11-24 · Status: accepted

## Context

Geodata from databases easily brings 100,000 items and more into one run, e.g. a Network Trace over a low-voltage grid with ~400,000 lines ([ADR 0044](0044-external-plugin-assemblies.md)). A Set node per item and a Code node *Once for all items* were too slow there or hit the 64 MB memory limit of the script engine.

Measured before this decision (20,000 GeoJSON lines with 20 vertices, Release, Jint 4.17, µs per item):

| What | µs |
|---|---|
| `JsonObject.DeepClone` | 5.3 |
| `{{ 1 }}`, a fresh engine, `$json` converted anyway | 43.8 |
| `{{ $json.properties.branchOid }}` | 41.8 |
| the same with an item without geometry | 19.9 |
| one engine reused, only `$json` set again | 21.1 |
| `new Jint.Engine` alone | 1.1 |
| a path read in C# | 0.2 |

Creating an engine is cheap. The cost is converting `$json` through a JSON string (it grows with the geometry) and ~20 µs of setup per evaluation (prelude, `$workflow`, `$execution`, variable names). Every `{{ }}` string of a parameter object got its own engine, so a Set node with five expression fields set up five engines and converted the item five times. Passing items between nodes costs far less CPU, but the engine cloned every item twice per node and kept one full copy of every node's inputs for the whole run, even when no item data was saved.

## Decision

- **Items stay in memory.** Nodes keep exchanging lists of items; no streaming or paging between nodes. This decision lowers the cost per item and the number of copies. Millions of GIS features go through the GIS nodes as feature sets instead, one item each whose features lie in the data source or in a binary of the run (gView ADR 0006, [ADR 0047](0047-binary-store-for-mass-data.md)).
- **Recorded inputs are cut while the run goes.** A node run keeps a copy of only as many input items as the execution would store ([ADR 0045](0045-execution-history-limits.md): items and megabytes per port), not all of them. Outputs keep all items, because they are references to the items that go on (no copy) and the API, the portal and sub-workflows return the items of the last node. Items are still cloned per connection, so branches can't affect each other.
- **`$json` is converted on first use**, like `$input`. A proxy that converts only the parts an expression reads would save more with large geometries, but writing to `$json` in a Code node makes it delicate; it follows only if measurements ask for it.
- **One engine per node run and thread.** Scopes made by the node context share one `$input` list, and scopes that share that list share engines: a small pool per node run, so a node evaluating in parallel gets one engine per thread. `GetParameters`, `Evaluate`, the Code node *Once per item* and any plugin that runs scripts with `context.CreateExpressionScope` reuse an engine and set only `$json`, `$itemIndex` and `$now` again per evaluation; `$input.all()` is converted once per node run. Time, statement and memory limits still count per evaluation, and an engine that failed is not used again. Global variables a script sets on purpose (`globalThis.x = …`), and changes to the arrays of `$input.all()`, can be seen by the next item of the same node; that is no isolation boundary. `IPipeExpressionEvaluator` and `IPipeScriptRunner` don't change, so plugins built against the current Abstraction keep loading. A scope without `$input` (e.g. the parameters of a trigger) still gets a fresh engine.
- **Plain references don't need JavaScript.** `$json.a.b`, `$json["a b"][0]`, `$itemIndex` and `$vars.NAME`, also inside text like `id-{{ $json.properties.oid }}`, are recognized and read in C#. When a part of the path is missing the expression goes to JavaScript after all, so results and error messages stay exactly the same. There is no new syntax.
- **Scripts have their own limits**, meant for the Code node *Once for all items*: `Pipe:Scripts:CodeMemoryLimitMegabytes` (default 0 = unlimited) and `Pipe:Scripts:CodeTimeoutSeconds` (default 300, before 30). Jint counts the bytes a script allocates, not those it holds: 100,000 features allocate ~630 MB just to get into the engine, so any fixed limit would stop exactly the runs it was meant for; the memory of the process is the limit, as for everything else in a run. Expressions keep 64 MB and one second. The items cross into the engine and back with one conversion each: they are lent to the `items` array instead of being copied first, and the parsed result is detached instead of copied again. No batch mode: per-item logic belongs to *Once per item*, and a batch doesn't help an aggregation.
- **No "copy field" mode in Set.** A plain reference is as fast.
- **A warning in the node log** once per node run when it made more than 10,000 evaluations in JavaScript (`Pipe:Scripts:ManyEvaluationsWarning`, 0 = never), naming the first such expression and the fast forms. No warning in the editor: it doesn't know the number of items before the run.
- **Documentation**: a section "Many items" in *Items and expressions* (configuration option in the admin guide, a pointer from the gView GIS page to nodes that work inside the data source).

## Measured

The same 20,000 lines, µs per item, the engine as a node run uses it (all scopes share their `$input`):

| Expression | before | after |
|---|---|---|
| `{{ $json.properties.branchOid }}` | 49.7 | 2.6 |
| `id-{{ $json.properties.oid }}` | 42.5 | 3.0 |
| `{{ $itemIndex + 1 }}` | 45.4 | 4.3 |
| `{{ $json.properties.oid * 2 }}` | 54.6 | 28.7 |
| Code *Once per item* reading `$json` | 59.6 | 33.0 |

A workflow Manual Trigger → Set (five plain references) with 100,000 lines: 72 s and 4.0 GB peak before (Set alone 43.5 s), 7.3 s and 2.7 GB after (Set 4.0 s). With a Code node *Once for all items* behind it, the run failed before (64 MB) and takes 14 s after; 200,000 lines take 68 s, about 56 s of it in the Code node, and 7.3 GB at the peak.

The rule of thumb for the documentation follows from that: 100,000 features with a few dozen vertices take about 1 GB for every node they pass through, because each node keeps its output until the run ends; a server with 16 GB handles a few hundred thousand features in a short workflow, millions belong into the data source.

## Consequences

- Workflows with plain references get fast without changes; other expressions get cheaper by the setup saved per evaluation and, when they don't use `$json`, its conversion.
- After a large manual run the editor shows the first saved input items of a node, like the history does, and all output items.
- Code that relies on a fresh global scope per item in *Once per item* can see what the previous item left. Nobody should rely on either.
- A Code node with an endless loop now blocks a thread for five minutes instead of 30 seconds.
- Possible next steps, each with its own decision: give up the outputs of a node once no later node and no `$node[…]` can read them (the largest share of memory now), and a `$json` that converts only what an expression reads (expressions reading `$json` are still ~29 µs, mostly the geometry).
