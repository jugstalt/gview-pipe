# The editor

You build a workflow in the editor: nodes on a canvas, connected by lines. Open it from the workflow list, or create a new workflow there.

![The editor: palette on the left, canvas in the middle, side panel on the right](../../images/editor-run.png)

## Layout

| Area | Purpose |
|---|---|
| **Palette** (left) | All node types by category, with a search field. Hover a node for its description. |
| **Canvas** (middle) | The workflow. Nodes show their name and type; ports are the dots on their edges. |
| **Side panel** (right) | With no node selected: the settings of the workflow. With a node selected: its parameters, settings and run result. |
| **Toolbar** (top) | Back, undo and redo, paste, add a note, show or hide the palette and the side panel, the **Active** switch, **Save** and **Run**. |

The palette and the side panel can be resized by dragging the thin bar next to them. A double click resets the width. Two toolbar buttons hide and show them, to give the canvas more room; the browser keeps that choice. A large workflow is shown at 70 % at least, so the names stay readable; scroll the canvas to see the rest.

The icon at the right of the top bar switches the colors: following the system, light or dark. The browser keeps your choice.

## Building a workflow

1. **Add a node:** click it in the palette. It appears on the canvas; drag it where you want it.
2. **Connect nodes:** drag from an output port (right edge) to an input port (left edge) of another node. Items flow along the line. A node with several outputs (If, Switch) has one port per output.
3. **Edit a node:** click it. The side panel shows its **Parameters**, **Examples**, **Settings** and **Run** tabs.
4. **Delete:** select a node or a line and press **Delete**, or use the trash icon in the side panel.
5. **Save:** the **Save** button or **Ctrl+S** stores the workflow. If you leave the editor or close the tab with unsaved changes, it asks first. Triggers of an active workflow (Cron, Webhook) are armed when you save.

!!! tip
    Hold **Shift** while you drag a node onto an existing line to insert it there. The line lights up before you drop.

The first node of a workflow is a **trigger** (see [Triggers and webhooks](triggers.md)). A workflow can have several triggers; a manual run starts at every node that has no incoming connection.

### Copy, paste and undo

- **Copy** a selection with Ctrl+C on the canvas, **paste** with Ctrl+V. Pasting also works into another workflow, so you can move parts between workflows. The toolbar has a paste button too.
- **Duplicate** a node with the icon in the side panel.
- **Undo** and **redo** (Ctrl+Z, Ctrl+Y or Ctrl+Shift+Z on the canvas, or the toolbar) work for every change to the workflow. Typing into the fields of one node counts as one step.

### Notes

Use the note button in the toolbar to put a **sticky note** on the canvas, for example to explain why a filter is there or what to set up first. Select a note to change its text, color (yellow, green, blue, red, purple, gray) and size in the side panel; drag it like a node. Notes lie behind the nodes, have no ports and don't affect a run. They can be copied, pasted, duplicated, deleted and undone like nodes. Without the editor role you see them read only.

![A note on the canvas](../../images/editor-note.png)

## Node tabs

### Parameters

The form is generated from the node. Every field has a short explanation below it, and a dropdown tells what each choice does, both in its list and below the field for the chosen value.

The form shows only what applies: fields that depend on another choice appear when it is made. Read File, for example, shows the *CSV delimiter* only when *Read as* is *CSV*. A hidden field keeps its value. Fields that are rarely needed are folded into **Advanced** at the end of the form; click it to open them. Where the server knows the possible values, such as the folders set up for workflows, the field is a dropdown; with only one possible value it is filled in for you.

Most text fields accept **expressions**: `{{ $json.total * 1.2 }}` is evaluated for each item (see [Items and expressions](expressions.md)). In the **Run** tab you can click a field of the input to insert it as an expression into the parameter you edited last.

Changes take effect while you type; you don't have to leave a field before you select another node or save.

Expressions are tinted in their field. After a run, a line below the field shows its value for the first input item of the node, for example `= Hello Hello Pipe!`. `$node["Name"]` can't be resolved there and shows a warning; the run itself is not affected.

![The JavaScript of a Code node in the code editor](../../images/node-code.png)

**Code fields** (the JavaScript of the Code node, the SQL of the SQL node, raw JSON) open in a code editor with syntax highlighting, line numbers and the usual editor keys (Tab to indent, Ctrl+F to find, Alt+Up/Down to move lines). The field grows with its content; the icon above it opens a large editor, and **Apply** takes its text over.

Some nodes show **hints** above their parameters, for example the URL of a webhook or a warning that it has no credential.

### Examples

![The Examples tab of Read File](../../images/node-examples.png)

Shows what the node does with real data: for each example its parameters, what it needs (for example the files in the folder), the input items and the output items, as a table or as JSON. **Use these parameters** puts the parameters of an example into the node; the **Undo** of the toolbar brings the old ones back. The same examples are in the [node reference](nodes/index.md). Most of them are checked by the tests of every build, so they match what the node really does; those that need a server (HTTP, mail, SFTP, a database) show what a typical answer looks like.

### Settings

![The Settings tab of a node](../../images/node-settings.png)

