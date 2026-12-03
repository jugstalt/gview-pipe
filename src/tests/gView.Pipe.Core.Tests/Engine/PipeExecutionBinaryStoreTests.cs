using gView.Pipe.Abstraction.Data;
using gView.Pipe.Core.Engine;

namespace gView.Pipe.Core.Tests.Engine;

/// <summary>The binary store of an execution: placement, writing piece by piece and the temp cleanup (ADR 0047).</summary>
public class PipeExecutionBinaryStoreTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "gview-pipe-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    private string Root => PipeExecutionBinaryStore.RootOf(_tempRoot);

    private int FileCount() => Directory.Exists(Root) ? Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories).Count(f => Path.GetFileName(f) != PipeExecutionBinaryStore.LockFileName) : 0;

    static private async Task<byte[]> ReadAllAsync(IPipeBinaryStore store, PipeBinaryRef reference)
    {
        await using var stream = await store.OpenReadAsync(reference);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        return buffer.ToArray();
    }

    [Theory]
    [InlineData(PipeBinaryPlacement.Auto, 10, 0)]
    [InlineData(PipeBinaryPlacement.Auto, 5000, 1)]
    [InlineData(PipeBinaryPlacement.Memory, 5000, 0)]
    [InlineData(PipeBinaryPlacement.File, 10, 1)]
    public async Task Writer_PlacesContentAndReadsItBack(PipeBinaryPlacement placement, int size, int files)
    {
        await using var store = new PipeExecutionBinaryStore(1000, _tempRoot);
        var content = Enumerable.Range(0, size).Select(i => (byte)i).ToArray();

        PipeBinaryRef reference;
        await using (var writer = await store.CreateAsync("data.bin", "application/octet-stream", placement))
        {
            // in pieces, as a node writing records would
            foreach (var chunk in content.Chunk(300))
            {
                await writer.Stream.WriteAsync(chunk);
            }
            reference = await writer.CompleteAsync();
        }

        Assert.Equal(size, reference.Length);
        Assert.Equal(files, FileCount());
        Assert.Equal(content, await ReadAllAsync(store, reference));
    }

    [Fact]
    public async Task StoreAsync_LargeContent_GoesToAFile()
    {
        await using var store = new PipeExecutionBinaryStore(1000, _tempRoot);
        var reference = await store.StoreAsync(new MemoryStream(new byte[4000]), "a.bin", "application/octet-stream");

        Assert.Equal(4000, reference.Length);
        Assert.Equal(1, FileCount());
    }

    [Fact]
    public async Task Writer_DisposedWithoutComplete_LeavesNoFile()
    {
        await using var store = new PipeExecutionBinaryStore(1000, _tempRoot);
        await using (var writer = await store.CreateAsync("a.bin", "application/octet-stream", PipeBinaryPlacement.File))
        {
            await writer.Stream.WriteAsync(new byte[100]);
        }

        Assert.Equal(0, FileCount());
    }

    [Fact]
    public async Task Dispose_DeletesTheFolder()
    {
        var store = new PipeExecutionBinaryStore(10, _tempRoot);
        await store.StoreAsync(new MemoryStream(new byte[100]), "a.bin", "application/octet-stream");
        Assert.Single(Directory.GetDirectories(Root));

        await store.DisposeAsync();

        Assert.Empty(Directory.GetDirectories(Root));
    }

    [Fact]
    public async Task Sweep_KeepsFoldersInUse_DeletesAbandonedOnes()
    {
        await using var running = new PipeExecutionBinaryStore(10, _tempRoot);
        await running.StoreAsync(new MemoryStream(new byte[100]), "a.bin", "application/octet-stream");

        // a run of a process that stopped: lock file, but nobody holds it
        var abandoned = Directory.CreateDirectory(Path.Combine(Root, "abandoned")).FullName;
        await File.WriteAllTextAsync(Path.Combine(abandoned, PipeExecutionBinaryStore.LockFileName), "");
        // an older version without lock file: deleted only when old enough
        var young = Directory.CreateDirectory(Path.Combine(Root, "young")).FullName;
        var old = Directory.CreateDirectory(Path.Combine(Root, "old")).FullName;
        Directory.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddHours(-2));

        var deleted = PipeExecutionBinaryStore.Sweep(Root, TimeSpan.FromHours(1), DateTimeOffset.UtcNow);

        Assert.Equal(2, deleted);
        Assert.False(Directory.Exists(abandoned));
        Assert.False(Directory.Exists(old));
        Assert.True(Directory.Exists(young));
        Assert.Equal(1, FileCount());
    }

    [Fact]
    public async Task DefaultImplementation_BuffersAndStores()
    {
        IPipeBinaryStore store = new OldStore();
        await using var writer = await store.CreateAsync("a.txt", "text/plain");
        await writer.Stream.WriteAsync("hello"u8.ToArray());
        var reference = await writer.CompleteAsync();

        Assert.Equal("hello"u8.ToArray(), await ReadAllAsync(store, reference));
    }

    /// <summary>A store written before <see cref="IPipeBinaryStore.CreateAsync"/> existed.</summary>
    private sealed class OldStore : IPipeBinaryStore
    {
        private readonly Dictionary<string, byte[]> _content = new();

        public async Task<PipeBinaryRef> StoreAsync(Stream content, string fileName, string mimeType, CancellationToken cancellationToken = default)
        {
            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken);
            var id = Guid.NewGuid().ToString("N");
            _content[id] = buffer.ToArray();
            return new PipeBinaryRef(id, fileName, mimeType, buffer.Length);
        }

        public Task<Stream> OpenReadAsync(PipeBinaryRef reference, CancellationToken cancellationToken = default)
            => Task.FromResult<Stream>(new MemoryStream(_content[reference.Id]));
    }
}
