# 45. Limits of the execution history

Date: 2026-11-23 · Status: accepted

## Context

The execution history keeps the inputs and outputs of every node run ([ADR 0015](0015-execution-history-and-replay.md)). With the GIS nodes ([ADR 0044](0044-external-plugin-assemblies.md)) a run easily carries 10,000 features with thousands of vertices each: single execution files grew to 500 MB, the start page and the editor read whole files, and the browser froze while showing the items. Pipe has to stay usable after a large run.

## Decision

- **Summaries for lists.** Everything that lists executions reads only the summary file next to each execution (`*.summary.json`, `IPipeExecutionStore.QueryAsync`): the history page, the API, the last run on the start page and the executions in the workflow panel of the editor. A full execution is read only when one is opened.
- **Saved items are capped** per node run and port: the first items up to `Pipe:Executions:MaxSavedItems` (default 1,000) and `Pipe:Executions:MaxSavedMegabytes` (default 20 MB of JSON), whichever comes first. The counts stay complete, so a port with fewer saved items than its count is truncated (`PipeNodeRun.IsOutputTruncated`); no extra field is stored. A workflow can raise or lower both next to *Save execution data*. The caller of a run (editor, API, sub-workflow) still gets all items; only the stored copy is cut.
- **Replay** that would take stored outputs that were cut is refused with the reason. That is every node before the one replayed from, and for a replay from the start the trigger, because a replay uses the trigger's stored output rather than firing it again. Replaying with silently missing items would be worse than no replay.
- **The editor** renders at most 50 items per port with "Load 50 more", and shortens long arrays and texts of an item for display (e.g. the coordinates of a large polygon become 20 entries and "… 12,345 more entries"), with "show all" per item. The tab of a cut port reads e.g. `main (1,000 of 10,000)`. A run that just finished stays complete in the editor's memory: the display, not the data, was what froze the browser.
- Inputs and outputs stay stored separately for now, although an input is usually the output of the node before. Building inputs from the outputs would halve the size, but touches replay, pin data and the display; it can follow.

## Consequences

- After a large run the history shows the first items of each port and the counts, not everything. Whoever needs all items writes them somewhere (a file, a data source) in the workflow.
- Replays from the middle of large runs need higher limits for that workflow.
- The inputs of a node run are cut to these limits already while the run goes ([ADR 0046](0046-many-items.md)), so the editor shows the first input items of a large run, too.
