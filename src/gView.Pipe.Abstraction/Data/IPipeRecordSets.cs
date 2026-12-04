using gView.Pipe.Abstraction.Expressions;
using gView.Pipe.Abstraction.Nodes;
using System.Text.Json.Nodes;

namespace gView.Pipe.Abstraction.Data;

/// <summary>
/// Record sets (ADR 0049): one item that stands for many records, so millions of them never become items.
/// <c>{ type: "RecordSet", source: "file", count, fields, preview }</c> has its records in the binary
/// <c>records</c> of the execution, which ends with the run; <c>{ type: "RecordSet", source: "query", provider, … }</c>
/// is read from the data source by every node that takes it (<see cref="IPipeRecordSource"/>).
/// <para>
/// A node that learned sets works in set mode when its input holds sets: it reads the records one by one and outputs
/// sets again. Inject this service into the node.
/// </para>
/// </summary>
public interface IPipeRecordSets
{
    /// <summary>Whether the item is a record set.</summary>
    bool IsSet(PipeItem item);

    /// <summary>
    /// Whether the items are record sets, which puts a node into set mode. Several sets are read one after the other
    /// as one sequence.
    /// </summary>
    /// <exception cref="PipeException">The items mix sets and other items.</exception>
    bool AreSets(IReadOnlyList<PipeItem> items);

    /// <summary>
    /// The records of the sets one after the other, with <see cref="PipeRecord.Set"/> and <see cref="PipeRecord.Index"/>.
    /// Reports the progress of the node meanwhile.
    /// </summary>
    IAsyncEnumerable<PipeRecord> ReadAsync(IPipeNodeContext context, IReadOnlyList<PipeItem> sets, CancellationToken cancellationToken = default);

    /// <summary>How many records the sets have: a file set knows it, a query set asks its source; null when unknown.</summary>
    Task<long?> CountAsync(IPipeNodeContext context, IReadOnlyList<PipeItem> sets, CancellationToken cancellationToken = default);

    /// <summary>
    /// A new file set in the binary store of the execution. With <paramref name="from"/> it takes over their schema
    /// and the properties they agree on (e.g. <c>srs</c>), except those a binary summary writes anew.
    /// </summary>
    Task<IPipeRecordSetWriter> CreateAsync(IPipeNodeContext context, IReadOnlyList<PipeItem>? from = null,
        PipeBinaryPlacement placement = PipeBinaryPlacement.Auto, CancellationToken cancellationToken = default);

    /// <summary>
    /// A set read on demand by the <see cref="IPipeRecordSource"/> of <paramref name="provider"/>, which gets
    /// <paramref name="query"/> back as the property <c>query</c> of the set item. The item is signed: a set item that
    /// other data made up (e.g. the body of a webhook) is never read, so a query can't come from outside.
    /// </summary>
    PipeItem CreateQuerySet(string provider, JsonObject query, IEnumerable<PipeRecordField>? fields = null);

    /// <summary>
    /// The outputs of a node in set mode: one new set per port that gets records, made of <paramref name="from"/>,
    /// and the handling of records that fail by the error setting of the node.
    /// </summary>
    IPipeRecordSetOutputs CreateOutputs(IPipeNodeContext context, IReadOnlyList<PipeItem> from);

    /// <summary>
    /// The record as item for expressions and per-item logic. Its JSON is the record's own; binary fields that an
    /// expression of the node mentions are added as JSON (then the JSON is a copy). Don't change it in place.
    /// </summary>
    PipeItem ItemOf(IPipeNodeContext context, PipeRecord record);

    /// <summary>
    /// The record of an item that <see cref="ItemOf"/> gave and the node changed: the binary fields of
    /// <paramref name="original"/>, those the JSON names converted back (when changed) and taken out of the JSON.
    /// </summary>
    PipeRecord RecordOf(IPipeNodeContext context, PipeItem item, PipeRecord original);

    /// <summary>
    /// The parameters with the <c>{{ }}</c> expressions evaluated against the record; <c>$set</c> is its set.
    /// Without expressions they are read once per node and the same instance comes back: don't change it.
    /// </summary>
    TParameters GetParameters<TParameters>(IPipeNodeContext context, PipeRecord record, PipeItem? item = null)
        where TParameters : class, new();

    /// <summary>What expressions see for the record, for <see cref="IPipeScriptRunner"/>.</summary>
    PipeExpressionScope CreateExpressionScope(IPipeNodeContext context, PipeRecord record, PipeItem? item = null);

    /// <summary>The record as item: the JSON with the binary fields converted (e.g. GeoJSON), for nodes without set mode.</summary>
    PipeItem ToItem(PipeRecord record);

    /// <summary>
    /// The record of an item. <paramref name="binaryFields"/> names JSON fields to keep as binary fields of a type,
    /// e.g. <c>geometry → wkb</c>; they need a converter.
    /// </summary>
    PipeRecord FromItem(PipeItem item, IReadOnlyDictionary<string, string>? binaryFields = null);
}

/// <summary>Writes the records of a new file set.</summary>
public interface IPipeRecordSetWriter : IAsyncDisposable
{
    long Count { get; }

    /// <summary>The schema of the set; null when unknown. Change it before the first record.</summary>
    IList<PipeRecordField>? Fields { get; set; }

    /// <summary>Further properties of the set item, e.g. <c>srs</c>.</summary>
    JsonObject Properties { get; }

    void Add(PipeRecord record);

    /// <summary>Ends writing and returns the set item.</summary>
    Task<PipeItem> CompleteAsync(CancellationToken cancellationToken = default);
}

/// <summary>The output sets of a node in set mode, made when the first record goes to a port.</summary>
public interface IPipeRecordSetOutputs : IAsyncDisposable
{
    /// <summary>The schema of the outputs, by default that of the input. Change it before the first record.</summary>
    IList<PipeRecordField>? Fields { get; set; }

    ValueTask AddAsync(string port, PipeRecord record, CancellationToken cancellationToken = default);

    /// <summary>
    /// A record the node couldn't process, by the error setting of the node: <c>Stop</c> throws, <c>Continue</c> passes
    /// it on to <c>main</c> unchanged, <c>Error output</c> sends it to <c>error</c> with <c>error.message</c>.
    /// </summary>
    ValueTask FailAsync(PipeRecord record, Exception error, CancellationToken cancellationToken = default);

    /// <summary>One set item per port that got records; ports without records get no item. Logs the counts.</summary>
    Task<PipeNodeResult> CompleteAsync(CancellationToken cancellationToken = default);
}

/// <summary>Names of record sets.</summary>
static public class PipeRecordSets
{
    /// <summary>The <c>type</c> of a set item.</summary>
    public const string Type = "RecordSet";

    /// <summary>The binary of a file set.</summary>
    public const string BinaryName = "records";
}
