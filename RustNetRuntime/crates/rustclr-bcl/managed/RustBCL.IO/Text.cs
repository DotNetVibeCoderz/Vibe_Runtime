using System.Text;
using System.Threading.Tasks;

namespace System.IO
{
    /// <summary>Reads characters. Subclasses supply <see cref="Peek"/> and <see cref="Read()"/>.</summary>
    public abstract class TextReader : IDisposable
    {
        public static readonly TextReader Null = new StringReader(string.Empty);

        protected TextReader() { }

        public virtual int Peek() => -1;

        public virtual int Read() => -1;

        public virtual int Read(char[] buffer, int index, int count)
        {
            IoErrors.CheckRange(buffer, index, count);
            int n = 0;
            while (n < count)
            {
                int c = Read();
                if (c < 0) break;
                buffer[index + n++] = (char)c;
            }
            return n;
        }

        public virtual int ReadBlock(char[] buffer, int index, int count) => Read(buffer, index, count);

        public virtual string ReadLine()
        {
            StringBuilder sb = new StringBuilder();
            while (true)
            {
                int c = Read();
                if (c < 0) return sb.Length == 0 ? null : sb.ToString();
                if (c == '\r' || c == '\n')
                {
                    if (c == '\r' && Peek() == '\n') Read();
                    return sb.ToString();
                }
                sb.Append((char)c);
            }
        }

        public virtual string ReadToEnd()
        {
            StringBuilder sb = new StringBuilder();
            int c;
            while ((c = Read()) >= 0) sb.Append((char)c);
            return sb.ToString();
        }

        public virtual Task<string> ReadLineAsync() => Task.FromResult(ReadLine());

        public virtual Task<string> ReadToEndAsync() => Task.FromResult(ReadToEnd());

        public virtual void Close() => Dispose(true);

        public void Dispose() => Dispose(true);

        protected virtual void Dispose(bool disposing) { }
    }

    /// <summary>Writes characters. Subclasses supply <see cref="Write(char)"/>.</summary>
    public abstract class TextWriter : IDisposable
    {
        public static readonly TextWriter Null = new NullTextWriter();

        protected char[] CoreNewLine = new char[] { '\n' };

        protected TextWriter() { }

        protected TextWriter(IFormatProvider formatProvider) { FormatProvider = formatProvider; }

        public abstract Encoding Encoding { get; }

        public virtual IFormatProvider FormatProvider { get; }

        public virtual string NewLine
        {
            get => new string(CoreNewLine);
            set => CoreNewLine = (value ?? "\n").ToCharArray();
        }

        public virtual void Write(char value) { }

        public virtual void Write(char[] buffer)
        {
            if (buffer != null) Write(buffer, 0, buffer.Length);
        }

        public virtual void Write(char[] buffer, int index, int count)
        {
            IoErrors.CheckRange(buffer, index, count);
            for (int i = 0; i < count; i++) Write(buffer[index + i]);
        }

        public virtual void Write(string value)
        {
            if (value == null) return;
            for (int i = 0; i < value.Length; i++) Write(value[i]);
        }

        public virtual void Write(bool value) => Write(value ? "True" : "False");
        public virtual void Write(int value) => Write(value.ToString());
        public virtual void Write(uint value) => Write(value.ToString());
        public virtual void Write(long value) => Write(value.ToString());
        public virtual void Write(ulong value) => Write(value.ToString());
        public virtual void Write(float value) => Write(value.ToString());
        public virtual void Write(double value) => Write(value.ToString());
        public virtual void Write(decimal value) => Write(value.ToString());
        public virtual void Write(object value)
        {
            if (value != null) Write(value.ToString());
        }

        public virtual void Write(string format, object arg0) => Write(string.Format(format, arg0));
        public virtual void Write(string format, object arg0, object arg1) => Write(string.Format(format, arg0, arg1));
        public virtual void Write(string format, object arg0, object arg1, object arg2) => Write(string.Format(format, arg0, arg1, arg2));
        public virtual void Write(string format, params object[] arg) => Write(string.Format(format, arg));

