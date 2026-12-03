# 47. The binary store for mass data

Date: 2026-12-03 · Status: accepted

## Context

Millions of GIS features don't fit through Pipe as items ([ADR 0046](0046-many-items.md) keeps items in memory). The GIS plugin keeps them as feature sets instead: one item that stands for the features, which lie either in the data source or in a binary of the execution (gView ADR 0006). For that the binary store ([ADR 0002](0002-json-items.md)) had three gaps: `StoreAsync` copied all content into a `MemoryStream` before it decided between memory and temp file, so a file of gigabytes passed through memory once; a node could not ask to keep content in memory although it is large (a cache read again and again) or on disk although it is small; and the temp folder of an execution was deleted when the run ended, also with errors and cancellation, but stayed forever when the process stopped during a run.

## Decision

- **`IPipeBinaryStore.CreateAsync(fileName, mimeType, placement)`** gives a `PipeBinaryWriter`: a stream to write into piece by piece and `CompleteAsync`, which adds the content and returns its `PipeBinaryRef`. Disposing without completing drops it. `PipeBinaryPlacement` is `Auto` (memory up to `Pipe:BinaryMemoryThreshold`, then a temp file), `Memory` (any size up to 2 GB) or `File`. The member has a default implementation that buffers in memory and calls `StoreAsync`, so stores of others keep compiling and plugins built against the Abstraction before keep loading; the line of the Abstraction stays 0.1.
- **The store of an execution writes `Auto` content into memory until it passes the threshold, then moves it to its file and goes on there.** `StoreAsync` uses the same writer, so large content no longer passes through memory.
- **A lock file per execution folder.** The temp folder (`<Pipe:TempPath or the system temp>/gview-pipe/<id>`) is created with the first file, together with `.lock`, held open with `FileShare.None` until the execution ends. A hosted service (`PipeTempCleanup`) deletes, at start and every hour, the folders whose lock file nobody holds (another process too: sharing violation on Windows, flock on Unix), and those without a lock file (older versions) that haven't changed for an hour. Folders in use are never touched, so several instances can share the temp folder.

## Consequences

- Feature sets of millions of features go to disk without passing through memory, and are gone when the run ends or, after a crash, at the next start of the Shell.
- `Memory` content larger than 2 GB fails; the GIS plugin offers *Temp folder* for that.
- The temp folder needs room for the features of the sets of all running executions.
