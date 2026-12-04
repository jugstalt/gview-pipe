using gView.Pipe.Abstraction;
using gView.Pipe.Abstraction.Data;
using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace gView.Pipe.Core.Records;

/// <summary>
/// The file of a record set in the binary store of an execution (ADR 0049, from <c>GPFS</c> of gView ADR 0006). It lives
/// only as long as the run, so the format is internal: a header (<c>PPRS</c>, version), then entries that each start
/// with a marker byte: 2 names a binary field (name and type, numbered from 0 in the order they come), 1 is a record
/// (the JSON as UTF-8, the number of binary fields, then per field its number and bytes); a 0 byte ends the file.
/// Lengths are 7-bit encoded.
/// </summary>
static internal class PipeRecordFile
{
    static private readonly byte[] Magic = "PPRS"u8.ToArray();
    private const byte Version = 1;
    private const byte RecordMarker = 1;
    private const byte FieldMarker = 2;
    private const byte EndMarker = 0;

    public const string FileName = "records.prs";
    public const string MimeType = "application/x-gview-pipe-records";

    internal sealed class Writer : IDisposable
    {
        private readonly BufferedStream _buffered;
        private readonly BinaryWriter _writer;
        private readonly ArrayBufferWriter<byte> _json = new();
        private readonly Utf8JsonWriter _jsonWriter;
        private readonly Dictionary<(string Name, string Type), int> _fields = new();

        /// <param name="stream">The stream of the binary; it stays open, the binary store owns it.</param>
        public Writer(Stream stream)
        {
            _buffered = new BufferedStream(stream, 1 << 16);
            _writer = new BinaryWriter(_buffered, Encoding.UTF8, leaveOpen: true);
            _jsonWriter = new Utf8JsonWriter(_json);
            _writer.Write(Magic);
            _writer.Write(Version);
        }

        public void Add(PipeRecord record)
        {
            var numbers = record.Binary.Count == 0 ? null : new int[record.Binary.Count];
            var i = 0;
            foreach (var (name, binary) in record.Binary)
            {
                if (!_fields.TryGetValue((name, binary.Type), out var number))
                {
                    number = _fields.Count;
                    _fields[(name, binary.Type)] = number;
                    _writer.Write(FieldMarker);
                    _writer.Write(name);
                    _writer.Write(binary.Type);
                }
                numbers![i++] = number;
            }

            _writer.Write(RecordMarker);
            _json.ResetWrittenCount();
            _jsonWriter.Reset();
            record.Json.WriteTo(_jsonWriter);
            _jsonWriter.Flush();
            _writer.Write7BitEncodedInt(_json.WrittenCount);
            _writer.Write(_json.WrittenSpan);

            _writer.Write7BitEncodedInt(record.Binary.Count);
            i = 0;
            foreach (var (_, binary) in record.Binary)
            {
                _writer.Write7BitEncodedInt(numbers![i++]);
                _writer.Write7BitEncodedInt(binary.Data.Length);
                _writer.Write(binary.Data);
            }
        }

        /// <summary>Writes the end of the file.</summary>
        public void Finish()
        {
            _writer.Write(EndMarker);
            _writer.Flush();
            _buffered.Flush();
        }

        public void Dispose()
        {
            _jsonWriter.Dispose();
            _writer.Dispose();
        }
    }

    internal sealed class Reader : IDisposable
    {
        private readonly BinaryReader _reader;
        private readonly List<(string Name, string Type)> _fields = new();
        private byte[] _buffer = new byte[1024];

        public Reader(Stream stream)
        {
            _reader = new BinaryReader(new BufferedStream(stream, 1 << 16), Encoding.UTF8, leaveOpen: false);
            var magic = _reader.ReadBytes(Magic.Length);
            if (!magic.AsSpan().SequenceEqual(Magic))
            {
                throw new PipeException("The binary is not the file of a record set");
            }
            var version = _reader.ReadByte();
            if (version != Version)
            {
                throw new PipeException($"The file of the record set has version {version}; this version of gView.Pipe reads version {Version}");
            }
        }

        /// <summary>The JSON and binary fields of the next record, or null at the end.</summary>
        public (JsonObject Json, Dictionary<string, PipeRecordBinary> Binary)? Next()
        {
            while (true)
            {
                var marker = _reader.ReadByte();
                switch (marker)
                {
                    case EndMarker:
                        return null;

                    case FieldMarker:
                        _fields.Add((_reader.ReadString(), _reader.ReadString()));
                        continue;

                    case RecordMarker:
                        var length = _reader.Read7BitEncodedInt();
                        if (_buffer.Length < length)
                        {
                            _buffer = new byte[Math.Max(length, _buffer.Length * 2)];
                        }
                        _reader.BaseStream.ReadExactly(_buffer, 0, length);
                        var json = JsonNode.Parse(_buffer.AsSpan(0, length)) as JsonObject ?? new JsonObject();

                        var count = _reader.Read7BitEncodedInt();
                        var binary = new Dictionary<string, PipeRecordBinary>(count);
                        for (var i = 0; i < count; i++)
                        {
                            var number = _reader.Read7BitEncodedInt();
                            if (number >= _fields.Count)
                            {
                                throw new PipeException("The file of the record set is damaged");
                            }
                            var (name, type) = _fields[number];
                            binary[name] = new PipeRecordBinary(type, _reader.ReadBytes(_reader.Read7BitEncodedInt()));
                        }
                        return (json, binary);

                    default:
                        throw new PipeException("The file of the record set is damaged");
                }
            }
        }

        public void Dispose() => _reader.Dispose();
    }
}