        public virtual void WriteLine() => Write(CoreNewLine);

        public virtual void WriteLine(char value)
        {
            Write(value);
            WriteLine();
        }

        public virtual void WriteLine(char[] buffer)
        {
            Write(buffer);
            WriteLine();
        }

        public virtual void WriteLine(char[] buffer, int index, int count)
        {
            Write(buffer, index, count);
            WriteLine();
        }

        public virtual void WriteLine(string value)
        {
            Write(value);
            WriteLine();
        }

        public virtual void WriteLine(bool value) { Write(value); WriteLine(); }
        public virtual void WriteLine(int value) { Write(value); WriteLine(); }
        public virtual void WriteLine(uint value) { Write(value); WriteLine(); }
        public virtual void WriteLine(long value) { Write(value); WriteLine(); }
        public virtual void WriteLine(ulong value) { Write(value); WriteLine(); }
        public virtual void WriteLine(float value) { Write(value); WriteLine(); }
        public virtual void WriteLine(double value) { Write(value); WriteLine(); }
        public virtual void WriteLine(decimal value) { Write(value); WriteLine(); }
        public virtual void WriteLine(object value) { Write(value); WriteLine(); }

        public virtual void WriteLine(string format, object arg0) => WriteLine(string.Format(format, arg0));
        public virtual void WriteLine(string format, object arg0, object arg1) => WriteLine(string.Format(format, arg0, arg1));
        public virtual void WriteLine(string format, object arg0, object arg1, object arg2) => WriteLine(string.Format(format, arg0, arg1, arg2));
        public virtual void WriteLine(string format, params object[] arg) => WriteLine(string.Format(format, arg));

        public virtual Task WriteAsync(string value)
        {
            Write(value);
            return Task.CompletedTask;
        }

        public virtual Task WriteLineAsync(string value)
        {
            WriteLine(value);
            return Task.CompletedTask;
        }

        public virtual Task FlushAsync()
        {
            Flush();
            return Task.CompletedTask;
        }

        public virtual void Flush() { }

        public virtual void Close() => Dispose(true);

        public void Dispose() => Dispose(true);

        protected virtual void Dispose(bool disposing) { }

        private sealed class NullTextWriter : TextWriter
        {
            public override Encoding Encoding => Encoding.UTF8;
            public override void Write(char value) { }
            public override void Write(string value) { }
        }
    }

    /// <summary>Reads a string.</summary>
    public class StringReader : TextReader
    {
        private string _s;
        private int _pos;

        public StringReader(string s)
        {
            if (s == null) throw new ArgumentNullException("s");
            _s = s;
        }

        private string Text
        {
            get
            {
                if (_s == null) throw new ObjectDisposedException(null, "Cannot read from a closed TextReader.");
                return _s;
            }
        }

        public override int Peek()
        {
            string s = Text;
            return _pos < s.Length ? s[_pos] : -1;
        }

        public override int Read()
        {
            string s = Text;
            return _pos < s.Length ? s[_pos++] : -1;
        }

        public override int Read(char[] buffer, int index, int count)
        {
            IoErrors.CheckRange(buffer, index, count);
            string s = Text;
            int n = s.Length - _pos;
            if (n > count) n = count;
            if (n <= 0) return 0;
            s.CopyTo(_pos, buffer, index, n);
            _pos += n;
            return n;
        }

        public override string ReadLine()
        {
            string s = Text;
            if (_pos >= s.Length) return null;
            int start = _pos;
            while (_pos < s.Length)
            {
                char c = s[_pos];
                if (c == '\r' || c == '\n')
                {
                    string line = s.Substring(start, _pos - start);
                    _pos++;
                    if (c == '\r' && _pos < s.Length && s[_pos] == '\n') _pos++;
                    return line;
                }
                _pos++;
            }
            return s.Substring(start);
        }

        public override string ReadToEnd()
        {
            string s = Text;
            string rest = _pos == 0 ? s : s.Substring(_pos);
            _pos = s.Length;
            return rest;
        }

