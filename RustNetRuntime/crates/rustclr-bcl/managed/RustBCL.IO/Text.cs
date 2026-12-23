using System.Text;
using System.Threading;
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

        public virtual ValueTask<string> ReadLineAsync(CancellationToken cancellationToken) => new ValueTask<string>(ReadLineAsync());

        public virtual Task<string> ReadToEndAsync() => Task.FromResult(ReadToEnd());

        public virtual Task<string> ReadToEndAsync(CancellationToken cancellationToken) => ReadToEndAsync();

        public virtual Task<int> ReadAsync(char[] buffer, int index, int count) => Task.FromResult(Read(buffer, index, count));

        public virtual void Close() => Dispose(true);

        public void Dispose() => Dispose(true);

        protected virtual void Dispose(bool disposing) { }
    }

    /// <summary>Writes characters. Subclasses supply <see cref="Write(char)"/>.</summary>
    public abstract class TextWriter : IDisposable, IAsyncDisposable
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

        public virtual void Write(ReadOnlySpan<char> buffer) => Write(buffer.ToString());
        public virtual void Write(StringBuilder value) => Write(value?.ToString());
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

        public virtual void WriteLine(ReadOnlySpan<char> buffer) => WriteLine(buffer.ToString());
        public virtual void WriteLine(StringBuilder value) => WriteLine(value?.ToString());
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

        public virtual Task WriteAsync(char value) { Write(value); return Task.CompletedTask; }
        public Task WriteAsync(char[] buffer) { Write(buffer); return Task.CompletedTask; }
        public virtual Task WriteAsync(char[] buffer, int index, int count) { Write(buffer, index, count); return Task.CompletedTask; }
        public virtual Task WriteAsync(ReadOnlyMemory<char> buffer, System.Threading.CancellationToken cancellationToken = default) { Write(buffer.ToString()); return Task.CompletedTask; }
        public virtual Task WriteLineAsync() { WriteLine(); return Task.CompletedTask; }
        public virtual Task WriteLineAsync(char value) { WriteLine(value); return Task.CompletedTask; }
        public virtual Task FlushAsync(System.Threading.CancellationToken cancellationToken) => FlushAsync();
        public virtual ValueTask DisposeAsync() { Dispose(); return default; }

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
        // What has been decoded, from _pos on not yet read. Reading
        // synchronously decodes the whole stream at once; reading
        // asynchronously takes what each read of the stream brings.
        private string _text = string.Empty;
        private int _pos;
        private bool _started;
        private bool _ended;
        private byte[] _partial = new byte[0];

        public StreamReader(string path) : this(path, Encoding.UTF8, true) { }
        public StreamReader(string path, bool detectEncodingFromByteOrderMarks) : this(path, Encoding.UTF8, detectEncodingFromByteOrderMarks) { }
        public StreamReader(string path, Encoding encoding) : this(path, encoding, true) { }
        public StreamReader(string path, Encoding encoding, bool detectEncodingFromByteOrderMarks) : this(Opened(path, FileMode.Open, FileAccess.Read), encoding, detectEncodingFromByteOrderMarks, -1, false) { }
        public StreamReader(string path, Encoding encoding, bool detectEncodingFromByteOrderMarks, int bufferSize) : this(path, encoding, detectEncodingFromByteOrderMarks) { }

        /// <summary>The file, or the complaint .NET has about its name.</summary>
        internal static Stream Opened(string path, FileMode mode, FileAccess access)
        {
            if (path == null) throw new ArgumentNullException("path");
            if (path.Length == 0) throw new ArgumentException("The value cannot be an empty string.", "path");
            return new FileStream(path, mode, access);
        }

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
            _text = string.Empty;
            _pos = 0;
            _ended = false;
            _partial = new byte[0];
        }

        private void EnsureOpen()
        {
            if (_stream == null) throw new ObjectDisposedException(null, "Cannot read from a closed TextReader.");
        }

        private void Load()
        {
            if (_ended) return;
            EnsureOpen();
            MemoryStream all = new MemoryStream();
            _stream.CopyTo(all);
            Decode(all.ToArray(), true);
        }

        private async Task<bool> MoreAsync(CancellationToken cancellationToken)
        {
            if (_ended) return false;
            EnsureOpen();
            byte[] buffer = new byte[4096];
            int n = await _stream.ReadAsync(buffer, 0, buffer.Length, cancellationToken);
            byte[] bytes = new byte[n];
            Array.Copy(buffer, 0, bytes, 0, n);
            Decode(bytes, n == 0);
            return true;
        }

        private void Decode(byte[] read, bool last)
        {
            byte[] bytes = read;
            if (_partial.Length > 0)
            {
                bytes = new byte[_partial.Length + read.Length];
                Array.Copy(_partial, 0, bytes, 0, _partial.Length);
                Array.Copy(read, 0, bytes, _partial.Length, read.Length);
                _partial = new byte[0];
            }
            int skip = 0;
            if (!_started)
            {
                if (bytes.Length < 3 && !last)
                {
                    _partial = bytes;
                    return;
                }
                _started = true;
                if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF && (_detect || _encoding.CodePage == 65001))
                {
                    skip = 3;
                    _encoding = Encoding.UTF8;
                }
            }
            int end = bytes.Length;
            if (last) _ended = true;
            else end -= Unfinished(bytes);
            if (end < bytes.Length)
            {
                _partial = new byte[bytes.Length - end];
                Array.Copy(bytes, end, _partial, 0, _partial.Length);
            }
            string text = end <= skip ? string.Empty : _encoding.GetString(bytes, skip, end - skip);
            _text = _pos >= _text.Length ? text : _text.Substring(_pos) + text;
            _pos = 0;
        }

        // How many bytes at the end begin a character that is not all there.
        private int Unfinished(byte[] bytes)
        {
            if (_encoding.CodePage == 1200 || _encoding.CodePage == 1201) return bytes.Length % 2;
            if (_encoding.CodePage != 65001) return 0;
            for (int back = 1; back <= 3 && back <= bytes.Length; back++)
            {
                byte b = bytes[bytes.Length - back];
                if (b < 0x80) return 0;
                if (b < 0xC0) continue;
                int wanted = b >= 0xF0 ? 4 : b >= 0xE0 ? 3 : 2;
                return back < wanted ? back : 0;
            }
            return 0;
        }

        private string TakeLine()
        {
            string s = _text;
            int at = _pos;
            while (at < s.Length && s[at] != '\r' && s[at] != '\n') at++;
            // A \r at the very end may be half of a \r\n.
            if (at >= s.Length || (s[at] == '\r' && at + 1 == s.Length && !_ended)) return null;
            string line = s.Substring(_pos, at - _pos);
            _pos = at + (s[at] == '\r' && at + 1 < s.Length && s[at + 1] == '\n' ? 2 : 1);
            return line;
        }

        public override async Task<string> ReadLineAsync() => await ReadLineAsync(CancellationToken.None);

        public override async ValueTask<string> ReadLineAsync(CancellationToken cancellationToken)
        {
            while (true)
            {
                string line = TakeLine();
                if (line != null) return line;
                if (await MoreAsync(cancellationToken)) continue;
                if (_pos >= _text.Length) return null;
                line = _text.Substring(_pos);
                _pos = _text.Length;
                return line;
            }
        }

        public override Task<string> ReadToEndAsync() => ReadToEndAsync(CancellationToken.None);

        public override async Task<string> ReadToEndAsync(CancellationToken cancellationToken)
        {
            StringBuilder all = new StringBuilder();
            do
            {
                all.Append(_text, _pos, _text.Length - _pos);
                _pos = _text.Length;
            }
            while (await MoreAsync(cancellationToken));
            return all.ToString();
        }

        public override async Task<int> ReadAsync(char[] buffer, int index, int count)
        {
            IoErrors.CheckRange(buffer, index, count);
            while (_pos >= _text.Length && await MoreAsync(CancellationToken.None)) { }
            int n = Math.Min(count, _text.Length - _pos);
            if (n <= 0) return 0;
            _text.CopyTo(_pos, buffer, index, n);
            _pos += n;
            return n;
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

        public StreamWriter(string path) : this(path, false, null) { }
        public StreamWriter(string path, bool append) : this(path, append, null) { }
        public StreamWriter(string path, bool append, Encoding encoding) : this(StreamReader.Opened(path, append ? FileMode.Append : FileMode.Create, FileAccess.Write), encoding, -1, false) { }
        public StreamWriter(string path, bool append, Encoding encoding, int bufferSize) : this(path, append, encoding) { }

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