| Setting | Meaning |
|---|---|
| Name | Unique in the workflow. Expressions use it: `$node["Name"]`; when you rename a node, these references in the other nodes change with it. Some nodes name themselves after their parameters, e.g. `lv_lines (Update)`, until you give them a name of your own. Long names wrap to three lines in the canvas. |
| Notes | Free text for yourself. |
| Disabled | The node passes its items through without running. |
| Always execute | Run the node even when it received no items. |
| On error, Retries, Timeout | See [Error handling](error-handling.md). |

### Run

![The Run tab of a node](../../images/node-run.png)

After a run, this tab shows the **Input** the node received, the **Output** it produced per port and its **Logs**. Items can be shown as a table (one column per field), as JSON or as text; the editor remembers your choice. A [record set](expressions.md#record-sets) shows how many records it has and its first 20 records as a table; **JSON** shows the set item itself. A node that wrote output while it was running (for example a script) shows it live.

When items have geometries (GeoJSON features, a FeatureCollection or a field `geometry`), a fourth view, **Map**, draws them above the table, one layer per port in its own colour: Valid and Invalid of Validate Geometry, or Added, Changed and Deleted of Compare Datasets, side by side. Clicking a feature selects its row; clicking a row highlights its feature and zooms to it. The map draws coordinates in EPSG:4326 (longitude and latitude), as APIs and GeoJSON files have them; features in another coordinate system are named below the map. When the gView GIS plugin is installed, the map projects them to 4326 itself and says so below the map; without it, or for a coordinate system gView doesn't know, put a Geometry node with **Reproject** to 4326 in front, e.g. on a branch of its own. A record set is drawn as the frame of its extent and the records of its preview (the first 20 at most). Whether the map has a background map is up to the administrator ([Basemaps of the map](../admin-guide/configuration.md#basemaps-of-the-map)).

## Running and testing

- **Run** starts the workflow from the editor, in the environment chosen next to the button (see [Variables and environments](variables.md#running-in-another-environment)). Nodes show their state: green for success, red for an error, gray when they got no items and were skipped. A badge on each output shows how many items it produced.
- **Run to here** (play icon in the side panel) runs only the selected node and the nodes it depends on.
- **Pin output** (in the **Run** tab) keeps a node's output. Manual runs then use the pinned items instead of running the node again, which is useful for nodes that call a slow or costly API. Pinned nodes show a pin. Runs started by a trigger ignore pinned data, so production runs never use test data.
- Closing the green or red result chip above the canvas clears the display of the last run.

## Groups

Workflows are sorted into **groups**, shown as tiles on the start page. A workflow is in at most one group. Change it with the **Group** field of the workflow panel, **Move to group** in the list, or by dragging a row onto a tile.

![The start page with the group Samples](../../images/start-page.png)

Open a group to see its workflows and to create new ones in it. Deleting a group never deletes its workflows. The group dialog (pencil on the tile) sets name, color, the [portal roles](../admin-guide/portal.md#who-sees-which-workflows) and what its workflows inherit: the environment, variables and the error workflow.

## Workflow settings

Select no node (click the empty canvas) to see the settings of the workflow. They are grouped in sections you can open and close (*General* is open at first; the browser remembers your choice). The ? next to a section title explains it and links to this documentation; the ? in the panel header and in the toolbar open the docs, and the ? of a node opens its page in the node reference.

The sections: *General* (Name, Description, Group), *Execution* (Max concurrent runs, Max queued runs, Error workflow), *Environment*, *Variables*, *Execution data* (Save item data, Executions kept, Days kept) and *User portal*.

| Setting | Meaning |
|---|---|
| Name, Description | Shown in the list. |
| Max concurrent runs | How many runs of this workflow may be active at the same time (default 1). More wait in the queue or are skipped; a webhook caller gets `429` then. |
| Max queued runs | How many triggered runs (cron, webhook, error workflow) may wait for a free slot, in the order they arrived (default 0: skip them). Waiting runs show as *Queued* under "Running now" and can be stopped there. Manual runs are never queued. |
| Save item data of executions | Switch off to store only statuses, counts and logs in the history (sensitive data). |
| Group | The group on the start page. |
| Environment | The environment of triggered runs, or *Inherit* from the group or the instance. See [Variables and environments](variables.md). |
| Webhook callers may choose | Environments a webhook caller can pick with `X-Pipe-Environment`. |
| Variables | Variables of this workflow, one value per environment. |
| Error workflow | Started when a triggered run fails, see [Error handling](error-handling.md#error-workflows). *Inherit* (the default) takes the group's or the instance's, *None* switches it off. |
| Publish in portal | Makes the workflow visible to users in the user portal, in the category of its group. Then you choose who may see it (*Only these roles*), whether users wait or the run goes to the background, the wait timeout, whether users may switch, whether they may stop the run and whether only one run may go at a time. The form comes from a Form Trigger node, the result from a Result node. Without a Form Trigger the workflow starts without input. See [REST API](../admin-guide/api.md#portal-endpoints). |
| Executions | The history of this workflow, see [Executions](executions.md). |
