using gView.Pipe.Abstraction.Nodes;

namespace gView.Pipe.Abstraction.Data;

/// <summary>
/// Reads record sets of the source <c>query</c> (ADR 0049): the set item names its <see cref="Provider"/> and holds
/// what the provider needs to read, e.g. a SQL statement and its parameters; the records stay in the data source until
/// a node reads them, and every node that takes the set reads them again. Registered as a service by the plugin.
/// Sets are made with <see cref="IPipeRecordSets.CreateQuerySet"/>; only sets made so reach <see cref="ReadAsync"/>.
/// </summary>
public interface IPipeRecordSource
{
    /// <summary>The name in the <c>provider</c> property of the set items, unique among plugins, e.g. <c>sql</c>.</summary>
    string Provider { get; }

    IAsyncEnumerable<PipeRecord> ReadAsync(IPipeNodeContext context, PipeItem set, CancellationToken cancellationToken = default);

    /// <summary>How many records reading the set gives, for the progress of a node; null when unknown.</summary>
    Task<long?> CountAsync(IPipeNodeContext context, PipeItem set, CancellationToken cancellationToken = default)
        => Task.FromResult<long?>(null);
}
