using System.Text;

namespace System.IO
{
    /// <summary>Writes primitives in little-endian binary form, as .NET does.</summary>
    public class BinaryWriter : IDisposable
    {
        public static readonly BinaryWriter Null = new BinaryWriter(Stream.Null);

        protected Stream OutStream;
        private readonly Encoding _encoding;
        private readonly bool _leaveOpen;
        private readonly byte[] _scratch = new byte[16];

        protected BinaryWriter()
        {
            OutStream = Stream.Null;
            _encoding = Encoding.UTF8;
        }

        public BinaryWriter(Stream output) : this(output, Encoding.UTF8, false) { }

        public BinaryWriter(Stream output, Encoding encoding) : this(output, encoding, false) { }

        public BinaryWriter(Stream output, Encoding encoding, bool leaveOpen)
        {
            if (output == null) throw new ArgumentNullException("output");
            if (encoding == null) throw new ArgumentNullException("encoding");
            if (!output.CanWrite) throw new ArgumentException("Stream was not writable.");
            OutStream = output;
            _encoding = encoding;
            _leaveOpen = leaveOpen;
        }

        public virtual Stream BaseStream
        {
            get
            {
                Flush();
                return OutStream;
            }
        }

        public virtual void Close() => Dispose(true);

        public void Dispose() => Dispose(true);

