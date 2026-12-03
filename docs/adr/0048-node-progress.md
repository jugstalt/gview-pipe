# 48. Progress of running nodes

Date: 2026-12-03 · Status: accepted

## Context

A dissolve of millions of features as a feature set (gView ADR 0006) runs for minutes. The editor showed a spinner on the node and, in the live output, the log lines of the node, which came every 100,000 features at best and not at all while the data source sorted before the first feature. Whether the run was halfway or stuck could not be told. Log lines are the only live channel from a node to the UI ([ADR 0015](0015-execution-history-and-replay.md)); they are kept in the history, so they suit milestones, not a number that changes twice a second.

## Decision

- **`IPipeNodeContext.ReportProgress(PipeNodeProgress)`** with `PipeNodeProgress(Done, Total?, Text?)`. A node calls it as often as it likes, e.g. every few hundred features. The member has an empty default implementation, so contexts of others keep compiling and plugins built before keep loading; the line of the Abstraction stays 0.1.
- **The engine throttles per node run**: a report goes on when the last one is at least 500 ms ago; reports in between are held, and the latest of them goes on when the interval is over, so the last word of a node before a long step (e.g. "Uniting the last group") isn't lost. Nothing goes on after the node run ended.
- **The progress lives on the run, not in the history**: `PipeNodeRun.Progress` (not serialized), cleared when the run finishes. The engine tells the observers through `IPipeExecutionObserver.OnNodeProgressAsync` (default: nothing). The execution monitor raises its change event, so watchers of runs started elsewhere see it; the editor's own run refreshes the node.
- **The editor** shows on a running node with progress a line of text and a bar at its bottom: `1.2 M of 3.4 M · 35 % · <text>` and the share with a total, the count and a running bar without one; the text is cut on the node.
- **Logs stay the record.** The GIS plugin logs every 10 seconds and at every new step (count, share, rate, what it does) and the total at the end; a query set is counted by the data source at the same time, without the node waiting for it.

## Consequences

- Built-in nodes can use it where a run takes long (Run Script, files, loops) in later changes; none does yet.
- A running node without reports looks as before: the spinner.
- The progress of a run is gone when the app restarts, like the run itself.
