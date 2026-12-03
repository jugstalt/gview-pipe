using gView.Pipe.Abstraction;
using gView.Pipe.Abstraction.Data;
using System.Collections.Concurrent;

namespace gView.Pipe.Core.Engine;

/// <summary>
/// Binary store scoped to one execution; temp files are deleted when the execution ends. While the execution
/// runs its temp folder holds an open lock file, so <see cref="PipeTempCleanup"/> can tell abandoned folders
/// (the process ended during a run) from those in use (ADR 0047).
/// </summary>
internal sealed class PipeExecutionBinaryStore : IPipeBinaryStore, IAsyncDisposable
{
    public const string FolderName = "gview-pipe";
    public const string LockFileName = ".lock";

    private readonly ConcurrentDictionary<string, ArraySegment<byte>> _memory = new();
    private readonly ConcurrentDictionary<string, string> _files = new();
    private readonly long _memoryThreshold;
    private readonly string _tempFolder;
    private readonly object _sync = new();
    private FileStream? _lock;

    public PipeExecutionBinaryStore(long memoryThreshold, string? tempRoot)
    {
        _memoryThreshold = memoryThreshold;
        _tempFolder = Path.Combine(RootOf(tempRoot), Guid.NewGuid().ToString("N"));
    }

    /// <summary>The folder below which the executions keep their temp folders.</summary>
    static public string RootOf(string? tempRoot) => Path.Combine(tempRoot ?? Path.GetTempPath(), FolderName);

    /// <summary>Content prepared before the execution started (e.g. webhook uploads), under its existing reference id.</summary>
    public async Task AddAsync(string id, byte[] content, CancellationToken cancellationToken)
    {
        if (content.Length <= _memoryThreshold)
        {
            _memory[id] = content;
            return;
        }

        var path = Path.Combine(EnsureFolder(), id);
        await File.WriteAllBytesAsync(path, content, cancellationToken);
        _files[id] = path;
    }

    public async Task<PipeBinaryRef> StoreAsync(Stream content, string fileName, string mimeType, CancellationToken cancellationToken = default)
    {
        // copied piece by piece: large content goes to its file without being held in memory first
        await using var writer = await CreateAsync(fileName, mimeType, PipeBinaryPlacement.Auto, cancellationToken);
        await content.CopyToAsync(writer.Stream, cancellationToken);
        return await writer.CompleteAsync(cancellationToken);
    }

    public Task<PipeBinaryWriter> CreateAsync(string fileName, string mimeType, PipeBinaryPlacement placement = PipeBinaryPlacement.Auto, CancellationToken cancellationToken = default)
        => Task.FromResult<PipeBinaryWriter>(new Writer(this, fileName, mimeType, placement));

    public Task<Stream> OpenReadAsync(PipeBinaryRef reference, CancellationToken cancellationToken = default)
    {
        if (_memory.TryGetValue(reference.Id, out var bytes))
        {
            return Task.FromResult<Stream>(new MemoryStream(bytes.Array!, bytes.Offset, bytes.Count, writable: false));
        }
        if (_files.TryGetValue(reference.Id, out var path))
        {
            return Task.FromResult<Stream>(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan));
        }