        protected override void Dispose(bool disposing)
        {
            _s = null;
        }
    }

    /// <summary>Writes into a <see cref="StringBuilder"/>.</summary>
    public class StringWriter : TextWriter
    {
        private readonly StringBuilder _sb;
        private bool _open = true;

        public StringWriter() : this(new StringBuilder()) { }

        public StringWriter(IFormatProvider formatProvider) : this(new StringBuilder()) { }

        public StringWriter(StringBuilder sb)
        {
            if (sb == null) throw new ArgumentNullException("sb");
            _sb = sb;
        }

        public StringWriter(StringBuilder sb, IFormatProvider formatProvider) : this(sb) { }

        public override Encoding Encoding => Encoding.Unicode;

        public virtual StringBuilder GetStringBuilder() => _sb;

        private void EnsureOpen()
        {
            if (!_open) throw new ObjectDisposedException(null, "Cannot write to a closed TextWriter.");
        }

        public override void Write(char value)
        {
            EnsureOpen();
            _sb.Append(value);
        }

        public override void Write(char[] buffer, int index, int count)
        {
            IoErrors.CheckRange(buffer, index, count);
            EnsureOpen();
            _sb.Append(buffer, index, count);
        }

        public override void Write(string value)
        {
            EnsureOpen();
            if (value != null) _sb.Append(value);
        }

        public override string ToString() => _sb.ToString();

        protected override void Dispose(bool disposing)
        {
            _open = false;
        }
    }

    /// <summary>
    /// Reads text from a stream. The stream is decoded on the first read, all
    /// of it: a reader here sees the stream as it is at that moment.
    /// </summary>
    public class StreamReader : TextReader
    {
        public static readonly new StreamReader Null = new StreamReader(Stream.Null);

        private Stream _stream;
        private Encoding _encoding;
        private readonly bool _detect;
        private readonly bool _leaveOpen;
        private string _text;
        private int _pos;

        public StreamReader(Stream stream) : this(stream, Encoding.UTF8, true, -1, false) { }
        public StreamReader(Stream stream, bool detectEncodingFromByteOrderMarks) : this(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks, -1, false) { }
        public StreamReader(Stream stream, Encoding encoding) : this(stream, encoding, true, -1, false) { }
        public StreamReader(Stream stream, Encoding encoding, bool detectEncodingFromByteOrderMarks) : this(stream, encoding, detectEncodingFromByteOrderMarks, -1, false) { }
        public StreamReader(Stream stream, Encoding encoding, bool detectEncodingFromByteOrderMarks, int bufferSize) : this(stream, encoding, detectEncodingFromByteOrderMarks, bufferSize, false) { }

        public StreamReader(Stream stream, Encoding encoding = null, bool detectEncodingFromByteOrderMarks = true, int bufferSize = -1, bool leaveOpen = false)
        {
            if (stream == null) throw new ArgumentNullException("stream");
            if (!stream.CanRead) throw new ArgumentException("Stream was not readable.");
            _stream = stream;
            _encoding = encoding ?? Encoding.UTF8;
            _detect = detectEncodingFromByteOrderMarks;
            _leaveOpen = leaveOpen;
        }

        public virtual Stream BaseStream => _stream;

        public virtual Encoding CurrentEncoding => _encoding;

        public bool EndOfStream
        {
            get
            {
                Load();
                return _pos >= _text.Length;
            }
        }

        public void DiscardBufferedData()
        {
            _text = null;
            _pos = 0;
        }

        private void Load()
        {
            if (_text != null) return;
            if (_stream == null) throw new ObjectDisposedException(null, "Cannot read from a closed TextReader.");
            MemoryStream all = new MemoryStream();
            _stream.CopyTo(all);
            byte[] bytes = all.ToArray();
            int skip = 0;
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF && (_detect || _encoding.CodePage == 65001))
            {
                skip = 3;
                _encoding = Encoding.UTF8;
            }
            _text = skip == bytes.Length ? string.Empty : _encoding.GetString(bytes, skip, bytes.Length - skip);
            _pos = 0;
        }

