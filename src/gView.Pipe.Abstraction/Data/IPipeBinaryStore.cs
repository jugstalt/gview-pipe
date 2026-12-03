namespace gView.Pipe.Abstraction.Data;

/// <summary>
/// Holds binary content for the duration of an execution.
/// Small content is kept in memory, larger content is spilled to temp files.
/// </summary>
public interface IPipeBinaryStore
{
    Task<PipeBinaryRef> StoreAsync(Stream content, string fileName, string mimeType, CancellationToken cancellationToken = default);

    Task<Stream> OpenReadAsync(PipeBinaryRef reference, CancellationToken cancellationToken = default);

    /// <summary>
    /// Opens new content to be written piece by piece, e.g. millions of records that never fit into memory at once.
    /// <see cref="PipeBinaryWriter.CompleteAsync"/> adds it to the store; disposing without completing drops it.
    /// The default implementation buffers in memory and calls <see cref="StoreAsync"/>, so stores written
    /// before this member keep working.
    /// </summary>
    Task<PipeBinaryWriter> CreateAsync(string fileName, string mimeType, PipeBinaryPlacement placement = PipeBinaryPlacement.Auto, CancellationToken cancellationToken = default)
        => Task.FromResult<PipeBinaryWriter>(new PipeBufferedBinaryWriter(this, fileName, mimeType));
}

/// <summary>Where an <see cref="IPipeBinaryStore"/> keeps new content.</summary>
public enum PipeBinaryPlacement
{
    /// <summary>In memory up to the store's threshold, in a temp file above it.</summary>
    Auto,

    /// <summary>In memory whatever the size (at most 2 GB), e.g. a cache read again and again.</summary>
    Memory,

    /// <summary>In a temp file of the execution whatever the size.</summary>
    File
}

/// <summary>New content of an <see cref="IPipeBinaryStore"/> that is being written.</summary>
public abstract class PipeBinaryWriter : IAsyncDisposable
{
    /// <summary>The stream to write the content into. Don't dispose it; dispose the writer.</summary>
    public abstract Stream Stream { get; }

    /// <summary>Ends writing and adds the content to the store.</summary>
    public abstract Task<PipeBinaryRef> CompleteAsync(CancellationToken cancellationToken = default);

    public abstract ValueTask DisposeAsync();
}

/// <summary>Buffers in memory and hands the content to <see cref="IPipeBinaryStore.StoreAsync"/>.</summary>
internal sealed class PipeBufferedBinaryWriter : PipeBinaryWriter
{
    private readonly IPipeBinaryStore _store;
    private readonly string _fileName;
    private readonly string _mimeType;
    private readonly MemoryStream _buffer = new();

    public PipeBufferedBinaryWriter(IPipeBinaryStore store, string fileName, string mimeType)
    {
        _store = store;
        _fileName = fileName;
        _mimeType = mimeType;
    }

    public override Stream Stream => _buffer;

    public override Task<PipeBinaryRef> CompleteAsync(CancellationToken cancellationToken = default)
    {
        _buffer.Position = 0;
        return _store.StoreAsync(_buffer, _fileName, _mimeType, cancellationToken);
    }

    public override ValueTask DisposeAsync() => _buffer.DisposeAsync();
}