        throw new PipeException($"Binary '{reference.FileName}' ({reference.Id}) is not available in this execution");
    }

    public ValueTask DisposeAsync()
    {
        _memory.Clear();
        lock (_sync)
        {
            _lock?.Dispose();
            _lock = null;
        }
        try
        {
            if (Directory.Exists(_tempFolder))
            {
                Directory.Delete(_tempFolder, recursive: true);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        return ValueTask.CompletedTask;
    }

    /// <summary>Creates the temp folder with its lock file on first use.</summary>
    private string EnsureFolder()
    {
        lock (_sync)
        {
            if (_lock is null)
            {
                Directory.CreateDirectory(_tempFolder);
                _lock = new FileStream(Path.Combine(_tempFolder, LockFileName), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
            }
            return _tempFolder;
        }
    }

    /// <summary>
    /// Deletes the temp folders of executions that ended without cleaning up, e.g. because the process stopped:
    /// those whose lock file nobody holds, and those without one (older versions) that are older than
    /// <paramref name="minAgeWithoutLock"/>. Folders in use are left alone, whichever process uses them.
    /// </summary>
    /// <returns>The number of folders deleted.</returns>
    static public int Sweep(string root, TimeSpan minAgeWithoutLock, DateTimeOffset now)
    {
        if (!Directory.Exists(root))
        {
            return 0;
        }

        var deleted = 0;
        foreach (var folder in Directory.EnumerateDirectories(root))
        {
            try
            {
                var lockFile = Path.Combine(folder, LockFileName);
                if (File.Exists(lockFile))
                {
                    // held by a running execution of this or another process: sharing violation (Windows) or flock (Unix)
                    using (new FileStream(lockFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                }
                else if (now - Directory.GetLastWriteTimeUtc(folder) < minAgeWithoutLock)
                {
                    // just being created, or of a run of an older version that may still go on
                    continue;
                }

                Directory.Delete(folder, recursive: true);
                deleted++;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return deleted;
    }

    /// <summary>Writes into memory, or into a file of the execution once the content is larger than the threshold.</summary>
    private sealed class Writer : PipeBinaryWriter
    {
        private readonly PipeExecutionBinaryStore _store;
        private readonly string _id = Guid.NewGuid().ToString("N");
        private readonly string _fileName;
        private readonly string _mimeType;
        private readonly SpillStream _stream;
        private bool _completed;

        public Writer(PipeExecutionBinaryStore store, string fileName, string mimeType, PipeBinaryPlacement placement)
        {
            _store = store;
            _fileName = fileName;
            _mimeType = mimeType;
            var threshold = placement switch
            {
                PipeBinaryPlacement.Memory => long.MaxValue,
                PipeBinaryPlacement.File => -1,
                _ => store._memoryThreshold
            };
            _stream = new SpillStream(threshold, () => Path.Combine(store.EnsureFolder(), _id));
        }

        public override Stream Stream => _stream;

        public override async Task<PipeBinaryRef> CompleteAsync(CancellationToken cancellationToken = default)
        {
            if (_completed)
            {
                throw new InvalidOperationException("The binary is already complete");
            }
            _completed = true;

            var length = _stream.Length;
            if (_stream.Memory is { } memory)
            {
                _store._memory[_id] = new ArraySegment<byte>(memory.GetBuffer(), 0, (int)memory.Length);
            }
            else
            {
                await _stream.CloseFileAsync();
                _store._files[_id] = _stream.FilePath!;
            }
            return new PipeBinaryRef(_id, _fileName, _mimeType, length);
        }

        public override async ValueTask DisposeAsync()
        {
            if (_completed)
            {
                return;
            }
            _completed = true;
            await _stream.CloseFileAsync();
            if (_stream.FilePath is { } path)
            {
                try
                {
                    File.Delete(path);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    /// <summary>A write-only stream in memory that moves to a file when it grows beyond a threshold.</summary>
    private sealed class SpillStream : Stream
    {
        private readonly long _threshold;
        private readonly Func<string> _createPath;
        private MemoryStream? _memory = new();
        private FileStream? _file;
        private long _length;

        public SpillStream(long threshold, Func<string> createPath)
        {
            _threshold = threshold;
            _createPath = createPath;
            if (threshold < 0)
            {
                Spill();
            }
        }

        public MemoryStream? Memory => _memory;
        public string? FilePath { get; private set; }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _length;
        public override long Position { get => _length; set => throw new NotSupportedException(); }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Before(buffer.Length);
            if (_memory is not null)
            {
                _memory.Write(buffer);
            }
            else
            {
                _file!.Write(buffer);
            }
            _length += buffer.Length;
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Before(buffer.Length);
            if (_memory is not null)
            {
                _memory.Write(buffer.Span);
            }
            else
            {
                await _file!.WriteAsync(buffer, cancellationToken);
            }
            _length += buffer.Length;
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush() => _file?.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) => _file?.FlushAsync(cancellationToken) ?? Task.CompletedTask;

        public async Task CloseFileAsync()
        {
            if (_file is not null)
            {
                await _file.DisposeAsync();
                _file = null;
            }
        }

        private void Before(int count)
        {
            if (_memory is not null && _length + count > _threshold)
            {
                Spill();
            }
        }

        private void Spill()
        {
            FilePath = _createPath();
            _file = new FileStream(FilePath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16);
            if (_memory is not null)
            {
                _file.Write(_memory.GetBuffer(), 0, (int)_memory.Length);
                _memory = null;
            }
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