        public override int Peek()
        {
            Load();
            return _pos < _text.Length ? _text[_pos] : -1;
        }

        public override int Read()
        {
            Load();
            return _pos < _text.Length ? _text[_pos++] : -1;
        }

        public override int Read(char[] buffer, int index, int count)
        {
            IoErrors.CheckRange(buffer, index, count);
            Load();
            int n = _text.Length - _pos;
            if (n > count) n = count;
            if (n <= 0) return 0;
            _text.CopyTo(_pos, buffer, index, n);
            _pos += n;
            return n;
        }

        public override string ReadLine()
        {
            Load();
            string s = _text;
            if (_pos >= s.Length) return null;
            int start = _pos;
            while (_pos < s.Length)
            {
                char c = s[_pos];
                if (c == '\r' || c == '\n')
                {
                    string line = s.Substring(start, _pos - start);
                    _pos++;
                    if (c == '\r' && _pos < s.Length && s[_pos] == '\n') _pos++;
                    return line;
                }
                _pos++;
            }
            return s.Substring(start);
        }

        public override string ReadToEnd()
        {
            Load();
            string rest = _pos == 0 ? _text : _text.Substring(_pos);
            _pos = _text.Length;
            return rest;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _stream != null && !_leaveOpen) _stream.Close();
            _stream = null;
        }
    }

    /// <summary>
    /// Writes text to a stream, encoded on <see cref="Flush"/> (and on every
    /// write when <see cref="AutoFlush"/> is set). No byte-order mark is
    /// written.
    /// </summary>
    public class StreamWriter : TextWriter
    {
        public static readonly new StreamWriter Null = new StreamWriter(Stream.Null);

        private Stream _stream;
        private readonly Encoding _encoding;
        private readonly bool _leaveOpen;
        private readonly StringBuilder _pending = new StringBuilder();

        public StreamWriter(Stream stream) : this(stream, null, -1, false) { }
        public StreamWriter(Stream stream, Encoding encoding) : this(stream, encoding, -1, false) { }
        public StreamWriter(Stream stream, Encoding encoding, int bufferSize) : this(stream, encoding, bufferSize, false) { }

        public StreamWriter(Stream stream, Encoding encoding = null, int bufferSize = -1, bool leaveOpen = false)
        {
            if (stream == null) throw new ArgumentNullException("stream");
            if (!stream.CanWrite) throw new ArgumentException("Stream was not writable.");
            _stream = stream;
            _encoding = encoding ?? Encoding.UTF8;
            _leaveOpen = leaveOpen;
        }

        public virtual bool AutoFlush { get; set; }

        public virtual Stream BaseStream => _stream;

        public override Encoding Encoding => _encoding;

        private void EnsureOpen()
        {
            if (_stream == null) throw new ObjectDisposedException(null, "Cannot write to a closed TextWriter.");
        }

        public override void Write(char value)
        {
            EnsureOpen();
            _pending.Append(value);
            if (AutoFlush) Flush();
        }

        public override void Write(char[] buffer, int index, int count)
        {
            IoErrors.CheckRange(buffer, index, count);
            EnsureOpen();
            _pending.Append(buffer, index, count);
            if (AutoFlush) Flush();
        }

        public override void Write(string value)
        {
            EnsureOpen();
            if (value != null) _pending.Append(value);
            if (AutoFlush) Flush();
        }

        public override void Flush()
        {
            EnsureOpen();
            if (_pending.Length > 0)
            {
                byte[] bytes = _encoding.GetBytes(_pending.ToString());
                _pending.Clear();
                _stream.Write(bytes, 0, bytes.Length);
            }
            _stream.Flush();
        }

        protected override void Dispose(bool disposing)
        {
            if (_stream == null) return;
            if (disposing)
            {
                Flush();
                if (!_leaveOpen) _stream.Close();
            }
            _stream = null;
        }
    }
}
