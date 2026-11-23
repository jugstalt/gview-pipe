# 45. Limits of the execution history

Date: 2026-11-23 · Status: accepted

## Context

The execution history keeps the inputs and outputs of every node run ([ADR 0015](0015-execution-history-and-replay.md)). With the GIS nodes ([ADR 0044](0044-external-plugin-assemblies.md)) a run easily carries 10,000 features with thousands of vertices each: single execution files grew to 500 MB, the start page and the editor read whole files, and the browser froze while showing the items. Pipe has to stay usable after a large run.

## Decision

- **Summaries for lists.** Everything that lists executions reads only the summary file next to each execution (`*.summary.json`, `IPipeExecutionStore.QueryAsync`): the history page, the API, the last run on the start page and the executions in the workflow panel of the editor. A full execution is read only when one is opened.
- **Saved items are capped** per node run and port: the first items up to `Pipe:Executions:MaxSavedItems` (default 1,000) and `Pipe:Executions:MaxSavedBytes` (default 20 MB of JSON), whichever comes first. The port keeps the full item count and is marked as truncated. A workflow can raise or lower both next to *Save execution data*.
- **Replay** from a node whose saved input was truncated is refused with the reason; a replay from the start still works, because the trigger gets its input again. Replaying with silently missing items would be worse than no replay.
- **The editor** never gets more than the history saves: the in-memory execution of a run that just finished is truncated the same way. The item view shows at most 50 items per port with "load more", and shortens large values (e.g. an array of more than 1,000 elements becomes "… 12,345 entries") with a way to open the whole item.
- Inputs and outputs stay stored separately for now, although an input is usually the output of the node before. Building inputs from the outputs would halve the size, but touches replay, pin data and the display; it can follow.

## Consequences

- After a large run the history shows the first items of each port and the counts, not everything. Whoever needs all items writes them somewhere (a file, a data source) in the workflow.
- Replays from the middle of large runs need higher limits for that workflow.
