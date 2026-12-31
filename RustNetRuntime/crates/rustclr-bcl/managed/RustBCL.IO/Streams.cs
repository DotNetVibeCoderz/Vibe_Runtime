using System.Threading;
using System.Threading.Tasks;

namespace System.IO
{
    public enum SeekOrigin
    {
        Begin = 0,
        Current = 1,
        End = 2,
    }

    /// <summary>The end of a stream was reached before a read was satisfied.</summary>
    public class EndOfStreamException : IOException
    {
        public EndOfStreamException() : base("Unable to read beyond the end of the stream.") { }
        public EndOfStreamException(string message) : base(message) { }
        public EndOfStreamException(string message, Exception innerException) : base(message, innerException) { }
    }

    internal static class IoErrors
    {
        internal static Exception Closed() => new ObjectDisposedException(null, "Cannot access a closed Stream.");
        internal static Exception NotReadable() => new NotSupportedException("Stream does not support reading.");
        internal static Exception NotWritable() => new NotSupportedException("Stream does not support writing.");
        internal static Exception NotSeekable() => new NotSupportedException("Stream does not support seeking.");
        internal static Exception EndOfStream() => new EndOfStreamException();

        internal static void CheckRange(byte[] buffer, int offset, int count)
        {
            if (buffer == null) throw new ArgumentNullException("buffer");
            if (offset < 0) throw new ArgumentOutOfRangeException("offset", "Non-negative number required.");
            if (count < 0) throw new ArgumentOutOfRangeException("count", "Non-negative number required.");
            if (buffer.Length - offset < count)
                throw new ArgumentException("Offset and length were out of bounds for the array or count is greater than the number of elements from index to the end of the source collection.");
        }

        internal static void CheckRange(char[] buffer, int index, int count)
        {
            if (buffer == null) throw new ArgumentNullException("buffer");
            if (index < 0) throw new ArgumentOutOfRangeException("index", "Non-negative number required.");
            if (count < 0) throw new ArgumentOutOfRangeException("count", "Non-negative number required.");
            if (buffer.Length - index < count)
                throw new ArgumentException("Offset and length were out of bounds for the array or count is greater than the number of elements from index to the end of the source collection.");
        }
    }

    /// <summary>
    /// A sequence of bytes. Everything is synchronous underneath: the async
    /// methods run the synchronous one and return a completed task.
    /// </summary>
    public abstract class Stream : MarshalByRefObject, IDisposable, IAsyncDisposable
    {
        public static readonly Stream Null = new NullStream();

        public abstract bool CanRead { get; }
        public abstract bool CanSeek { get; }
        public abstract bool CanWrite { get; }
        public virtual bool CanTimeout => false;
        public abstract long Length { get; }
        public abstract long Position { get; set; }

        public virtual int ReadTimeout
        {
            get => throw new InvalidOperationException("Timeouts are not supported on this stream.");
            set => throw new InvalidOperationException("Timeouts are not supported on this stream.");
        }

        public virtual int WriteTimeout
        {
            get => throw new InvalidOperationException("Timeouts are not supported on this stream.");
            set => throw new InvalidOperationException("Timeouts are not supported on this stream.");
        }

        public abstract void Flush();
        public abstract int Read(byte[] buffer, int offset, int count);
        public abstract long Seek(long offset, SeekOrigin origin);
        public abstract void SetLength(long value);
        public abstract void Write(byte[] buffer, int offset, int count);

        public virtual int Read(Span<byte> buffer)
        {
            byte[] tmp = new byte[buffer.Length];
            int n = Read(tmp, 0, tmp.Length);
            if ((uint)n > (uint)buffer.Length) throw new IOException("Stream was too long.");
            new ReadOnlySpan<byte>(tmp, 0, n).CopyTo(buffer);
            return n;
        }

        public virtual void Write(ReadOnlySpan<byte> buffer)
        {
            byte[] tmp = buffer.ToArray();
            Write(tmp, 0, tmp.Length);
        }

        public virtual int ReadByte()
        {
            byte[] one = new byte[1];
            return Read(one, 0, 1) == 0 ? -1 : one[0];
        }

        public virtual void WriteByte(byte value)
        {
            byte[] one = new byte[1];
            one[0] = value;
            Write(one, 0, 1);
        }

        public void ReadExactly(byte[] buffer, int offset, int count)
        {
            IoErrors.CheckRange(buffer, offset, count);
            while (count > 0)
            {
                int n = Read(buffer, offset, count);
                if (n <= 0) throw IoErrors.EndOfStream();
                offset += n;
                count -= n;
            }
        }

        public void ReadExactly(Span<byte> buffer) => ReadAtLeast(buffer, buffer.Length, true);

