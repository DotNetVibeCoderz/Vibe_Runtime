using System.Buffers;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// System.IO.Compression: DeflateStream / GZipStream / ZLibStream, ZipArchive,
// ZipFile and its extensions. The DEFLATE coding and the checksums are native
// (rustclr-bcl compression.rs, miniz_oxide); the framing is here.
//
// The streams work on whole buffers: a compressing stream collects what is
// written and compresses it when disposed (or flushed), a decompressing one
// inflates what its base stream holds on the first read. Simple, and what
// almost every program does -- but a stream far larger than memory is not
// streamed.
namespace System.IO.Compression
{
    public enum CompressionLevel { Optimal = 0, Fastest = 1, NoCompression = 2, SmallestSize = 3 }
    public enum CompressionMode { Decompress = 0, Compress = 1 }
    public enum ZipArchiveMode { Read = 0, Create = 1, Update = 2 }

    internal static class DeflatePal
    {
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] Deflate(byte[] data, int offset, int count, int level);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] Inflate(byte[] data, int offset, int count);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] InflateMember(byte[] data, int offset, int count, int[] used);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern uint Crc32(uint crc, byte[] data, int offset, int count);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern uint Adler32(uint adler, byte[] data, int offset, int count);

        internal static int Level(CompressionLevel level) => level switch
        {
            CompressionLevel.NoCompression => 0,
            CompressionLevel.Fastest => 1,
            CompressionLevel.SmallestSize => 9,
            _ => 6,
        };

        internal static byte[] ReadAll(Stream s)
        {
            var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        }
    }

    internal static class BrotliPal
    {
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] Compress(byte[] data, int offset, int count, int quality, int window);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] Decompress(byte[] data, int offset, int count, int[] state);

        internal static int Quality(CompressionLevel level) => level switch
        {
            CompressionLevel.NoCompression => 0,
            CompressionLevel.Fastest => 1,
            CompressionLevel.SmallestSize => 11,
            CompressionLevel.Optimal => 4,
            _ => throw new ArgumentException("Value was invalid.", nameof(level)),
        };

        internal static void Check(int quality, int window)
        {
            if ((uint)quality > 11) throw new ArgumentOutOfRangeException(nameof(quality), "Provided BrotliEncoder Quality of " + quality + " is not between the minimum value of 0 and the maximum value of 11.");
            if (window < 10 || window > 24) throw new ArgumentOutOfRangeException(nameof(window), "Provided BrotliEncoder Window of " + window + " is not between the minimum value of 10 and the maximum value of 24.");
        }
    }

    public enum ZLibCompressionStrategy { Default = 0, Filtered = 1, HuffmanOnly = 2, RunLengthEncoding = 3, Fixed = 4 }

    public sealed class ZLibCompressionOptions
    {
        int _level = -1;
        ZLibCompressionStrategy _strategy;
        public int CompressionLevel
        {
            get => _level;
            set => _level = value is < -1 or > 9 ? throw new ArgumentOutOfRangeException(nameof(value)) : value;
        }
        public ZLibCompressionStrategy CompressionStrategy
        {
            get => _strategy;
            set => _strategy = (uint)value > 4 ? throw new ArgumentOutOfRangeException(nameof(value)) : value;
        }
        internal static int Of(ZLibCompressionOptions options) =>
            options == null ? throw new ArgumentNullException("compressionOptions") : options._level < 0 ? 6 : options._level;
    }

    public sealed class BrotliCompressionOptions
    {
        int _quality = 4;
        public int Quality
        {
            get => _quality;
            set => _quality = (uint)value > 11 ? throw new ArgumentOutOfRangeException(nameof(value)) : value;
        }
    }

    /// <summary>What the streams share; only the framing differs.</summary>
    public abstract class CompressionStreamBase : Stream
    {
        internal const int Raw = 0, GZip = 1, ZLib = 2, Brotli = 3;
        private readonly Stream _base;
        private readonly bool _leaveOpen;
        private readonly CompressionMode _mode;
        private readonly int _level;
        private readonly int _format;
        private MemoryStream _pending;
        private byte[] _out;
        private int _at;
        private bool _disposed;

        internal CompressionStreamBase(Stream stream, CompressionMode mode, bool leaveOpen, int format)
            : this(stream, mode, 6, leaveOpen, format) { }

        internal CompressionStreamBase(Stream stream, CompressionLevel level, bool leaveOpen, int format)
            : this(stream, CompressionMode.Compress, format == Brotli ? BrotliPal.Quality(level) : DeflatePal.Level(level), leaveOpen, format) { }

        internal CompressionStreamBase(Stream stream, CompressionMode mode, int level, bool leaveOpen, int format)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            if (mode == CompressionMode.Compress && !stream.CanWrite) throw new ArgumentException("The base stream is not writable.", nameof(stream));
            if (mode == CompressionMode.Decompress && !stream.CanRead) throw new ArgumentException("The base stream is not readable.", nameof(stream));
            _base = stream; _mode = mode; _level = level; _leaveOpen = leaveOpen; _format = format;
            if (mode == CompressionMode.Compress) _pending = new MemoryStream();
        }

        public Stream BaseStream => _base;
        public override bool CanRead => !_disposed && _mode == CompressionMode.Decompress;
        public override bool CanWrite => !_disposed && _mode == CompressionMode.Compress;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (_disposed) throw new ObjectDisposedException(GetType().Name);
            if (_mode != CompressionMode.Compress) throw new InvalidOperationException("Writing is not supported on a decompressing stream.");
            _pending.Write(buffer, offset, count);
        }

        public override void Flush()
        {
            if (_disposed) return;
            _base.Flush();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_disposed) throw new ObjectDisposedException(GetType().Name);
            if (_mode != CompressionMode.Decompress) throw new InvalidOperationException("Reading is not supported on a compressing stream.");
            if (_out == null) _out = Decode(DeflatePal.ReadAll(_base));
            return Take(buffer.AsSpan(offset, count));
        }

        private int Take(Span<byte> to)
        {
            int n = Math.Min(to.Length, _out.Length - _at);
            if (n <= 0) return 0;
            _out.AsSpan(_at, n).CopyTo(to);
            _at += n;
            return n;
        }

        // A server refuses blocking calls on its streams, so what is awaited
        // here awaits the stream under it too.
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_disposed) throw new ObjectDisposedException(GetType().Name);
            if (_mode != CompressionMode.Decompress) throw new InvalidOperationException("Reading is not supported on a compressing stream.");
            if (_out == null)
            {
                var all = new MemoryStream();
                await _base.CopyToAsync(all, cancellationToken).ConfigureAwait(false);
                _out = Decode(all.ToArray());
            }
            return Take(buffer.Span);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(new Memory<byte>(buffer, offset, count), cancellationToken).AsTask();

        public override Task FlushAsync(CancellationToken cancellationToken) => _disposed ? Task.CompletedTask : _base.FlushAsync(cancellationToken);

        public override async ValueTask DisposeAsync()
        {
            if (!_disposed)
            {
                _disposed = true;
                if (_mode == CompressionMode.Compress)
                {
                    byte[] body = Encode();
                    await _base.WriteAsync(body, 0, body.Length, CancellationToken.None).ConfigureAwait(false);
                    await _base.FlushAsync(CancellationToken.None).ConfigureAwait(false);
                }
                if (!_leaveOpen) await _base.DisposeAsync().ConfigureAwait(false);
            }
            GC.SuppressFinalize(this);
        }

        public override int ReadByte()
        {
            var one = new byte[1];
            return Read(one, 0, 1) == 1 ? one[0] : -1;
        }

        private byte[] Decode(byte[] d)
        {
            if (_format == Raw) return DeflatePal.Inflate(d, 0, d.Length);
            if (_format == Brotli)
            {
                if (d.Length == 0) return d;
                var state = new int[2];
                byte[] plain = BrotliPal.Decompress(d, 0, d.Length, state);
                if (state[0] != 1) throw state[0] == 2
                    ? new InvalidDataException("Decoder ran into truncated data.")
                    : new InvalidOperationException("Decoder ran into invalid data.");
                return plain;
            }
            if (_format == ZLib)
            {
                if (d.Length < 6 || (d[0] & 0x0F) != 8 || ((d[0] << 8) | d[1]) % 31 != 0)
                    throw new InvalidDataException("The zlib header is not valid.");
                int start = (d[1] & 0x20) != 0 ? 6 : 2;
                return DeflatePal.Inflate(d, start, d.Length - start - 4);
            }
            // gzip: one or more members, each header + deflate + crc + size.
            var all = new MemoryStream();
            int at = 0;
            var used = new int[1];
            while (at + 18 <= d.Length && d[at] == 0x1F && d[at + 1] == 0x8B)
            {
                if (d[at + 2] != 8) throw new InvalidDataException("The gzip stream uses an unknown compression method.");
                byte flags = d[at + 3];
                int p = at + 10;
                if ((flags & 4) != 0) p += 2 + (d[p] | (d[p + 1] << 8));
                if ((flags & 8) != 0) { while (p < d.Length && d[p] != 0) p++; p++; }
                if ((flags & 16) != 0) { while (p < d.Length && d[p] != 0) p++; p++; }
                if ((flags & 2) != 0) p += 2;
                if (p >= d.Length) throw new InvalidDataException("The gzip header is truncated.");
                byte[] member = DeflatePal.InflateMember(d, p, d.Length - p, used);
                p += used[0];
                if (p + 8 > d.Length) throw new InvalidDataException("The gzip stream is truncated.");
                uint crc = (uint)(d[p] | (d[p + 1] << 8) | (d[p + 2] << 16) | (d[p + 3] << 24));
                if (DeflatePal.Crc32(0, member, 0, member.Length) != crc) throw new InvalidDataException("The gzip CRC does not match the data.");
                all.Write(member, 0, member.Length);
                at = p + 8;
            }
            if (at == 0) throw new InvalidDataException("The magic number in GZip header is not correct. Make sure you are passing in a GZip stream.");
            return all.ToArray();
        }

        private byte[] Encode()
        {
            byte[] data = _pending.ToArray();
            if (_format == Brotli) return BrotliPal.Compress(data, 0, data.Length, _level, 22);
            byte[] body = DeflatePal.Deflate(data, 0, data.Length, _level);
            if (_format == Raw) return body;
            var all = new MemoryStream(body.Length + 18);
            if (_format == GZip)
            {
                all.Write(new byte[] { 0x1F, 0x8B, 8, 0, 0, 0, 0, 0, (byte)(_level >= 9 ? 2 : _level <= 1 ? 4 : 0), 255 }, 0, 10);
                all.Write(body, 0, body.Length);
                WriteLe(all, DeflatePal.Crc32(0, data, 0, data.Length));
                WriteLe(all, (uint)data.Length);
            }
            else
            {
                all.WriteByte(0x78);
                all.WriteByte(_level >= 7 ? (byte)0xDA : _level <= 1 ? (byte)0x01 : (byte)0x9C);
                all.Write(body, 0, body.Length);
                uint a = DeflatePal.Adler32(1, data, 0, data.Length);
                all.WriteByte((byte)(a >> 24)); all.WriteByte((byte)(a >> 16)); all.WriteByte((byte)(a >> 8)); all.WriteByte((byte)a);
            }
            return all.ToArray();
        }

        private static void WriteLe(Stream to, uint v)
        {
            to.WriteByte((byte)v); to.WriteByte((byte)(v >> 8)); to.WriteByte((byte)(v >> 16)); to.WriteByte((byte)(v >> 24));
        }

        protected override void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                _disposed = true;
                if (_mode == CompressionMode.Compress) { byte[] body = Encode(); _base.Write(body, 0, body.Length); _base.Flush(); }
                if (!_leaveOpen) _base.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    public class DeflateStream : CompressionStreamBase
    {
        public DeflateStream(Stream stream, CompressionMode mode) : base(stream, mode, false, Raw) { }
        public DeflateStream(Stream stream, CompressionMode mode, bool leaveOpen) : base(stream, mode, leaveOpen, Raw) { }
        public DeflateStream(Stream stream, ZLibCompressionOptions compressionOptions, bool leaveOpen = false) : base(stream, CompressionMode.Compress, ZLibCompressionOptions.Of(compressionOptions), leaveOpen, Raw) { }
        public DeflateStream(Stream stream, CompressionLevel compressionLevel) : base(stream, compressionLevel, false, Raw) { }
        public DeflateStream(Stream stream, CompressionLevel compressionLevel, bool leaveOpen) : base(stream, compressionLevel, leaveOpen, Raw) { }
    }

    public class GZipStream : CompressionStreamBase
    {
        public GZipStream(Stream stream, CompressionMode mode) : base(stream, mode, false, GZip) { }
        public GZipStream(Stream stream, CompressionMode mode, bool leaveOpen) : base(stream, mode, leaveOpen, GZip) { }
        public GZipStream(Stream stream, ZLibCompressionOptions compressionOptions, bool leaveOpen = false) : base(stream, CompressionMode.Compress, ZLibCompressionOptions.Of(compressionOptions), leaveOpen, GZip) { }
        public GZipStream(Stream stream, CompressionLevel compressionLevel) : base(stream, compressionLevel, false, GZip) { }
        public GZipStream(Stream stream, CompressionLevel compressionLevel, bool leaveOpen) : base(stream, compressionLevel, leaveOpen, GZip) { }
    }

    public sealed class ZLibStream : CompressionStreamBase
    {
        public ZLibStream(Stream stream, CompressionMode mode) : base(stream, mode, false, ZLib) { }
        public ZLibStream(Stream stream, CompressionMode mode, bool leaveOpen) : base(stream, mode, leaveOpen, ZLib) { }
        public ZLibStream(Stream stream, ZLibCompressionOptions compressionOptions, bool leaveOpen = false) : base(stream, CompressionMode.Compress, ZLibCompressionOptions.Of(compressionOptions), leaveOpen, ZLib) { }
        public ZLibStream(Stream stream, CompressionLevel compressionLevel) : base(stream, compressionLevel, false, ZLib) { }
        public ZLibStream(Stream stream, CompressionLevel compressionLevel, bool leaveOpen) : base(stream, compressionLevel, leaveOpen, ZLib) { }
    }

    public sealed class BrotliStream : CompressionStreamBase
    {
        public BrotliStream(Stream stream, CompressionMode mode) : this(stream, mode, false) { }
        public BrotliStream(Stream stream, CompressionMode mode, bool leaveOpen) : base(stream, mode, 4, leaveOpen, Brotli) { }
        public BrotliStream(Stream stream, CompressionLevel compressionLevel) : base(stream, compressionLevel, false, Brotli) { }
        public BrotliStream(Stream stream, CompressionLevel compressionLevel, bool leaveOpen) : base(stream, compressionLevel, leaveOpen, Brotli) { }
        public BrotliStream(Stream stream, BrotliCompressionOptions compressionOptions, bool leaveOpen = false)
            : base(stream, CompressionMode.Compress, (compressionOptions ?? throw new ArgumentNullException(nameof(compressionOptions))).Quality, leaveOpen, Brotli) { }
    }

    /// <summary>Keeps what it is given and encodes it with the last block.</summary>
    public struct BrotliEncoder : IDisposable
    {
        readonly int _quality, _window;
        readonly bool _made;
        MemoryStream _in;
        byte[] _out;
        int _at;
        bool _disposed;

        public BrotliEncoder(int quality, int window)
        {
            BrotliPal.Check(quality, window);
            _quality = quality; _window = window; _made = true;
            _in = null; _out = null; _at = 0; _disposed = false;
        }

        public void Dispose() { _disposed = true; _in = null; _out = null; }

        public static int GetMaxCompressedLength(int inputSize)
        {
            if (inputSize < 0 || inputSize > 2147483132) throw new ArgumentOutOfRangeException(nameof(inputSize));
            if (inputSize == 0) return 1;
            int blocks = inputSize >> 24, tail = inputSize & 0xFFFFFF;
            return inputSize + 2 + 4 * blocks + (tail > 1 << 20 ? 4 : 3) + 1;
        }

        public OperationStatus Compress(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesConsumed, out int bytesWritten, bool isFinalBlock)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(BrotliEncoder), "Can not access a closed Encoder.");
            bytesConsumed = bytesWritten = 0;
            if (_out == null)
            {
                _in ??= new MemoryStream();
                _in.Write(source.ToArray(), 0, source.Length);
                bytesConsumed = source.Length;
                if (!isFinalBlock) return OperationStatus.Done;
                byte[] data = _in.ToArray();
                _out = BrotliPal.Compress(data, 0, data.Length, _made ? _quality : 4, _made ? _window : 22);
            }
            bytesWritten = Math.Min(destination.Length, _out.Length - _at);
            _out.AsSpan(_at, bytesWritten).CopyTo(destination);
            _at += bytesWritten;
            return _at == _out.Length ? OperationStatus.Done : OperationStatus.DestinationTooSmall;
        }

        public OperationStatus Flush(Span<byte> destination, out int bytesWritten)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(BrotliEncoder), "Can not access a closed Encoder.");
            bytesWritten = 0;
            return OperationStatus.Done;
        }

        public static bool TryCompress(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesWritten) => TryCompress(source, destination, out bytesWritten, 4, 22);

        public static bool TryCompress(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesWritten, int quality, int window)
        {
            BrotliPal.Check(quality, window);
            byte[] body = BrotliPal.Compress(source.ToArray(), 0, source.Length, quality, window);
            bytesWritten = 0;
            if (body.Length > destination.Length) return false;
            body.AsSpan().CopyTo(destination);
            bytesWritten = body.Length;
            return true;
        }
    }

    /// <summary>Decodes from the start again with every piece it gets.</summary>
    public struct BrotliDecoder : IDisposable
    {
        MemoryStream _in;
        byte[] _out;
        int _at, _state;
        bool _disposed;

        public void Dispose() { _disposed = true; _in = null; _out = null; }

        public OperationStatus Decompress(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesConsumed, out int bytesWritten)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(BrotliDecoder), "Can not access a closed Decoder.");
            bytesConsumed = bytesWritten = 0;
            if (_state == -1) return OperationStatus.InvalidData;
            if (_state != 1 && (source.Length > 0 || _out == null))
            {
                _in ??= new MemoryStream();
                long before = _in.Length;
                _in.Write(source.ToArray(), 0, source.Length);
                byte[] data = _in.ToArray();
                var state = new int[2];
                _out = BrotliPal.Decompress(data, 0, data.Length, state);
                _state = state[0] == 0 ? -1 : state[0];
                if (_state == -1) return OperationStatus.InvalidData;
                bytesConsumed = _state == 1 ? (int)(state[1] - before) : source.Length;
            }
            bytesWritten = Math.Min(destination.Length, _out.Length - _at);
            _out.AsSpan(_at, bytesWritten).CopyTo(destination);
            _at += bytesWritten;
            return _at < _out.Length ? OperationStatus.DestinationTooSmall : _state == 1 ? OperationStatus.Done : OperationStatus.NeedMoreData;
        }

        public static bool TryDecompress(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesWritten)
        {
            var state = new int[2];
            byte[] plain = BrotliPal.Decompress(source.ToArray(), 0, source.Length, state);
            bytesWritten = Math.Min(plain.Length, destination.Length);
            plain.AsSpan(0, bytesWritten).CopyTo(destination);
            return state[0] == 1 && plain.Length <= destination.Length;
        }
    }

    // ------------------------------------------------------------------ zip

    public class ZipArchive : IDisposable
    {
        private readonly Stream _stream;
        private readonly bool _leaveOpen;
        private readonly Encoding _names;
        private readonly List<ZipArchiveEntry> _entries = new List<ZipArchiveEntry>();
        private bool _disposed;

        public ZipArchive(Stream stream) : this(stream, ZipArchiveMode.Read, false, null) { }
        public ZipArchive(Stream stream, ZipArchiveMode mode) : this(stream, mode, false, null) { }
        public ZipArchive(Stream stream, ZipArchiveMode mode, bool leaveOpen) : this(stream, mode, leaveOpen, null) { }
        public ZipArchive(Stream stream, ZipArchiveMode mode, bool leaveOpen, Encoding entryNameEncoding)
        {
            _stream = stream ?? throw new ArgumentNullException(nameof(stream));
            Mode = mode;
            _leaveOpen = leaveOpen;
            _names = entryNameEncoding ?? Encoding.UTF8;
            if (mode == ZipArchiveMode.Read || (mode == ZipArchiveMode.Update && stream.Length > 0)) ReadDirectory();
        }

        public ZipArchiveMode Mode { get; }
        public string Comment { get; set; } = "";

        public ReadOnlyCollection<ZipArchiveEntry> Entries
        {
            get
            {
                if (Mode == ZipArchiveMode.Create) throw new NotSupportedException("Cannot access entries in Create mode.");
                return new ReadOnlyCollection<ZipArchiveEntry>(_entries);
            }
        }

        public ZipArchiveEntry GetEntry(string entryName)
        {
            if (Mode == ZipArchiveMode.Create) throw new NotSupportedException("Cannot access entries in Create mode.");
            foreach (var e in _entries) if (e.FullName == entryName) return e;
            return null;
        }

        public ZipArchiveEntry CreateEntry(string entryName) => CreateEntry(entryName, CompressionLevel.Optimal);

        public ZipArchiveEntry CreateEntry(string entryName, CompressionLevel compressionLevel)
        {
            if (string.IsNullOrEmpty(entryName)) throw new ArgumentException("The entry name cannot be empty.", nameof(entryName));
            if (Mode == ZipArchiveMode.Read) throw new NotSupportedException("Cannot create entries on an archive opened in read mode.");
            var e = new ZipArchiveEntry(this, entryName, compressionLevel);
            _entries.Add(e);
            return e;
        }

        internal void Remove(ZipArchiveEntry e) => _entries.Remove(e);

        internal byte[] Raw(long offset, long length)
        {
            _stream.Position = offset;
            var b = new byte[length];
            int got = 0;
            while (got < length) { int n = _stream.Read(b, got, (int)(length - got)); if (n <= 0) throw new InvalidDataException("The archive is truncated."); got += n; }
            return b;
        }

        private static ushort U16(byte[] b, int at) => (ushort)(b[at] | (b[at + 1] << 8));
        private static uint U32(byte[] b, int at) => (uint)(b[at] | (b[at + 1] << 8) | (b[at + 2] << 16) | (b[at + 3] << 24));

        private void ReadDirectory()
        {
            if (!_stream.CanSeek) throw new NotSupportedException("Reading a zip archive needs a seekable stream here.");
            long length = _stream.Length;
            int tailLen = (int)Math.Min(length, 65535 + 22);
            byte[] tail = Raw(length - tailLen, tailLen);
            int eocd = -1;
            for (int i = tailLen - 22; i >= 0; i--)
                if (tail[i] == 0x50 && tail[i + 1] == 0x4B && tail[i + 2] == 5 && tail[i + 3] == 6) { eocd = i; break; }
            if (eocd < 0) throw new InvalidDataException("End of Central Directory record could not be found.");
            long count = U16(tail, eocd + 10);
            long cdSize = U32(tail, eocd + 12);
            long cdOffset = U32(tail, eocd + 16);
            int commentLen = U16(tail, eocd + 20);
            if (commentLen > 0 && eocd + 22 + commentLen <= tailLen) Comment = _names.GetString(tail, eocd + 22, commentLen);
            // zip64: the locator sits just before the end record
            if ((cdOffset == 0xFFFFFFFF || count == 0xFFFF) && eocd >= 20 && U32(tail, eocd - 20) == 0x07064B50)
            {
                long loc = (long)(U32(tail, eocd - 12) | ((ulong)U32(tail, eocd - 8) << 32));
                byte[] z = Raw(loc, 56);
                count = (long)(U32(z, 32) | ((ulong)U32(z, 36) << 32));
                cdSize = (long)(U32(z, 40) | ((ulong)U32(z, 44) << 32));
                cdOffset = (long)(U32(z, 48) | ((ulong)U32(z, 52) << 32));
            }
            byte[] cd = Raw(cdOffset, cdSize);
            int p = 0;
            for (long k = 0; k < count && p + 46 <= cd.Length; k++)
            {
                if (U32(cd, p) != 0x02014B50) throw new InvalidDataException("A central directory entry is corrupt.");
                ushort flags = U16(cd, p + 8), method = U16(cd, p + 10), time = U16(cd, p + 12), date = U16(cd, p + 14);
                uint crc = U32(cd, p + 16);
                long csize = U32(cd, p + 20), usize = U32(cd, p + 24);
                int nameLen = U16(cd, p + 28), extraLen = U16(cd, p + 30), commentLen2 = U16(cd, p + 32);
                uint external = U32(cd, p + 38);
                long local = U32(cd, p + 42);
                var enc = (flags & 0x800) != 0 ? Encoding.UTF8 : _names;
                string name = enc.GetString(cd, p + 46, nameLen);
                int x = p + 46 + nameLen, xend = x + extraLen;
                while (x + 4 <= xend)
                {
                    int id = U16(cd, x), size = U16(cd, x + 2), q = x + 4;
                    if (id == 1)
                    {
                        if (usize == 0xFFFFFFFF) { usize = (long)(U32(cd, q) | ((ulong)U32(cd, q + 4) << 32)); q += 8; }
                        if (csize == 0xFFFFFFFF) { csize = (long)(U32(cd, q) | ((ulong)U32(cd, q + 4) << 32)); q += 8; }
                        if (local == 0xFFFFFFFF) { local = (long)(U32(cd, q) | ((ulong)U32(cd, q + 4) << 32)); }
                    }
                    x += 4 + size;
                }
                string comment = commentLen2 > 0 ? enc.GetString(cd, xend, commentLen2) : "";
                _entries.Add(new ZipArchiveEntry(this, name, method, flags, crc, csize, usize, local, ZipArchiveEntry.FromDos(date, time), external, comment));
                p = xend + commentLen2;
            }
            if (Mode == ZipArchiveMode.Update) foreach (var e in _entries) e.LoadForUpdate();
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (_disposed) return;
            _disposed = true;
            if (disposing && Mode != ZipArchiveMode.Read) WriteAll();
            if (disposing && !_leaveOpen) _stream.Dispose();
        }

        private void WriteAll()
        {
            if (Mode == ZipArchiveMode.Update) { _stream.Position = 0; _stream.SetLength(0); }
            var central = new MemoryStream();
            long start = Mode == ZipArchiveMode.Update ? 0 : (_stream.CanSeek ? _stream.Position : 0);
            long written = 0;
            foreach (var e in _entries)
            {
                e.Prepare();
                byte[] name = Encoding.UTF8.GetBytes(e.FullName);
                bool utf8 = false;
                foreach (char c in e.FullName) if (c > 127) { utf8 = true; break; }
                ushort flags = (ushort)(utf8 ? 0x800 : 0);
                long localAt = start + written;
                var h = new MemoryStream();
                Le32(h, 0x04034B50); Le16(h, 20); Le16(h, flags); Le16(h, e.Method);
                Le16(h, e.DosTime); Le16(h, e.DosDate); Le32(h, e.Crc32);
                Le32(h, (uint)e.Packed.Length); Le32(h, (uint)e.Length); Le16(h, (ushort)name.Length); Le16(h, 0);
                h.Write(name, 0, name.Length);
                byte[] hb = h.ToArray();
                _stream.Write(hb, 0, hb.Length);
                _stream.Write(e.Packed, 0, e.Packed.Length);
                written += hb.Length + e.Packed.Length;
                byte[] comment = Encoding.UTF8.GetBytes(e.Comment ?? "");
                Le32(central, 0x02014B50); Le16(central, (ushort)(e.FullName.EndsWith("/") ? 0x031E : 0x0314)); Le16(central, 20);
                Le16(central, flags); Le16(central, e.Method); Le16(central, e.DosTime); Le16(central, e.DosDate);
                Le32(central, e.Crc32); Le32(central, (uint)e.Packed.Length); Le32(central, (uint)e.Length);
                Le16(central, (ushort)name.Length); Le16(central, 0); Le16(central, (ushort)comment.Length);
                Le16(central, 0); Le16(central, 0); Le32(central, (uint)e.ExternalAttributes); Le32(central, (uint)localAt);
                central.Write(name, 0, name.Length);
                central.Write(comment, 0, comment.Length);
            }
            byte[] cd = central.ToArray();
            _stream.Write(cd, 0, cd.Length);
            byte[] zc = Encoding.UTF8.GetBytes(Comment ?? "");
            var end = new MemoryStream();
            Le32(end, 0x06054B50); Le16(end, 0); Le16(end, 0);
            Le16(end, (ushort)_entries.Count); Le16(end, (ushort)_entries.Count);
            Le32(end, (uint)cd.Length); Le32(end, (uint)(start + written)); Le16(end, (ushort)zc.Length);
            end.Write(zc, 0, zc.Length);
            byte[] eb = end.ToArray();
            _stream.Write(eb, 0, eb.Length);
            _stream.Flush();
        }

        internal static void Le16(Stream s, ushort v) { s.WriteByte((byte)v); s.WriteByte((byte)(v >> 8)); }
        internal static void Le32(Stream s, uint v) { s.WriteByte((byte)v); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 24)); }
    }

    public class ZipArchiveEntry
    {
        private readonly CompressionLevel _level = CompressionLevel.Optimal;
        private readonly long _localOffset = -1;
        private readonly ushort _flags;
        private byte[] _data;          // uncompressed contents, once known
        private MemoryStream _writing; // an Open() stream in Create / Update mode
        internal byte[] Packed = Array.Empty<byte>();
        internal ushort Method;

        internal ZipArchiveEntry(ZipArchive archive, string name, CompressionLevel level)
        {
            Archive = archive; FullName = name; _level = level;
            LastWriteTime = DateTime.Now;
            _data = Array.Empty<byte>();
            Method = level == CompressionLevel.NoCompression ? (ushort)0 : (ushort)8;
        }

        internal ZipArchiveEntry(ZipArchive archive, string name, ushort method, ushort flags, uint crc, long packed, long length,
            long local, DateTimeOffset when, uint external, string comment)
        {
            Archive = archive; FullName = name; Method = method; _flags = flags; Crc32 = crc;
            CompressedLength = packed; Length = length; _localOffset = local; LastWriteTime = when;
            ExternalAttributes = (int)external; Comment = comment;
        }

        public ZipArchive Archive { get; private set; }
        public string FullName { get; }
        public string Name { get { int i = FullName.LastIndexOfAny(new[] { '/', '\\' }); return i < 0 ? FullName : FullName.Substring(i + 1); } }
        public long Length { get; private set; }
        public long CompressedLength { get; private set; }
        public uint Crc32 { get; private set; }
        public DateTimeOffset LastWriteTime { get; set; }
        public int ExternalAttributes { get; set; }
        public string Comment { get; set; } = "";
        public bool IsEncrypted => (_flags & 1) != 0;
        public override string ToString() => FullName;

        internal ushort DosTime { get { var t = LastWriteTime.DateTime; return (ushort)((t.Hour << 11) | (t.Minute << 5) | (t.Second / 2)); } }
        internal ushort DosDate { get { var t = LastWriteTime.DateTime; int y = Math.Max(1980, t.Year); return (ushort)(((y - 1980) << 9) | (t.Month << 5) | t.Day); } }

        internal static DateTimeOffset FromDos(ushort date, ushort time)
        {
            int y = 1980 + (date >> 9), mo = (date >> 5) & 15, d = date & 31, h = time >> 11, mi = (time >> 5) & 63, s = (time & 31) * 2;
            try { return new DateTime(y, Math.Max(1, mo), Math.Max(1, d), Math.Min(23, h), Math.Min(59, mi), Math.Min(59, s)); }
            catch (ArgumentException) { return new DateTime(1980, 1, 1); }
        }

        private byte[] Contents()
        {
            if (_data != null) return _data;
            if (IsEncrypted) throw new InvalidDataException("The entry is encrypted.");
            byte[] head = Archive.Raw(_localOffset, 30);
            if (head[0] != 0x50 || head[1] != 0x4B || head[2] != 3 || head[3] != 4) throw new InvalidDataException("A local file header is corrupt.");
            int skip = 30 + (head[26] | (head[27] << 8)) + (head[28] | (head[29] << 8));
            byte[] packed = Archive.Raw(_localOffset + skip, CompressedLength);
            byte[] data = Method switch
            {
                0 => packed,
                8 => DeflatePal.Inflate(packed, 0, packed.Length),
                _ => throw new InvalidDataException("The archive entry was compressed using an unsupported compression method."),
            };
            if (DeflatePal.Crc32(0, data, 0, data.Length) != Crc32) throw new InvalidDataException("The CRC of the entry does not match its data.");
            _data = data;
            return data;
        }

        internal void LoadForUpdate() => Contents();

        public Stream Open()
        {
            if (Archive == null) throw new InvalidOperationException("The entry was deleted.");
            if (Archive.Mode == ZipArchiveMode.Read) return new MemoryStream(Contents(), false);
            _writing = new MemoryStream();
            if (Archive.Mode == ZipArchiveMode.Update && _data != null) { _writing.Write(_data, 0, _data.Length); _writing.Position = 0; }
            return _writing;
        }

        public void Delete()
        {
            if (Archive == null) return;
            if (Archive.Mode != ZipArchiveMode.Update) throw new NotSupportedException("Delete is supported only in Update mode.");
            Archive.Remove(this);
            Archive = null;
        }

        internal void Prepare()
        {
            if (_writing != null) { _data = _writing.ToArray(); _writing = null; }
            if (_data == null) _data = Contents();
            Length = _data.Length;
            Crc32 = DeflatePal.Crc32(0, _data, 0, _data.Length);
            if (Method == 8 && _data.Length > 0)
            {
                Packed = DeflatePal.Deflate(_data, 0, _data.Length, DeflatePal.Level(_level));
                if (Packed.Length >= _data.Length) { Method = 0; Packed = _data; }
            }
            else { Method = 0; Packed = _data; }
            CompressedLength = Packed.Length;
        }
    }

    public static class ZipFile
    {
        public static ZipArchive OpenRead(string archiveFileName) => Open(archiveFileName, ZipArchiveMode.Read);

        public static ZipArchive Open(string archiveFileName, ZipArchiveMode mode) => Open(archiveFileName, mode, null);

        public static ZipArchive Open(string archiveFileName, ZipArchiveMode mode, Encoding entryNameEncoding)
        {
            Stream s = mode switch
            {
                ZipArchiveMode.Read => new MemoryStream(File.ReadAllBytes(archiveFileName), false),
                ZipArchiveMode.Create => new FileStream(archiveFileName, FileMode.Create, FileAccess.Write),
                _ => new FileStream(archiveFileName, FileMode.OpenOrCreate, FileAccess.ReadWrite),
            };
            return new ZipArchive(s, mode, false, entryNameEncoding);
        }

        public static void CreateFromDirectory(string sourceDirectoryName, string destinationArchiveFileName)
            => CreateFromDirectory(sourceDirectoryName, destinationArchiveFileName, CompressionLevel.Optimal, false);

        public static void CreateFromDirectory(string sourceDirectoryName, string destinationArchiveFileName, CompressionLevel compressionLevel, bool includeBaseDirectory)
            => CreateFromDirectory(sourceDirectoryName, destinationArchiveFileName, compressionLevel, includeBaseDirectory, null);

        public static void CreateFromDirectory(string sourceDirectoryName, string destinationArchiveFileName, CompressionLevel compressionLevel, bool includeBaseDirectory, Encoding entryNameEncoding)
        {
            using var zip = Open(destinationArchiveFileName, ZipArchiveMode.Create, entryNameEncoding);
            Fill(zip, sourceDirectoryName, compressionLevel, includeBaseDirectory);
        }

        public static void CreateFromDirectory(string sourceDirectoryName, Stream destination)
            => CreateFromDirectory(sourceDirectoryName, destination, CompressionLevel.Optimal, false, null);

        public static void CreateFromDirectory(string sourceDirectoryName, Stream destination, CompressionLevel compressionLevel, bool includeBaseDirectory)
            => CreateFromDirectory(sourceDirectoryName, destination, compressionLevel, includeBaseDirectory, null);

        public static void CreateFromDirectory(string sourceDirectoryName, Stream destination, CompressionLevel compressionLevel, bool includeBaseDirectory, Encoding entryNameEncoding)
        {
            using var zip = new ZipArchive(destination, ZipArchiveMode.Create, true, entryNameEncoding);
            Fill(zip, sourceDirectoryName, compressionLevel, includeBaseDirectory);
        }

        private static void Fill(ZipArchive zip, string sourceDirectoryName, CompressionLevel compressionLevel, bool includeBaseDirectory)
        {
            string root = Path.GetFullPath(sourceDirectoryName).TrimEnd('/', '\\');
            string prefix = includeBaseDirectory ? Path.GetFileName(root) + "/" : "";
            if (!Add(zip, root, prefix, compressionLevel) && includeBaseDirectory) zip.CreateEntry(prefix);
        }

        // Only a folder with nothing in it gets an entry of its own. False when `dir` is one.
        private static bool Add(ZipArchive zip, string dir, string prefix, CompressionLevel level)
        {
            string[] files = Directory.GetFiles(dir), folders = Directory.GetDirectories(dir);
            foreach (var f in files) zip.CreateEntryFromFile(f, prefix + Path.GetFileName(f), level);
            foreach (var d in folders)
            {
                string n = prefix + Path.GetFileName(d) + "/";
                if (!Add(zip, d, n, level)) zip.CreateEntry(n);
            }
            return files.Length + folders.Length > 0;
        }

        public static void ExtractToDirectory(string sourceArchiveFileName, string destinationDirectoryName)
            => ExtractToDirectory(sourceArchiveFileName, destinationDirectoryName, false);

        public static void ExtractToDirectory(string sourceArchiveFileName, string destinationDirectoryName, bool overwriteFiles)
        {
            using var zip = OpenRead(sourceArchiveFileName);
            zip.ExtractToDirectory(destinationDirectoryName, overwriteFiles);
        }

        public static void ExtractToDirectory(string sourceArchiveFileName, string destinationDirectoryName, Encoding entryNameEncoding)
            => ExtractToDirectory(sourceArchiveFileName, destinationDirectoryName, entryNameEncoding, false);

        public static void ExtractToDirectory(string sourceArchiveFileName, string destinationDirectoryName, Encoding entryNameEncoding, bool overwriteFiles)
        {
            using var zip = Open(sourceArchiveFileName, ZipArchiveMode.Read, entryNameEncoding);
            zip.ExtractToDirectory(destinationDirectoryName, overwriteFiles);
        }

        public static void ExtractToDirectory(Stream source, string destinationDirectoryName)
            => ExtractToDirectory(source, destinationDirectoryName, null, false);

        public static void ExtractToDirectory(Stream source, string destinationDirectoryName, bool overwriteFiles)
            => ExtractToDirectory(source, destinationDirectoryName, null, overwriteFiles);

        public static void ExtractToDirectory(Stream source, string destinationDirectoryName, Encoding entryNameEncoding)
            => ExtractToDirectory(source, destinationDirectoryName, entryNameEncoding, false);

        public static void ExtractToDirectory(Stream source, string destinationDirectoryName, Encoding entryNameEncoding, bool overwriteFiles)
        {
            using var zip = new ZipArchive(source, ZipArchiveMode.Read, true, entryNameEncoding);
            zip.ExtractToDirectory(destinationDirectoryName, overwriteFiles);
        }
    }

    public static class ZipFileExtensions
    {
        public static ZipArchiveEntry CreateEntryFromFile(this ZipArchive destination, string sourceFileName, string entryName)
            => CreateEntryFromFile(destination, sourceFileName, entryName, CompressionLevel.Optimal);

        public static ZipArchiveEntry CreateEntryFromFile(this ZipArchive destination, string sourceFileName, string entryName, CompressionLevel compressionLevel)
        {
            byte[] data = File.ReadAllBytes(sourceFileName);
            var e = destination.CreateEntry(entryName, compressionLevel);
            using (var s = e.Open()) s.Write(data, 0, data.Length);
            return e;
        }

        public static void ExtractToDirectory(this ZipArchive source, string destinationDirectoryName)
            => ExtractToDirectory(source, destinationDirectoryName, false);

        public static void ExtractToDirectory(this ZipArchive source, string destinationDirectoryName, bool overwriteFiles)
        {
            string root = Path.GetFullPath(destinationDirectoryName).TrimEnd('/', '\\');
            Directory.CreateDirectory(root);
            foreach (var e in source.Entries)
            {
                string rel = e.FullName.Replace('\\', '/');
                if (rel.StartsWith("/") || rel.Contains("../") || rel == "..")
                    throw new IOException("Extracting Zip entry would have resulted in a file outside the specified destination directory.");
                string target = root + "/" + rel.TrimEnd('/');
                if (rel.EndsWith("/")) { Directory.CreateDirectory(target); continue; }
                string parent = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                e.ExtractToFile(target, overwriteFiles);
            }
        }

        public static void ExtractToFile(this ZipArchiveEntry source, string destinationFileName)
            => ExtractToFile(source, destinationFileName, false);

        public static void ExtractToFile(this ZipArchiveEntry source, string destinationFileName, bool overwrite)
        {
            if (!overwrite && File.Exists(destinationFileName)) throw new IOException("The file '" + destinationFileName + "' already exists.");
            using var s = source.Open();
            var ms = new MemoryStream();
            s.CopyTo(ms);
            File.WriteAllBytes(destinationFileName, ms.ToArray());
        }
    }
}