        protected virtual void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_leaveOpen) OutStream.Flush();
                else OutStream.Close();
            }
        }

        public virtual void Flush() => OutStream.Flush();

        public virtual long Seek(int offset, SeekOrigin origin) => OutStream.Seek(offset, origin);

        private void Put(int count) => OutStream.Write(_scratch, 0, count);

        public virtual void Write(bool value)
        {
            _scratch[0] = (byte)(value ? 1 : 0);
            Put(1);
        }

        public virtual void Write(byte value) => OutStream.WriteByte(value);

        public virtual void Write(sbyte value) => OutStream.WriteByte((byte)value);

        public virtual void Write(byte[] buffer)
        {
            if (buffer == null) throw new ArgumentNullException("buffer");
            OutStream.Write(buffer, 0, buffer.Length);
        }

        public virtual void Write(byte[] buffer, int index, int count) => OutStream.Write(buffer, index, count);

        public virtual void Write(ReadOnlySpan<byte> buffer) => OutStream.Write(buffer);

        public virtual void Write(char ch)
        {
            if (ch >= 0xD800 && ch <= 0xDFFF) throw new ArgumentException("Surrogate characters are not allowed in a single char write.");
            Write(_encoding.GetBytes(ch.ToString()));
        }

        public virtual void Write(char[] chars)
        {
            if (chars == null) throw new ArgumentNullException("chars");
            Write(_encoding.GetBytes(new string(chars)));
        }

        public virtual void Write(char[] chars, int index, int count)
        {
            IoErrors.CheckRange(chars, index, count);
            Write(_encoding.GetBytes(new string(chars, index, count)));
        }

        public virtual void Write(short value)
        {
            _scratch[0] = (byte)value;
            _scratch[1] = (byte)(value >> 8);
            Put(2);
        }

        public virtual void Write(ushort value)
        {
            _scratch[0] = (byte)value;
            _scratch[1] = (byte)(value >> 8);
            Put(2);
        }

        public virtual void Write(int value)
        {
            _scratch[0] = (byte)value;
            _scratch[1] = (byte)(value >> 8);
            _scratch[2] = (byte)(value >> 16);
            _scratch[3] = (byte)(value >> 24);
            Put(4);
        }

        public virtual void Write(uint value) => Write((int)value);

        public virtual void Write(long value)
        {
            for (int i = 0; i < 8; i++) _scratch[i] = (byte)(value >> (8 * i));
            Put(8);
        }

        public virtual void Write(ulong value) => Write((long)value);

        public virtual void Write(float value) => Write(BitConverter.SingleToInt32Bits(value));

        public virtual void Write(double value) => Write(BitConverter.DoubleToInt64Bits(value));

        public virtual void Write(decimal value)
        {
            foreach (int part in decimal.GetBits(value)) Write(part);
        }

        public virtual void Write(Half value) => Write(BitConverter.HalfToInt16Bits(value));

        public virtual void Write(ReadOnlySpan<char> chars) => Write(_encoding.GetBytes(chars.ToArray()));

        public virtual void Write(string value)
        {
            if (value == null) throw new ArgumentNullException("value");
            byte[] bytes = _encoding.GetBytes(value);
            Write7BitEncodedInt(bytes.Length);
            OutStream.Write(bytes, 0, bytes.Length);
        }

        public void Write7BitEncodedInt(int value)
        {
            uint v = (uint)value;
            while (v > 0x7Fu)
            {
                OutStream.WriteByte((byte)(v | 0x80u));
                v >>= 7;
            }
            OutStream.WriteByte((byte)v);
        }

        public void Write7BitEncodedInt64(long value)
        {
            ulong v = (ulong)value;
            while (v > 0x7Fu)
            {
                OutStream.WriteByte((byte)(v | 0x80u));
                v >>= 7;
            }
            OutStream.WriteByte((byte)v);
        }
    }

    /// <summary>Reads what <see cref="BinaryWriter"/> writes.</summary>
    public class BinaryReader : IDisposable
    {
        private readonly Stream _stream;
        private readonly Encoding _encoding;
        private readonly bool _leaveOpen;
        private readonly bool _utf8;
        private readonly byte[] _scratch = new byte[16];
        private bool _disposed;

        public BinaryReader(Stream input) : this(input, Encoding.UTF8, false) { }

        public BinaryReader(Stream input, Encoding encoding) : this(input, encoding, false) { }

        public BinaryReader(Stream input, Encoding encoding, bool leaveOpen)
        {
            if (input == null) throw new ArgumentNullException("input");
            if (encoding == null) throw new ArgumentNullException("encoding");
            if (!input.CanRead) throw new ArgumentException("Stream was not readable.");
            _stream = input;
            _encoding = encoding;
            _leaveOpen = leaveOpen;
            _utf8 = encoding.CodePage == 65001;
        }

        public virtual Stream BaseStream => _stream;

        public virtual void Close() => Dispose(true);

        public void Dispose() => Dispose(true);

        protected virtual void Dispose(bool disposing)
        {
            if (disposing && !_leaveOpen) _stream.Close();
            _disposed = true;
        }

        private void EnsureOpen()
        {
            if (_disposed) throw new ObjectDisposedException(null, "Cannot access a closed file.");
        }

        private void Fill(int count)
        {
            EnsureOpen();
            int got = 0;
            while (got < count)
            {
                int n = _stream.Read(_scratch, got, count - got);
                if (n <= 0) throw IoErrors.EndOfStream();
                got += n;
            }
        }

        public virtual bool ReadBoolean()
        {
            Fill(1);
            return _scratch[0] != 0;
        }

        public virtual byte ReadByte()
        {
            EnsureOpen();
            int b = _stream.ReadByte();
            if (b < 0) throw IoErrors.EndOfStream();
            return (byte)b;
        }

        public virtual sbyte ReadSByte() => (sbyte)ReadByte();

        public virtual short ReadInt16()
        {
            Fill(2);
            return (short)(_scratch[0] | (_scratch[1] << 8));
        }

        public virtual ushort ReadUInt16()
        {
            Fill(2);
            return (ushort)(_scratch[0] | (_scratch[1] << 8));
        }

        public virtual int ReadInt32()
        {
            Fill(4);
            return _scratch[0] | (_scratch[1] << 8) | (_scratch[2] << 16) | (_scratch[3] << 24);
        }

        public virtual uint ReadUInt32() => (uint)ReadInt32();

        public virtual long ReadInt64()
        {
            Fill(8);
            long v = 0;
            for (int i = 7; i >= 0; i--) v = (v << 8) | _scratch[i];
            return v;
        }

        public virtual ulong ReadUInt64() => (ulong)ReadInt64();

        public virtual float ReadSingle() => BitConverter.Int32BitsToSingle(ReadInt32());

        public virtual double ReadDouble() => BitConverter.Int64BitsToDouble(ReadInt64());

        public virtual Half ReadHalf() => BitConverter.Int16BitsToHalf(ReadInt16());

        public virtual decimal ReadDecimal()
        {
            var parts = new int[4];
            for (int i = 0; i < 4; i++) parts[i] = ReadInt32();
            try { return new decimal(parts); }
            catch (ArgumentException e) { throw new IOException("Decimal byte array constructor requires an array of length four containing valid decimal bytes.", e); }
        }

        public virtual byte[] ReadBytes(int count)
        {
            if (count < 0) throw new ArgumentOutOfRangeException("count", "Non-negative number required.");
            EnsureOpen();
            byte[] result = new byte[count];
            int got = 0;
            while (got < count)
            {
                int n = _stream.Read(result, got, count - got);
                if (n <= 0) break;
                got += n;
            }
            if (got == count) return result;
            byte[] shorter = new byte[got];
            for (int i = 0; i < got; i++) shorter[i] = result[i];
            return shorter;
        }

        public virtual int Read(byte[] buffer, int index, int count)
        {
            IoErrors.CheckRange(buffer, index, count);
            EnsureOpen();
            return _stream.Read(buffer, index, count);
        }

        public virtual int Read(Span<byte> buffer)
        {
            EnsureOpen();
            return _stream.Read(buffer);
        }

        public void ReadExactly(Span<byte> buffer)
        {
            byte[] tmp = new byte[buffer.Length];
            _stream.ReadExactly(tmp, 0, tmp.Length);
            for (int i = 0; i < tmp.Length; i++) buffer[i] = tmp[i];
        }

        /// <summary>
        /// The bytes of one character, or none at the end. Multi-byte only for
        /// UTF-8; every other encoding here is one byte per character.
        /// </summary>
        private byte[] NextCharBytes()
        {
            int first = _stream.ReadByte();
            if (first < 0) return null;
            int extra = 0;
            if (_utf8)
            {
                if (first >= 0xF0) extra = 3;
                else if (first >= 0xE0) extra = 2;
                else if (first >= 0xC0) extra = 1;
            }
            byte[] bytes = new byte[1 + extra];
            bytes[0] = (byte)first;
            for (int i = 1; i <= extra; i++)
            {
                int b = _stream.ReadByte();
                if (b < 0) throw IoErrors.EndOfStream();
                bytes[i] = (byte)b;
            }
            return bytes;
        }

        public virtual int Read()
        {
            EnsureOpen();
            byte[] bytes = NextCharBytes();
            if (bytes == null) return -1;
            string s = _encoding.GetString(bytes);
            return s.Length == 0 ? -1 : s[0];
        }

        public virtual int PeekChar()
        {
            EnsureOpen();
            if (!_stream.CanSeek) return -1;
            long at = _stream.Position;
            int c = Read();
            _stream.Position = at;
            return c;
        }

        public virtual char ReadChar()
        {
            int c = Read();
            if (c < 0) throw IoErrors.EndOfStream();
            return (char)c;
        }

        public virtual int Read(char[] buffer, int index, int count)
        {
            IoErrors.CheckRange(buffer, index, count);
            int got = 0;
            while (got < count)
            {
                int c = Read();
                if (c < 0) break;
                buffer[index + got] = (char)c;
                got++;
            }
            return got;
        }

        public virtual char[] ReadChars(int count)
        {
            if (count < 0) throw new ArgumentOutOfRangeException("count", "Non-negative number required.");
            char[] chars = new char[count];
            int got = Read(chars, 0, count);
            if (got == count) return chars;
            char[] shorter = new char[got];
            for (int i = 0; i < got; i++) shorter[i] = chars[i];
            return shorter;
        }

        public virtual string ReadString()
        {
            EnsureOpen();
            int length = Read7BitEncodedInt();
            if (length < 0) throw new IOException("BinaryReader encountered an invalid string length.");
            if (length == 0) return string.Empty;
            byte[] bytes = new byte[length];
            int got = 0;
            while (got < length)
            {
                int n = _stream.Read(bytes, got, length - got);
                if (n <= 0) throw IoErrors.EndOfStream();
                got += n;
            }
            return _encoding.GetString(bytes);
        }

        public int Read7BitEncodedInt()
        {
            uint result = 0;
            for (int shift = 0; shift < 35; shift += 7)
            {
                byte b = ReadByte();
                result |= (uint)(b & 0x7F) << shift;
                if ((b & 0x80) == 0) return (int)result;
            }
            throw new FormatException("Too many bytes in what should have been a 7-bit encoded integer.");
        }

        public long Read7BitEncodedInt64()
        {
            ulong result = 0;
            for (int shift = 0; shift < 70; shift += 7)
            {
                byte b = ReadByte();
                result |= (ulong)(b & 0x7F) << shift;
                if ((b & 0x80) == 0) return (long)result;
            }
            throw new FormatException("Too many bytes in what should have been a 7-bit encoded integer.");
        }
    }
}
