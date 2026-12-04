using gView.Pipe.Abstraction;
using gView.Pipe.Abstraction.Data;
using gView.Pipe.Abstraction.Nodes;
using gView.Pipe.Abstraction.Workflows;
using Microsoft.Extensions.Logging;
using System.Text.Json.Nodes;

namespace gView.Pipe.Core.Records;

/// <summary>The output sets of a node in set mode: a writer per port, made with the first record that goes there.</summary>
internal sealed class PipeRecordSetOutputs : IPipeRecordSetOutputs
{
    private readonly PipeRecordSetService _service;
    private readonly IPipeNodeContext _context;
    private readonly IReadOnlyList<PipeItem> _from;
    private readonly Dictionary<string, IPipeRecordSetWriter> _writers = new();

    public PipeRecordSetOutputs(PipeRecordSetService service, IPipeNodeContext context, IReadOnlyList<PipeItem> from)
    {
        _service = service;
        _context = context;
        _from = from;
        Fields = PipeRecordSetService.CommonFields(from);
    }

    public IList<PipeRecordField>? Fields { get; set; }

    public async ValueTask AddAsync(string port, PipeRecord record, CancellationToken cancellationToken = default)
        => (await WriterAsync(port, cancellationToken)).Add(record);

    public async ValueTask FailAsync(PipeRecord record, Exception error, CancellationToken cancellationToken = default)
    {
        switch (_context.ErrorMode)
        {
            case PipeNodeErrorMode.Continue:
                _context.Logger.LogWarning("Record {Number:N0} passed on unchanged: {Error}", record.Index + 1, error.Message);
                await AddAsync(PipePorts.Main, record, cancellationToken);
                break;

            case PipeNodeErrorMode.ErrorOutput:
                var json = (JsonObject)record.Json.DeepClone();
                json["error"] = new JsonObject
                {
                    ["message"] = error.Message,
                    ["type"] = error.GetType().Name
                };
                await AddAsync(PipePorts.Error, record.With(json), cancellationToken);
                break;

            default:
                throw new PipeException($"Record {record.Index + 1:N0}: {error.Message}", error);
        }
    }

    public async Task<PipeNodeResult> CompleteAsync(CancellationToken cancellationToken = default)
    {
        var outputs = new Dictionary<string, IReadOnlyList<PipeItem>>();
        foreach (var (port, writer) in _writers)
        {
            outputs[port] = [await writer.CompleteAsync(cancellationToken)];
        }

        if (_writers.Count > 0)
        {
            _context.Logger.LogInformation("{Counts}", string.Join(", ", _writers.Select(w => $"{w.Value.Count:N0} record(s) to {w.Key}")));
        }
        else
        {
            _context.Logger.LogInformation("No records went on");
        }
        return new PipeNodeResult(outputs);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var writer in _writers.Values)
        {
            await writer.DisposeAsync();
        }
    }

    private async ValueTask<IPipeRecordSetWriter> WriterAsync(string port, CancellationToken cancellationToken)
    {
        if (!_writers.TryGetValue(port, out var writer))
        {
            writer = await _service.CreateAsync(_context, _from, PipeBinaryPlacement.Auto, cancellationToken);
            if (Fields is { } fields)
            {
                writer.Fields = fields.ToList();
            }
            _writers[port] = writer;
        }
        return writer;
    }
}
