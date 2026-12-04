using gView.Pipe.Abstraction.Data;
using Microsoft.Extensions.DependencyInjection;

namespace gView.Pipe.Abstraction.Nodes;

/// <summary>
/// Base class for the common 1:1 case: every item of the main input is processed on its own,
/// with parameters evaluated against that item. Return <c>null</c> to drop an item.
/// A node that sets <see cref="SupportsRecordSets"/> processes the records of record sets the same way (ADR 0049).
/// </summary>
public abstract class PipeItemNodeBase<TParameters> : IPipeNode<TParameters>
    where TParameters : class, new()
{
    public async Task<PipeNodeResult> ExecuteAsync(IPipeNodeContext context, CancellationToken cancellationToken)
    {
        var items = context.GetInput(PipePorts.Main);
        if (SupportsRecordSets && context.Services.GetService<IPipeRecordSets>() is { } recordSets && recordSets.AreSets(items))
        {
            return await ExecuteOnRecordsAsync(recordSets, items, context, cancellationToken);
        }

        var output = new List<PipeItem>(items.Count);

        for (var i = 0; i < items.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var parameters = context.GetParameters<TParameters>(items[i], i);
            if (i > 0 && DelayBetweenItems(parameters) is { Ticks: > 0 } delay)
            {
                // ends at once when the run is stopped
                await Task.Delay(delay, cancellationToken);
            }

            var result = await ProcessItemAsync(items[i], parameters, context, cancellationToken);
            if (result is not null)
            {
                output.Add(result);
            }
        }

        return PipeNodeResult.FromMain(output);
    }

    /// <summary>
    /// Whether the node processes the records of record sets one by one, as items, and outputs a set again. Only for
    /// logic that suits millions of records (no request or mail per record); without it the node sees a set as one item.
    /// </summary>
    protected virtual bool SupportsRecordSets => false;

    /// <summary>The schema of the output set, e.g. with the fields the node adds. By default that of the input.</summary>
    protected virtual IList<PipeRecordField>? OutputFields(IList<PipeRecordField>? input, IPipeNodeContext context) => input;

    /// <summary>How long to wait before an item that isn't the first, e.g. for the rate limit of an API. None by default.</summary>
    protected virtual TimeSpan DelayBetweenItems(TParameters parameters) => TimeSpan.Zero;

    protected abstract Task<PipeItem?> ProcessItemAsync(
        PipeItem item,
        TParameters parameters,
        IPipeNodeContext context,
        CancellationToken cancellationToken);

    private async Task<PipeNodeResult> ExecuteOnRecordsAsync(IPipeRecordSets recordSets, IReadOnlyList<PipeItem> sets, IPipeNodeContext context, CancellationToken cancellationToken)
    {
        await using var outputs = recordSets.CreateOutputs(context, sets);
        outputs.Fields = OutputFields(outputs.Fields, context);

        await foreach (var record in recordSets.ReadAsync(context, sets, cancellationToken))
        {
            PipeRecord output;
            try
            {
                var item = recordSets.ItemOf(context, record);
                var parameters = recordSets.GetParameters<TParameters>(context, record, item);
                var result = await ProcessItemAsync(item, parameters, context, cancellationToken);
                if (result is null)
                {
                    continue;
                }
                output = ReferenceEquals(result, item) ? record : recordSets.RecordOf(context, result, record);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await outputs.FailAsync(record, ex, cancellationToken);
                continue;
            }
            await outputs.AddAsync(PipePorts.Main, output, cancellationToken);
        }

        return await outputs.CompleteAsync(cancellationToken);
    }
}
