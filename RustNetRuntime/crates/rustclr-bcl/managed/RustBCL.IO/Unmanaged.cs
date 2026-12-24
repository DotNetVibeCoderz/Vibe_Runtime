// A stream over memory something else holds: a resource, a mapped file, a
// module's image.
namespace System.IO
{
    public unsafe class UnmanagedMemoryStream : Stream
    {
        byte* _memory;
        long _length, _capacity, _position;
        FileAccess _access;
        bool _open;

        protected UnmanagedMemoryStream() { }
        public UnmanagedMemoryStream(byte* pointer, long length) { Initialize(pointer, length, length, FileAccess.Read); }
        public UnmanagedMemoryStream(byte* pointer, long length, long capacity, FileAccess access) { Initialize(pointer, length, capacity, access); }

        protected void Initialize(byte* pointer, long length, long capacity, FileAccess access)
        {
            if (pointer == null) throw new ArgumentNullException(nameof(pointer));
            if (length < 0) throw new ArgumentOutOfRangeException(nameof(length), "Non-negative number required.");
            if (capacity < 0) throw new ArgumentOutOfRangeException(nameof(capacity), "Non-negative number required.");
            if (length > capacity) throw new ArgumentOutOfRangeException(nameof(length), "The length cannot be greater than the capacity.");
            if (access < FileAccess.Read || access > FileAccess.ReadWrite) throw new ArgumentOutOfRangeException(nameof(access), "Enum value was out of legal range.");
            if (_open) throw new InvalidOperationException("The method cannot be called twice on the same instance.");
            _memory = pointer;
            (_length, _capacity, _access, _open) = (length, capacity, access, true);
        }

        void Check() { if (!_open) throw IoErrors.Closed(); }

        public override bool CanRead => _open && (_access & FileAccess.Read) != 0;
        public override bool CanSeek => _open;
        public override bool CanWrite => _open && (_access & FileAccess.Write) != 0;
        public override long Length { get { Check(); return _length; } }
        public long Capacity { get { Check(); return _capacity; } }

        public override long Position
        {
            get { Check(); return _position; }
            set
            {
                if (value < 0) throw new ArgumentOutOfRangeException(nameof(value), "Non-negative number required.");
                Check();
                _position = value;
            }
        }

        public byte* PositionPointer
        {
            get
            {
                Check();
                if (_position > _capacity) throw new IndexOutOfRangeException("Unmanaged memory stream position was beyond the capacity of the stream.");
                return _memory + _position;
            }
            set
            {
                Check();
                if (value < _memory) throw new IOException("An attempt was made to move the position before the beginning of the stream.");
                _position = value - _memory;
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            IoErrors.CheckRange(buffer, offset, count);
            return Read(new Span<byte>(buffer, offset, count));
        }

        public override int Read(Span<byte> buffer)
        {
            Check();
            if (!CanRead) throw IoErrors.NotReadable();
            long left = _length - _position;
            if (left <= 0) return 0;
            int n = left < buffer.Length ? (int)left : buffer.Length;
            new ReadOnlySpan<byte>(_memory + _position, n).CopyTo(buffer);
            _position += n;
            return n;
        }

        public override int ReadByte()
        {
            Check();
            if (!CanRead) throw IoErrors.NotReadable();
            return _position >= _length ? -1 : _memory[_position++];
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            IoErrors.CheckRange(buffer, offset, count);
            Write(new ReadOnlySpan<byte>(buffer, offset, count));
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Check();
            if (!CanWrite) throw IoErrors.NotWritable();
            long end = _position + buffer.Length;
            if (end > _capacity) throw new NotSupportedException("Unable to expand length of this stream beyond its capacity.");
            Reach(_position);
            buffer.CopyTo(new Span<byte>(_memory + _position, buffer.Length));
            _position = end;
            if (end > _length) _length = end;
        }

        public override void WriteByte(byte value) { Write(new ReadOnlySpan<byte>(new[] { value })); }

        /// <summary>What lies between the old end and a write further on reads as zero.</summary>
        void Reach(long to)
        {
            for (; _length < to; _length++) _memory[_length] = 0;
        }

        public override void SetLength(long value)
        {
            if (value < 0) throw new ArgumentOutOfRangeException(nameof(value), "Non-negative number required.");
            Check();
            if (!CanWrite) throw IoErrors.NotWritable();
            if (value > _capacity) throw new IOException("Unable to expand length of this stream beyond its capacity.");
            Reach(value);
            _length = value;
            if (_position > value) _position = value;
        }

        public override long Seek(long offset, SeekOrigin loc)
        {
            Check();
            long to = loc switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                SeekOrigin.End => _length + offset,
                _ => throw new ArgumentException("Invalid seek origin."),
            };
            if (to < 0) throw new IOException("An attempt was made to move the position before the beginning of the stream.");
            return _position = to;
        }

        public override void Flush() { Check(); }
        protected override void Dispose(bool disposing) { _open = false; _memory = null; base.Dispose(disposing); }
    }
}