        public int ReadAtLeast(Span<byte> buffer, int minimumBytes, bool throwOnEndOfStream = true)
        {
            AtLeast(minimumBytes, buffer.Length);
            int total = 0;
            while (total < minimumBytes)
            {
                int n = Read(buffer.Slice(total));
                if (n == 0)
                {
                    if (throwOnEndOfStream) throw IoErrors.EndOfStream();
                    break;
                }
                total += n;
            }
            return total;
        }

        static void AtLeast(int minimumBytes, int length)
        {
            if (minimumBytes < 0) throw new ArgumentOutOfRangeException("minimumBytes", "Non-negative number required.");
            if (length < minimumBytes) throw new ArgumentOutOfRangeException("minimumBytes", "Must not be greater than the length of the buffer.");
        }

        public ValueTask ReadExactlyAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken = default)
        {
            IoErrors.CheckRange(buffer, offset, count);
            return ReadExactlyAsync(new Memory<byte>(buffer, offset, count), cancellationToken);
        }

        public async ValueTask ReadExactlyAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => await ReadAtLeastAsync(buffer, buffer.Length, true, cancellationToken).ConfigureAwait(false);

        public async ValueTask<int> ReadAtLeastAsync(Memory<byte> buffer, int minimumBytes, bool throwOnEndOfStream = true, CancellationToken cancellationToken = default)
        {
            AtLeast(minimumBytes, buffer.Length);
            int total = 0;
            while (total < minimumBytes)
            {
                int n = await ReadAsync(buffer.Slice(total), cancellationToken).ConfigureAwait(false);
                if (n == 0)
                {
                    if (throwOnEndOfStream) throw IoErrors.EndOfStream();
                    break;
                }
                total += n;
            }
            return total;
        }

        // The pair of calls tasks took the place of: over the same reads.
        static Task Told(Task task, AsyncCallback callback)
        {
            if (callback != null) task.ContinueWith(t => callback(t));
            return task;
        }

        static Task Asked(IAsyncResult asyncResult)
        {
            if (asyncResult == null) throw new ArgumentNullException("asyncResult");
            return asyncResult as Task ?? throw new ArgumentException("Either the IAsyncResult object did not come from the corresponding async method on this type, or the End method was called multiple times with the same IAsyncResult.");
        }

        public virtual IAsyncResult BeginRead(byte[] buffer, int offset, int count, AsyncCallback callback, object state)
            => Told(Task.Factory.StartNew(_ => Read(buffer, offset, count), state), callback);

        public virtual int EndRead(IAsyncResult asyncResult) => ((Task<int>)Asked(asyncResult)).GetAwaiter().GetResult();

        public virtual IAsyncResult BeginWrite(byte[] buffer, int offset, int count, AsyncCallback callback, object state)
            => Told(Task.Factory.StartNew(_ => Write(buffer, offset, count), state), callback);

        public virtual void EndWrite(IAsyncResult asyncResult) => Asked(asyncResult).GetAwaiter().GetResult();

        [Obsolete("CreateWaitHandle has been deprecated. Use the ManualResetEvent(false) constructor instead.")]
        protected virtual WaitHandle CreateWaitHandle() => new ManualResetEvent(false);

        [Obsolete("Do not call or override this method.")]
        protected virtual void ObjectInvariant() { }

        public void CopyTo(Stream destination) => CopyTo(destination, 81920);

        public virtual void CopyTo(Stream destination, int bufferSize)
        {
            if (destination == null) throw new ArgumentNullException("destination");
            if (bufferSize <= 0) throw new ArgumentOutOfRangeException("bufferSize", "Positive number required.");
            byte[] buffer = new byte[bufferSize];
            int n;
            while ((n = Read(buffer, 0, buffer.Length)) > 0)
                destination.Write(buffer, 0, n);
        }

        public Task CopyToAsync(Stream destination) => CopyToAsync(destination, 81920, CancellationToken.None);

        public Task CopyToAsync(Stream destination, int bufferSize) => CopyToAsync(destination, bufferSize, CancellationToken.None);

        public Task CopyToAsync(Stream destination, CancellationToken cancellationToken) => CopyToAsync(destination, 81920, cancellationToken);

