using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace System.IO
{
    /// <summary>What Encoding.CreateTranscodingStream gives: bytes of one
    /// encoding on the outside, of another in the stream inside.</summary>
    sealed class TranscodingStream : Stream
    {
        readonly Stream _inner;
        readonly Decoder _reading, _writing;
        readonly Encoder _outward, _inward;
        readonly bool _leaveOpen;
        readonly byte[] _raw = new byte[4096];
        byte[] _ready = new byte[0];
        int _at;
        bool _ended, _wrote, _closed;

        TranscodingStream(Stream inner, Encoding innerEncoding, Encoding outerEncoding, bool leaveOpen)
        {
            _inner = inner;
            _reading = Coders.Decoder(innerEncoding);
            _outward = Coders.Encoder(outerEncoding);
            _writing = Coders.Decoder(outerEncoding);
            _inward = Coders.Encoder(innerEncoding);
            _leaveOpen = leaveOpen;
        }

        public static Stream Over(Stream innerStream, Encoding innerStreamEncoding, Encoding outerStreamEncoding, bool leaveOpen)
        {
            ArgumentNullException.ThrowIfNull(innerStream);
            ArgumentNullException.ThrowIfNull(innerStreamEncoding);
            ArgumentNullException.ThrowIfNull(outerStreamEncoding);
            return new TranscodingStream(innerStream, innerStreamEncoding, outerStreamEncoding, leaveOpen);
        }

        static byte[] Across(Decoder from, Encoder to, byte[] bytes, int offset, int count, bool flush)
        {
            var chars = new char[from.GetCharCount(bytes, offset, count, flush)];
            int n = from.GetChars(bytes, offset, count, chars, 0, flush);
            var made = new byte[to.GetByteCount(chars, 0, n, flush)];
            to.GetBytes(chars, 0, n, made, 0, flush);
            return made;
        }

        int Take(byte[] buffer, int offset, int count)
        {
            int n = Math.Min(count, _ready.Length - _at);
            Array.Copy(_ready, _at, buffer, offset, n);
            _at += n;
            return n;
        }

        void Came(int n)
        {
            _ended = n == 0;
            _ready = Across(_reading, _outward, _raw, 0, n, _ended);
            _at = 0;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Check();
            if (count == 0) return 0;
            while (_at == _ready.Length && !_ended) Came(_inner.Read(_raw, 0, _raw.Length));
            return Take(buffer, offset, count);
        }

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            Check();
            if (count == 0) return 0;
            while (_at == _ready.Length && !_ended) Came(await _inner.ReadAsync(_raw, 0, _raw.Length, cancellationToken).ConfigureAwait(false));
            return Take(buffer, offset, count);
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            Check();
            _wrote = true;
            byte[] made = Across(_writing, _inward, buffer, offset, count, false);
            _inner.Write(made, 0, made.Length);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            Check();
            _wrote = true;
            byte[] made = Across(_writing, _inward, buffer, offset, count, false);
            return _inner.WriteAsync(made, 0, made.Length, cancellationToken);
        }

        void Check() { if (_closed) throw new ObjectDisposedException(GetType().Name); }
        public override void Flush() => _inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => _inner.FlushAsync(cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (_closed) return;
            _closed = true;
            if (_wrote)
            {
                byte[] rest = Across(_writing, _inward, new byte[0], 0, 0, true);
                if (rest.Length > 0) _inner.Write(rest, 0, rest.Length);
            }
            if (!_leaveOpen) _inner.Dispose();
        }

        public override bool CanRead => !_closed && _inner.CanRead;
        public override bool CanWrite => !_closed && _inner.CanWrite;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
