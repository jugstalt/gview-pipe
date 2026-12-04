# Items and expressions

## Items

Data flows through a workflow as **items**. An item is a JSON object, plus optional binary attachments (files). A connection carries a list of items, and a node receives all items of its inputs at once.

```json
{ "id": 1, "customer": "Ada", "total": 120, "country": "AT" }
```

Most nodes process each item on its own: the Set node adds fields to every item, If sends each item to `true` or `false`. A few nodes work on the whole list: Aggregate collects many items into one, Split Out turns one item into many, Limit and Sort change the list.

Items are copied on their way into a node, so parallel branches can't change each other's data.

## Expressions

Any text parameter can contain **expressions** in double curly braces. The content is JavaScript:

```
Hello {{ $json.customer }}, your total is {{ $json.total * 1.2 }} EUR
```

- A parameter that consists of **one** expression keeps the type of the result: `{{ $json.total * 1.2 }}` is a number, `{{ $json.tags }}` an array.
- With text around the expressions, the result is **text**.
- Expressions run once per item, with that item as `$json`.

### Variables

| Variable | Meaning |
|---|---|
| `$json` | The JSON of the current item. |
| `$itemIndex` | The position of the current item in the list (from 0). |
| `$input.first()`, `$input.all()` | The first item or all items of the node's input. |
| `$node["Name"].json` | The first item that the node *Name* produced. `.all` is the list of all its items. |
| `$workflow` | Id and name of the workflow. |
| `$execution` | Id of the current run. |
| `$now` | The current time as ISO text. |
| `$vars.NAME` | A variable of the workflow, its group or the instance, see [Variables and environments](variables.md). |
| `$environment` | The environment of the run, for example `PROD`. |
| `$set` | The [record set](#record-sets) the current record comes from, e.g. `$set.count`; `null` outside a record set. |

There is no `$env`: the environment variables of the server often contain secrets. Use [variables](variables.md) for shared values and [credentials](credentials.md) for secrets.

### Examples

| Goal | Expression |
|---|---|
| A nested field | `{{ $json.address.city }}` |
| Safe access when the field may be missing | `{{ $json.address?.city ?? 'unknown' }}` |
| Calculate | `{{ Math.round($json.total * 1.2 * 100) / 100 }}` |
| Join text | `{{ $json.first + ' ' + $json.last }}` |
| Condition | `{{ $json.total > 100 ? 'big' : 'small' }}` |
| Data of an earlier node | `{{ $node["Products"].json.name }}` |
| Webhook body | `{{ $json.body?.name ?? 'stranger' }}` |
| Count the items | `{{ $input.all().length }}` |

!!! warning
    Accessing a field of something that doesn't exist is an **error**, as in JavaScript: `$json.missing.deeper` fails if `missing` isn't there. Use `?.`: `$json.missing?.deeper`.

Values are copied into the expression: changing `$json` inside an expression doesn't change the item. Expressions can't use the network or files and are stopped after one second.

### The editor helps

**Autocomplete:** inside `{{ }}` the field suggests what you can write: the fields of the node's input (`$json.…`), the output of earlier nodes (`$node["Name"].json.…`), the [variables](variables.md) of the environment (`$vars.…`, secret ones without their value) and the global names (`$now`, `$workflow`, …). Each suggestion shows its type and a sample value from the last run.

- The list opens after `{{`, `.` and `["`, or with **Ctrl+Space**.
- **↑ ↓** choose, **Enter** or **Tab** inserts, **Esc** closes.
- Typing `{{` adds the closing `}}`.
- The fields come from the run shown in the editor, or from pinned data. Without one, run the workflow once or use *Run to here* on the node before.
- Code fields (the Code node) offer the same, plus `items[0].…` in *All items* mode.

![Suggestions for $json while typing an expression](../../images/expression-autocomplete.png)

Below the field, `= …` shows the value of the expression for the first input item of the last run.

In the **Run** tab of a node, click a field of the input to put the matching expression into the parameter you edited last.

## The Code node

For anything larger than an expression, the **Code** node runs JavaScript. It has two modes:

- **All items:** your code gets `items` (an array with the JSON of all input items) and returns an array of objects, which become the output items.
- **Each item:** your code runs once per item with `$json` and returns an object, or `null` to drop the item.

```javascript
// mode: all items
const orders = items.filter(order => order.total > 100);
console.log(`${orders.length} big orders`);
return orders.map(order => ({ ...order, big: true }));
```

```javascript
// mode: each item
if ($json.country === 'DE') return null;
return { ...$json, vat: $json.total * 0.2 };
```

- `console.log` writes to the **Logs** of the node.
- The variables of expressions (`$node`, `$workflow`, `$now`, …) are available.
- The code is not scanned for `{{ }}`; write plain JavaScript.
- A Code node may run up to 5 minutes (the administrator can change it). It can't use the network or files: use the HTTP Request or Read File nodes for that.
- Attachments of an item are kept when the number of items stays the same.

## Many items

Geodata from a database easily brings 100,000 items and more into one run. Pipe keeps all items of a run in memory, so memory is the real limit. As a rule of thumb, 100,000 features with a few dozen vertices take about 1 GB for each node they pass through, because every node keeps its output until the run ends. On a server with 16 GB, a short workflow handles a few hundred thousand features; millions belong into the data source (see below).

**Plain references are fast.** An expression that only reads a field is answered without JavaScript, about 20 times faster:

| Fast, without JavaScript | Runs as JavaScript |
|---|---|
| `{{ $json.properties.oid }}` | `{{ $json.properties.oid * 2 }}` |
| `{{ $json["with space"] }}`, `{{ $json.list[0] }}` | `{{ $json.address?.city }}` |
| `{{ $itemIndex }}`, `{{ $vars.SERVER }}` | `{{ $json.name.toUpperCase() }}` |
| `id-{{ $json.properties.oid }}` (text around references) | `{{ $now }}`, `{{ $node["Name"].json.id }}` |

So to copy fields with the Set node, write plain references. A reference to a field that doesn't exist gives the same result as in JavaScript (empty, or the error for `$json.missing.deeper`).

**JavaScript over many items.** All expressions of a node run share one script engine, and `$json` is converted only when an expression uses it. An expression that reads `$json` still converts the whole item, geometry included; that is what makes it slower with large features. When a node runs more than 10,000 expressions as JavaScript, its log shows a warning with the first such expression.

**The Code node** with *All items* gets all items at once, converted into JavaScript objects; that takes memory and time on top (200,000 features: about a minute). Use *Each item* for logic per item, and *All items* for what needs all of them, such as counting or grouping.

**Work inside the data source** where you can: a node that copies, updates or traces in the database moves no items through Pipe at all. The [gView GIS](../admin-guide/gview-gis.md) nodes have *Copy Feature Class*, *Write Features* with *Update where* and output fields in *Network Trace* for that, and [record sets of gView GIS](../admin-guide/gview-gis.md#record-sets) that take millions of features through Read Features, the spatial nodes and Write Features without making them items. Rows of a database take the same way as [record sets](#record-sets) of the SQL node.

The execution history keeps only the first items of each node (see [Large runs](executions.md#large-runs)), so it costs little even for large runs.

## Record sets

A **record set** is one item that stands for many records, so that millions of rows never become items. The records lie in the temp folder of the run (or in memory while they are few), and every node that takes the set reads them one by one. A run with a million rows needs about the memory of one.

**Where sets come from.** The **SQL** node with *Output* **Record set (read now)** puts all rows into one set; **Record set (read on demand)** gives one set per input item that runs the statement only when a node reads it, and again for every node that reads it. The **Record Set** node makes a set of items with *From items*.

**Nodes that take sets**: **Filter**, **If**, **Switch**, **Set** and **Limit**. With a set on their input they process the records, each like an item with `$json`, and output sets again: Filter one set, If one set for `true` and one for `false`, Switch one per case. An output that gets no records gets no item, so the branch behind it doesn't run. Items and sets mixed on one input are an error.

```
SQL (Output Record set) → Filter (amount > 1000) → Set (category) → Record Set (To items, Limit 100)
```

**Other nodes** (HTTP Request, Send Email, Code, …) see a set as one item, e.g. `{{ $json.count }}` in a mail. Put the **Record Set** node with *To items* in front to give them records: with *Limit* `100` to look at the first ones in the editor, without a limit only for sets that fit into memory.

**The set item** shows what the set holds:

```json
{ "type": "RecordSet", "source": "file", "count": 1250000,
  "fields": [ { "name": "id", "type": "integer" }, { "name": "amount", "type": "number" } ],
  "preview": [ { "id": 1, "amount": 120.5 }, … ] }
```

`fields` is the schema of the records, `preview` the first 20 records (at most 64 KB of JSON); binary fields whose format a plugin knows are shown as their JSON there, e.g. a geometry of the GIS plugin as GeoJSON, others as type and size. A set read on demand has no `count` and no `preview` until a node has read it.

**`$set`** is the set of the current record, e.g. `{{ $set.count }}` or `{{ $set.fields.length }}`. Whether a set has records at all needs no If: an output without records gives no item.

**Errors per record.** When an expression fails for a record, the error setting of the node decides for that record alone: *Stop* ends the run with the number of the record, *Continue* passes the record on unchanged, *Error output* sends it to the `error` output in a set of its own, with the reason in `error.message`.

**Read once, use twice.** A set read on demand is read again by every node that takes it. **Record Set** with *Cache* reads it once and keeps the records for the run, *Keep in* **Automatic**, **Memory** (up to 2 GB) or **Temp folder**.

**Binary fields.** Records may carry fields in a compact binary form that the nodes pass on untouched, e.g. geometries of the [gView GIS](../admin-guide/gview-gis.md) plugin as WKB. An expression that names such a field gets it as JSON (e.g. GeoJSON); assigning it with Set writes it back, `null` removes it.

The records of a set lie in the binary store of the run and are gone when it ends: the history keeps the set item with its preview. A replay from a node behind the one that made a set fails; replay from the node that made it.

## Attachments

Files (for example from a webhook upload or the Read File node) travel with the item as **binary attachments** by name. They are not part of the JSON. Nodes such as Write File and Send Email can use them. The bytes of attachments exist only while the execution runs; in the history you see that an attachment existed, but can't download it afterwards.