        public virtual async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            if (destination == null) throw new ArgumentNullException("destination");
            if (bufferSize <= 0) throw new ArgumentOutOfRangeException("bufferSize", "Positive number required.");
            byte[] buffer = new byte[bufferSize];
            int n;
            while ((n = await ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false)) > 0)
                await destination.WriteAsync(buffer, 0, n, cancellationToken).ConfigureAwait(false);
        }

        public Task<int> ReadAsync(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count, CancellationToken.None);

        public virtual Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Read(buffer, offset, count));
        }

        public virtual async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            byte[] bytes = new byte[buffer.Length];
            int n = await ReadAsync(bytes, 0, bytes.Length, cancellationToken).ConfigureAwait(false);
            new ReadOnlySpan<byte>(bytes, 0, n).CopyTo(buffer.Span);
            return n;
        }

        public Task WriteAsync(byte[] buffer, int offset, int count) => WriteAsync(buffer, offset, count, CancellationToken.None);

        public virtual Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Write(buffer, offset, count);
            return Task.CompletedTask;
        }

        public virtual async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            byte[] bytes = buffer.ToArray();
            await WriteAsync(bytes, 0, bytes.Length, cancellationToken).ConfigureAwait(false);
        }

        public Task FlushAsync() => FlushAsync(CancellationToken.None);

        public virtual Task FlushAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Flush();
            return Task.CompletedTask;
        }

        public virtual ValueTask DisposeAsync()
        {
            Dispose();
            return default;
        }

        public virtual void Close()
        {
            Dispose(true);
        }

        public void Dispose()
        {
            Close();
        }

        protected virtual void Dispose(bool disposing) { }

        public static Stream Synchronized(Stream stream) => stream;

        private sealed class NullStream : Stream
        {
            public override bool CanRead => true;
            public override bool CanSeek => true;
            public override bool CanWrite => true;
            public override long Length => 0;
            public override long Position { get => 0; set { } }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count) => 0;
            public override long Seek(long offset, SeekOrigin origin) => 0;
            public override void SetLength(long value) { }
            public override void Write(byte[] buffer, int offset, int count) { }
        }
    }

    /// <summary>A stream over a byte array that grows as it is written.</summary>
    public class MemoryStream : Stream
    {
        private byte[] _buffer;
        private int _origin;      // first byte of the stream inside _buffer
        private int _position;    // absolute index into _buffer
        private int _length;      // absolute end index into _buffer
        private int _capacity;    // absolute capacity end
        private bool _expandable;
        private bool _writable;
        private bool _exposable;
        private bool _isOpen;

        public MemoryStream() : this(0) { }

        public MemoryStream(int capacity)
        {
            if (capacity < 0) throw new ArgumentOutOfRangeException("capacity", "Non-negative number required.");
            _buffer = new byte[capacity];
            _capacity = capacity;
            _expandable = true;
            _writable = true;
            _exposable = true;
            _isOpen = true;
        }

        public MemoryStream(byte[] buffer) : this(buffer, true) { }

        public MemoryStream(byte[] buffer, bool writable)
        {
            if (buffer == null) throw new ArgumentNullException("buffer");
            _buffer = buffer;
            _length = _capacity = buffer.Length;
            _writable = writable;
            _isOpen = true;
        }

        public MemoryStream(byte[] buffer, int index, int count) : this(buffer, index, count, true, false) { }

        public MemoryStream(byte[] buffer, int index, int count, bool writable) : this(buffer, index, count, writable, false) { }

        public MemoryStream(byte[] buffer, int index, int count, bool writable, bool publiclyVisible)
        {
            IoErrors.CheckRange(buffer, index, count);
            _buffer = buffer;
            _origin = _position = index;
            _length = _capacity = index + count;
            _writable = writable;
            _exposable = publiclyVisible;
            _isOpen = true;
        }

        public override bool CanRead => _isOpen;
        public override bool CanSeek => _isOpen;
        public override bool CanWrite => _writable && _isOpen;

        private void EnsureOpen()
        {
            if (!_isOpen) throw IoErrors.Closed();
        }

        private void EnsureWritable()
        {
            EnsureOpen();
            if (!_writable) throw IoErrors.NotWritable();
        }

        public virtual int Capacity
        {
            get
            {
                EnsureOpen();
                return _capacity - _origin;
            }
            set
            {
                EnsureOpen();
                if (value < _length - _origin) throw new ArgumentOutOfRangeException("value", "capacity was less than the current size.");
                if (!_expandable && value != Capacity) throw new NotSupportedException("Memory stream is not expandable.");
                if (_expandable && value != _capacity)
                {
                    byte[] fresh = new byte[value];
                    Array.Copy(_buffer, 0, fresh, 0, _length);
                    _buffer = fresh;
                    _capacity = value;
                }
            }
        }

        public override long Length
        {
            get
            {
                EnsureOpen();
                return _length - _origin;
            }
        }

        public override long Position
        {
            get
            {
                EnsureOpen();
                return _position - _origin;
            }
            set
            {
                EnsureOpen();
                if (value < 0) throw new ArgumentOutOfRangeException("value", "Non-negative number required.");
                if (value > int.MaxValue - _origin) throw new ArgumentOutOfRangeException("value", "Stream length must be non-negative and less than 2^31 - 1 - origin.");
                _position = _origin + (int)value;
            }
        }

        private bool EnsureCapacity(int value)
        {
            if (value <= _capacity) return false;
            int next = value;
            if (next < 256) next = 256;
            if (next < _capacity * 2) next = _capacity * 2;
            Capacity = next;
            return true;
        }

        public override void Flush() { }

        public virtual byte[] GetBuffer()
        {
            if (!_exposable) throw new UnauthorizedAccessException("MemoryStream's internal buffer cannot be accessed.");
            return _buffer;
        }

        public virtual byte[] ToArray()
        {
            int count = _length - _origin;
            byte[] copy = new byte[count];
            Array.Copy(_buffer, _origin, copy, 0, count);
            return copy;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            IoErrors.CheckRange(buffer, offset, count);
            EnsureOpen();
            int n = _length - _position;
            if (n > count) n = count;
            if (n <= 0) return 0;
            Array.Copy(_buffer, _position, buffer, offset, n);
            _position += n;
            return n;
        }

        public override int ReadByte()
        {
            EnsureOpen();
            if (_position >= _length) return -1;
            return _buffer[_position++];
        }

        public override long Seek(long offset, SeekOrigin loc)
        {
            EnsureOpen();
            long start;
            switch (loc)
            {
                case SeekOrigin.Begin: start = _origin; break;
                case SeekOrigin.Current: start = _position; break;
                case SeekOrigin.End: start = _length; break;
                default: throw new ArgumentException("Invalid seek origin.");
            }
            long target = start + offset;
            if (target < _origin) throw new IOException("An attempt was made to move the position before the beginning of the stream.");
            if (target > int.MaxValue) throw new ArgumentOutOfRangeException("offset", "Stream length must be non-negative and less than 2^31 - 1 - origin.");
            _position = (int)target;
            return _position - _origin;
        }

        public override void SetLength(long value)
        {
            if (value < 0 || value > int.MaxValue - _origin) throw new ArgumentOutOfRangeException("value", "Stream length must be non-negative and less than 2^31 - 1 - origin.");
            EnsureWritable();
            int newLength = _origin + (int)value;
            if (!EnsureCapacity(newLength) && newLength > _length)
            {
                for (int i = _length; i < newLength; i++) _buffer[i] = 0;
            }
            _length = newLength;
            if (_position > newLength) _position = newLength;
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            IoErrors.CheckRange(buffer, offset, count);
            EnsureWritable();
            int end = _position + count;
            if (end < 0) throw new IOException("Stream was too long.");
            if (end > _length)
            {
                bool zero = _position > _length;
                if (end > _capacity)
                {
                    if (!_expandable) throw new NotSupportedException("Memory stream is not expandable.");
                    if (EnsureCapacity(end)) zero = false;
                }
                if (zero)
                {
                    for (int i = _length; i < _position; i++) _buffer[i] = 0;
                }
                _length = end;
            }
            Array.Copy(buffer, offset, _buffer, _position, count);
            _position = end;
        }

        // A class of the program's own may have changed the one over arrays.
        public override int Read(Span<byte> buffer)
        {
            if (GetType() != typeof(MemoryStream)) return base.Read(buffer);
            EnsureOpen();
            int n = Math.Min(_length - _position, buffer.Length);
            if (n <= 0) return 0;
            new ReadOnlySpan<byte>(_buffer, _position, n).CopyTo(buffer);
            _position += n;
            return n;
        }

        public virtual bool TryGetBuffer(out ArraySegment<byte> buffer)
        {
            buffer = _exposable ? new ArraySegment<byte>(_buffer, _origin, _length - _origin) : default;
            return _exposable;
        }

        public override void WriteByte(byte value)
        {
            EnsureWritable();
            if (_position >= _length)
            {
                int end = _position + 1;
                bool zero = _position > _length;
                if (end > _capacity)
                {
                    if (!_expandable) throw new NotSupportedException("Memory stream is not expandable.");
                    if (EnsureCapacity(end)) zero = false;
                }
                if (zero)
                {
                    for (int i = _length; i < _position; i++) _buffer[i] = 0;
                }
                _length = end;
            }
            _buffer[_position++] = value;
        }

        public virtual void WriteTo(Stream stream)
        {
            if (stream == null) throw new ArgumentNullException("stream");
            EnsureOpen();
            stream.Write(_buffer, _origin, _length - _origin);
        }

        public override void CopyTo(Stream destination, int bufferSize)
        {
            if (destination == null) throw new ArgumentNullException("destination");
            EnsureOpen();
            int n = _length - _position;
            if (n > 0)
            {
                destination.Write(_buffer, _position, n);
                _position = _length;
            }
        }

        protected override void Dispose(bool disposing)
        {
            _isOpen = false;
            _writable = false;
            _expandable = false;
        }
    }
}
