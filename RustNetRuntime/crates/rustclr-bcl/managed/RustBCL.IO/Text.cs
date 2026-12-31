using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace System.IO
{
    /// <summary>Reads characters. Subclasses supply <see cref="Peek"/> and <see cref="Read()"/>.</summary>
    public abstract class TextReader : MarshalByRefObject, IDisposable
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

        public virtual int Read(Span<char> buffer)
        {
            char[] some = new char[buffer.Length];
            int n = Read(some, 0, some.Length);
            if ((uint)n > (uint)buffer.Length) throw new IOException("The read operation returned an invalid length.");
            new ReadOnlySpan<char>(some, 0, n).CopyTo(buffer);
            return n;
        }

        public virtual int ReadBlock(char[] buffer, int index, int count)
        {
            int n, total = 0;
            do
            {
                n = Read(buffer, index + total, count - total);
                total += n;
            }
            while (n > 0 && total < count);
            return total;
        }

        public virtual int ReadBlock(Span<char> buffer)
        {
            char[] some = new char[buffer.Length];
            int n = ReadBlock(some, 0, some.Length);
            new ReadOnlySpan<char>(some, 0, n).CopyTo(buffer);
            return n;
        }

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
            char[] some = new char[4096];
            StringBuilder sb = new StringBuilder();
            int n;
            while ((n = Read(some, 0, some.Length)) != 0) sb.Append(some, 0, n);
            return sb.ToString();
        }

        public virtual Task<string> ReadLineAsync() => Task.FromResult(ReadLine());

        public virtual ValueTask<string> ReadLineAsync(CancellationToken cancellationToken)
            => cancellationToken.IsCancellationRequested ? ValueTask.FromCanceled<string>(cancellationToken) : new ValueTask<string>(ReadLineAsync());

        public virtual Task<string> ReadToEndAsync() => ReadToEndAsync(CancellationToken.None);

        public virtual async Task<string> ReadToEndAsync(CancellationToken cancellationToken)
        {
            char[] some = new char[4096];
            StringBuilder sb = new StringBuilder();
            int n;
            while ((n = await ReadAsync(new Memory<char>(some), cancellationToken).ConfigureAwait(false)) != 0) sb.Append(some, 0, n);
            return sb.ToString();
        }

        public virtual Task<int> ReadAsync(char[] buffer, int index, int count)
        {
            IoErrors.CheckRange(buffer, index, count);
            return Task.FromResult(Read(buffer, index, count));
        }

        public virtual async ValueTask<int> ReadAsync(Memory<char> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            char[] some = new char[buffer.Length];
            int n = await ReadAsync(some, 0, some.Length).ConfigureAwait(false);
            new ReadOnlySpan<char>(some, 0, n).CopyTo(buffer.Span);
            return n;
        }

        public virtual async Task<int> ReadBlockAsync(char[] buffer, int index, int count)
        {
            IoErrors.CheckRange(buffer, index, count);
            return await ReadBlockAsync(new Memory<char>(buffer, index, count)).ConfigureAwait(false);
        }

        public virtual async ValueTask<int> ReadBlockAsync(Memory<char> buffer, CancellationToken cancellationToken = default)
        {
            int n, total = 0;
            do
            {
                n = await ReadAsync(buffer.Slice(total), cancellationToken).ConfigureAwait(false);
                total += n;
            }
            while (n > 0 && total < buffer.Length);
            return total;
        }

        public virtual void Close() { Dispose(true); GC.SuppressFinalize(this); }

        public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }

        protected virtual void Dispose(bool disposing) { }

        public static TextReader Synchronized(TextReader reader)
        {
            if (reader == null) throw new ArgumentNullException("reader");
            return reader as Shared ?? new Shared(reader);
        }

        /// <summary>One thread at a time.</summary>
        private sealed class Shared : TextReader
        {
            private readonly TextReader _in;
            internal Shared(TextReader reader) { _in = reader; }
            public override void Close() { lock (this) _in.Close(); }
            protected override void Dispose(bool disposing) { lock (this) if (disposing) _in.Dispose(); }
            public override int Peek() { lock (this) return _in.Peek(); }
            public override int Read() { lock (this) return _in.Read(); }
            public override int Read(char[] buffer, int index, int count) { lock (this) return _in.Read(buffer, index, count); }
            public override int ReadBlock(char[] buffer, int index, int count) { lock (this) return _in.ReadBlock(buffer, index, count); }
            public override string ReadLine() { lock (this) return _in.ReadLine(); }
            public override string ReadToEnd() { lock (this) return _in.ReadToEnd(); }
            public override Task<string> ReadToEndAsync(CancellationToken cancellationToken) => Task.FromResult(ReadToEnd());
        }
    }

    /// <summary>Writes characters. Subclasses supply <see cref="Write(char)"/>.</summary>
    public abstract class TextWriter : MarshalByRefObject, IDisposable, IAsyncDisposable
    {
        public static readonly TextWriter Null = new NullTextWriter();

        protected char[] CoreNewLine = Environment.NewLine.ToCharArray();
        private readonly IFormatProvider _provider;

        protected TextWriter() { }

        protected TextWriter(IFormatProvider formatProvider) { _provider = formatProvider; }

        public abstract Encoding Encoding { get; }

        public virtual IFormatProvider FormatProvider => _provider ?? System.Globalization.CultureInfo.CurrentCulture;

        public virtual string NewLine
        {
            get => new string(CoreNewLine);
            set => CoreNewLine = (value ?? Environment.NewLine).ToCharArray();
        }

        // What it was made with, so that nothing is asked for a culture that
        // the plain conversions have already.
        private protected string Said<T>(T value) where T : IFormattable => _provider == null ? value.ToString() : value.ToString(null, _provider);
        private string Filled(string format, params object[] arg) => _provider == null ? string.Format(format, arg) : string.Format(_provider, format, arg);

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

        public virtual void Write(ReadOnlySpan<char> buffer)
        {
            char[] some = buffer.ToArray();
            Write(some, 0, some.Length);
        }

        public virtual void Write(string value)
        {
            if (value != null) Write(value.ToCharArray());
        }

        public virtual void Write(StringBuilder value)
        {
            if (value != null) Write(value.ToString());
        }

        public virtual void Write(bool value) => Write(value ? "True" : "False");
        public virtual void Write(int value) => Write(Said(value));
        public virtual void Write(uint value) => Write(Said(value));
        public virtual void Write(long value) => Write(Said(value));
        public virtual void Write(ulong value) => Write(Said(value));
        public virtual void Write(float value) => Write(Said(value));
        public virtual void Write(double value) => Write(Said(value));
        public virtual void Write(decimal value) => Write(Said(value));

        public virtual void Write(object value)
        {
            if (value == null) return;
            Write(value is IFormattable f ? f.ToString(null, FormatProvider) : value.ToString());
        }

        public virtual void Write(string format, object arg0) => Write(Filled(format, arg0));
        public virtual void Write(string format, object arg0, object arg1) => Write(Filled(format, arg0, arg1));
        public virtual void Write(string format, object arg0, object arg1, object arg2) => Write(Filled(format, arg0, arg1, arg2));
        public virtual void Write(string format, params object[] arg) => Write(Filled(format, arg));
        public virtual void Write(string format, params ReadOnlySpan<object> arg) => Write(Filled(format, arg.ToArray()));

        public virtual void WriteLine() => Write(CoreNewLine);

        public virtual void WriteLine(char value) { Write(value); WriteLine(); }
        public virtual void WriteLine(char[] buffer) { Write(buffer); WriteLine(); }
        public virtual void WriteLine(char[] buffer, int index, int count) { Write(buffer, index, count); WriteLine(); }
        public virtual void WriteLine(ReadOnlySpan<char> buffer) { Write(buffer); WriteLine(); }

        public virtual void WriteLine(string value)
        {
            if (value != null) Write(value);
            WriteLine();
        }

        public virtual void WriteLine(StringBuilder value) { Write(value); WriteLine(); }
        public virtual void WriteLine(bool value) { Write(value); WriteLine(); }
        public virtual void WriteLine(int value) { Write(value); WriteLine(); }
        public virtual void WriteLine(uint value) { Write(value); WriteLine(); }
        public virtual void WriteLine(long value) { Write(value); WriteLine(); }
        public virtual void WriteLine(ulong value) { Write(value); WriteLine(); }
        public virtual void WriteLine(float value) { Write(value); WriteLine(); }
        public virtual void WriteLine(double value) { Write(value); WriteLine(); }
        public virtual void WriteLine(decimal value) { Write(value); WriteLine(); }

        public virtual void WriteLine(object value)
        {
            if (value == null) WriteLine();
            else WriteLine(value is IFormattable f ? f.ToString(null, FormatProvider) : value.ToString());
        }

        public virtual void WriteLine(string format, object arg0) => WriteLine(Filled(format, arg0));
        public virtual void WriteLine(string format, object arg0, object arg1) => WriteLine(Filled(format, arg0, arg1));
        public virtual void WriteLine(string format, object arg0, object arg1, object arg2) => WriteLine(Filled(format, arg0, arg1, arg2));
        public virtual void WriteLine(string format, params object[] arg) => WriteLine(Filled(format, arg));
        public virtual void WriteLine(string format, params ReadOnlySpan<object> arg) => WriteLine(Filled(format, arg.ToArray()));

        public virtual Task WriteAsync(char value) { Write(value); return Task.CompletedTask; }
        public virtual Task WriteAsync(string value) { Write(value); return Task.CompletedTask; }
        public Task WriteAsync(char[] buffer) => buffer == null ? Task.CompletedTask : WriteAsync(buffer, 0, buffer.Length);
        public virtual Task WriteAsync(char[] buffer, int index, int count) { Write(buffer, index, count); return Task.CompletedTask; }

        public virtual Task WriteAsync(ReadOnlyMemory<char> buffer, CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested) return Task.FromCanceled(cancellationToken);
            char[] some = buffer.ToArray();
            return WriteAsync(some, 0, some.Length);
        }

        public virtual Task WriteAsync(StringBuilder value, CancellationToken cancellationToken = default)
            => cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : value == null ? Task.CompletedTask : WriteAsync(value.ToString());

        public virtual Task WriteLineAsync() => WriteAsync(CoreNewLine);
        public virtual Task WriteLineAsync(char value) { WriteLine(value); return Task.CompletedTask; }
        public virtual Task WriteLineAsync(string value) { WriteLine(value); return Task.CompletedTask; }
        public Task WriteLineAsync(char[] buffer) => buffer == null ? WriteLineAsync() : WriteLineAsync(buffer, 0, buffer.Length);
        public virtual Task WriteLineAsync(char[] buffer, int index, int count) { WriteLine(buffer, index, count); return Task.CompletedTask; }

        public virtual Task WriteLineAsync(ReadOnlyMemory<char> buffer, CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested) return Task.FromCanceled(cancellationToken);
            char[] some = buffer.ToArray();
            return WriteLineAsync(some, 0, some.Length);
        }

        public virtual Task WriteLineAsync(StringBuilder value, CancellationToken cancellationToken = default)
            => cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : WriteLineAsync(value?.ToString());

        public virtual void Flush() { }

        public virtual Task FlushAsync() { Flush(); return Task.CompletedTask; }

        public virtual Task FlushAsync(CancellationToken cancellationToken)
            => cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : FlushAsync();

        public virtual ValueTask DisposeAsync() { Dispose(); return default; }

        public virtual void Close() { Dispose(true); GC.SuppressFinalize(this); }

        public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }

        protected virtual void Dispose(bool disposing) { }

        public static TextWriter Synchronized(TextWriter writer)
        {
            if (writer == null) throw new ArgumentNullException("writer");
            return writer as Shared ?? new Shared(writer);
        }

        /// <summary>A writer that writes to each of these.</summary>
        public static TextWriter CreateBroadcasting(params TextWriter[] writers)
        {
            if (writers == null) throw new ArgumentNullException("writers");
            foreach (TextWriter w in writers) if (w == null) throw new ArgumentNullException("writers");
            return writers.Length == 0 ? Null : new Many((TextWriter[])writers.Clone());
        }

        private sealed class NullTextWriter : TextWriter
        {
            internal NullTextWriter() : base(System.Globalization.CultureInfo.InvariantCulture) { }
            public override Encoding Encoding => Encoding.Unicode;
            public override void Write(char value) { }
            public override void Write(char[] buffer, int index, int count) { }
            public override void Write(string value) { }
            public override void WriteLine() { }
        }

        /// <summary>One thread at a time.</summary>
        private sealed class Shared : TextWriter
        {
            private readonly TextWriter _out;
            internal Shared(TextWriter writer) { _out = writer; }
            public override Encoding Encoding => _out.Encoding;
            public override IFormatProvider FormatProvider => _out.FormatProvider;
            public override string NewLine { get { lock (this) return _out.NewLine; } set { lock (this) _out.NewLine = value; } }
            public override void Close() { lock (this) _out.Close(); }
            protected override void Dispose(bool disposing) { lock (this) if (disposing) _out.Dispose(); }
            public override void Flush() { lock (this) _out.Flush(); }
            public override void Write(char value) { lock (this) _out.Write(value); }
            public override void Write(char[] buffer, int index, int count) { lock (this) _out.Write(buffer, index, count); }
            public override void Write(string value) { lock (this) _out.Write(value); }
            public override void Write(object value) { lock (this) _out.Write(value); }
            public override void WriteLine() { lock (this) _out.WriteLine(); }
            public override void WriteLine(char value) { lock (this) _out.WriteLine(value); }
            public override void WriteLine(char[] buffer) { lock (this) _out.WriteLine(buffer); }
            public override void WriteLine(char[] buffer, int index, int count) { lock (this) _out.WriteLine(buffer, index, count); }
            public override void WriteLine(ReadOnlySpan<char> buffer) { lock (this) _out.WriteLine(buffer); }
            public override void WriteLine(string value) { lock (this) _out.WriteLine(value); }
            public override void WriteLine(StringBuilder value) { lock (this) _out.WriteLine(value); }
            public override void WriteLine(bool value) { lock (this) _out.WriteLine(value); }
            public override void WriteLine(int value) { lock (this) _out.WriteLine(value); }
            public override void WriteLine(uint value) { lock (this) _out.WriteLine(value); }
            public override void WriteLine(long value) { lock (this) _out.WriteLine(value); }
            public override void WriteLine(ulong value) { lock (this) _out.WriteLine(value); }
            public override void WriteLine(float value) { lock (this) _out.WriteLine(value); }
            public override void WriteLine(double value) { lock (this) _out.WriteLine(value); }
            public override void WriteLine(decimal value) { lock (this) _out.WriteLine(value); }
            public override void WriteLine(object value) { lock (this) _out.WriteLine(value); }
        }

        private sealed class Many : TextWriter
        {
            private readonly TextWriter[] _all;
            internal Many(TextWriter[] writers) { _all = writers; }
            public override Encoding Encoding => _all[0].Encoding;
            public override IFormatProvider FormatProvider => _all[0].FormatProvider;
            public override string NewLine
            {
                get => base.NewLine;
                set { base.NewLine = value; foreach (TextWriter w in _all) w.NewLine = value; }
            }
            public override void Close() { foreach (TextWriter w in _all) w.Close(); }
            protected override void Dispose(bool disposing) { if (disposing) foreach (TextWriter w in _all) w.Dispose(); }
            public override async ValueTask DisposeAsync() { foreach (TextWriter w in _all) await w.DisposeAsync().ConfigureAwait(false); }
            public override void Flush() { foreach (TextWriter w in _all) w.Flush(); }
            public override async Task FlushAsync() { foreach (TextWriter w in _all) await w.FlushAsync().ConfigureAwait(false); }
            public override void Write(char value) { foreach (TextWriter w in _all) w.Write(value); }
            public override void Write(char[] buffer, int index, int count) { foreach (TextWriter w in _all) w.Write(buffer, index, count); }
            public override void Write(string value) { foreach (TextWriter w in _all) w.Write(value); }
            public override void WriteLine() { foreach (TextWriter w in _all) w.WriteLine(); }
            public override void WriteLine(string value) { foreach (TextWriter w in _all) w.WriteLine(value); }
            public override async Task WriteAsync(string value) { foreach (TextWriter w in _all) await w.WriteAsync(value).ConfigureAwait(false); }
            public override async Task WriteLineAsync(string value) { foreach (TextWriter w in _all) await w.WriteLineAsync(value).ConfigureAwait(false); }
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

        private string Text => _s ?? throw new ObjectDisposedException(null, "Cannot read from a closed TextReader.");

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
            int n = Math.Min(s.Length - _pos, count);
            if (n <= 0) return 0;
            s.CopyTo(_pos, buffer, index, n);
            _pos += n;
            return n;
        }

        // A class of the program's own may have changed the one over arrays.
        public override int Read(Span<char> buffer)
        {
            if (GetType() != typeof(StringReader)) return base.Read(buffer);
            string s = Text;
            int n = Math.Min(s.Length - _pos, buffer.Length);
            if (n <= 0) return 0;
            s.AsSpan(_pos, n).CopyTo(buffer);
            _pos += n;
            return n;
        }

        public override int ReadBlock(Span<char> buffer) => Read(buffer);

        public override string ReadLine()
        {
            string s = Text;
            if (_pos >= s.Length) return null;
            int n = s.AsSpan(_pos).IndexOfAny('\r', '\n');
            if (n < 0)
            {
                string rest = s.Substring(_pos);
                _pos = s.Length;
                return rest;
            }
            string line = s.Substring(_pos, n);
            _pos += n + 1;
            if (s[_pos - 1] == '\r' && _pos < s.Length && s[_pos] == '\n') _pos++;
            return line;
        }

        public override string ReadToEnd()
        {
            string s = Text;
            string rest = _pos == 0 ? s : s.Substring(_pos);
            _pos = s.Length;
            return rest;
        }

        public override Task<string> ReadToEndAsync() => Task.FromResult(ReadToEnd());
        public override Task<string> ReadToEndAsync(CancellationToken cancellationToken) => cancellationToken.IsCancellationRequested ? Task.FromCanceled<string>(cancellationToken) : Task.FromResult(ReadToEnd());
        public override ValueTask<int> ReadAsync(Memory<char> buffer, CancellationToken cancellationToken = default) => cancellationToken.IsCancellationRequested ? ValueTask.FromCanceled<int>(cancellationToken) : new ValueTask<int>(Read(buffer.Span));

        public override void Close() => Dispose(true);

        protected override void Dispose(bool disposing)
        {
            _s = null;
            _pos = 0;
            base.Dispose(disposing);
        }
    }

    /// <summary>Writes into a <see cref="StringBuilder"/>.</summary>
    public class StringWriter : TextWriter
    {
        private readonly StringBuilder _sb;
        private bool _open = true;

        public StringWriter() : this(new StringBuilder()) { }
        public StringWriter(IFormatProvider formatProvider) : this(new StringBuilder(), formatProvider) { }
        public StringWriter(StringBuilder sb) : this(sb, null) { }

        public StringWriter(StringBuilder sb, IFormatProvider formatProvider) : base(formatProvider)
        {
            if (sb == null) throw new ArgumentNullException("sb");
            _sb = sb;
        }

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

        public override void Write(ReadOnlySpan<char> buffer)
        {
            if (GetType() != typeof(StringWriter)) { base.Write(buffer); return; }
            EnsureOpen();
            _sb.Append(buffer);
        }

        public override void Write(string value)
        {
            EnsureOpen();
            if (value != null) _sb.Append(value);
        }

        public override string ToString() => _sb.ToString();

        public override void Close() => Dispose(true);

        protected override void Dispose(bool disposing)
        {
            _open = false;
            base.Dispose(disposing);
        }
    }

    /// <summary>Reads text from a stream, a buffer at a time.</summary>
    public class StreamReader : TextReader
    {
        public static readonly new StreamReader Null = new StreamReader(Stream.Null);

        private Stream _stream;
        private Encoding _encoding;
        private Decoder _decoder;
        private readonly bool _detect;
        private readonly bool _leaveOpen;
        private readonly byte[] _bytes;
        private int _held;      // bytes read while the start of the text is not settled
        private bool _started;  // past any byte order mark
        private bool _short;    // the last read brought less than there was room for
        private char[] _chars = new char[0];
        private int _pos, _len; // what is decoded and not yet read
        private bool _closed;

        public StreamReader(string path) : this(path, Encoding.UTF8, true) { }
        public StreamReader(string path, bool detectEncodingFromByteOrderMarks) : this(path, Encoding.UTF8, detectEncodingFromByteOrderMarks) { }
        public StreamReader(string path, Encoding encoding) : this(path, encoding, true) { }
        public StreamReader(string path, Encoding encoding, bool detectEncodingFromByteOrderMarks) : this(path, encoding, detectEncodingFromByteOrderMarks, 4096) { }
        public StreamReader(string path, Encoding encoding, bool detectEncodingFromByteOrderMarks, int bufferSize) : this(Opened(path, FileMode.Open, FileAccess.Read), encoding, detectEncodingFromByteOrderMarks, bufferSize, false) { }
        public StreamReader(string path, FileStreamOptions options) : this(path, Encoding.UTF8, true, options) { }
        public StreamReader(string path, Encoding encoding, bool detectEncodingFromByteOrderMarks, FileStreamOptions options) : this(Opened(path, options, FileAccess.Read), encoding, detectEncodingFromByteOrderMarks, 4096, false) { }

        /// <summary>The file, or the complaint .NET has about its name.</summary>
        internal static Stream Opened(string path, FileMode mode, FileAccess access)
        {
            if (path == null) throw new ArgumentNullException("path");
            if (path.Length == 0) throw new ArgumentException("The value cannot be an empty string.", "path");
            return new FileStream(path, mode, access);
        }

        internal static Stream Opened(string path, FileStreamOptions options, FileAccess needed)
        {
            if (path == null) throw new ArgumentNullException("path");
            if (path.Length == 0) throw new ArgumentException("The value cannot be an empty string.", "path");
            if (options == null) throw new ArgumentNullException("options");
            if ((options.Access & needed) == 0) throw new ArgumentException(needed == FileAccess.Read ? "Stream was not readable." : "Stream was not writable.", "options");
            return new FileStream(path, options);
        }

        public StreamReader(Stream stream) : this(stream, true) { }
        public StreamReader(Stream stream, bool detectEncodingFromByteOrderMarks) : this(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks, -1, false) { }
        public StreamReader(Stream stream, Encoding encoding) : this(stream, encoding, true, -1, false) { }
        public StreamReader(Stream stream, Encoding encoding, bool detectEncodingFromByteOrderMarks) : this(stream, encoding, detectEncodingFromByteOrderMarks, -1, false) { }
        public StreamReader(Stream stream, Encoding encoding, bool detectEncodingFromByteOrderMarks, int bufferSize) : this(stream, encoding, detectEncodingFromByteOrderMarks, bufferSize, false) { }

        public StreamReader(Stream stream, Encoding encoding = null, bool detectEncodingFromByteOrderMarks = true, int bufferSize = -1, bool leaveOpen = false)
        {
            if (stream == null) throw new ArgumentNullException("stream");
            if (!stream.CanRead) throw new ArgumentException("Stream was not readable.");
            if (bufferSize == -1) bufferSize = 1024;
            else if (bufferSize <= 0) throw new ArgumentOutOfRangeException("bufferSize", "Positive number required.");
            _stream = stream;
            _encoding = encoding ?? Encoding.UTF8;
            _decoder = (Decoder)(object)_encoding.GetDecoder();
            _bytes = new byte[Math.Max(bufferSize, 128)];
            _detect = detectEncodingFromByteOrderMarks;
            _leaveOpen = leaveOpen;
        }

        public virtual Stream BaseStream => _stream;

        public virtual Encoding CurrentEncoding => _encoding;

        public bool EndOfStream
        {
            get
            {
                EnsureOpen();
                return _pos >= _len && !Fill();
            }
        }

        public void DiscardBufferedData()
        {
            _pos = _len = _held = 0;
            _decoder = (Decoder)(object)_encoding.GetDecoder();
        }

        private void EnsureOpen()
        {
            if (_closed) throw new ObjectDisposedException(null, "Cannot read from a closed TextReader.");
        }

        private bool Fill()
        {
            while (!Take(_stream.Read(_bytes, _held, _bytes.Length - _held))) { }
            return _len > 0;
        }

        private async Task<bool> FillAsync(CancellationToken cancellationToken)
        {
            while (!Take(await _stream.ReadAsync(new Memory<byte>(_bytes, _held, _bytes.Length - _held), cancellationToken).ConfigureAwait(false))) { }
            return _len > 0;
        }

        /// <summary>Decodes what a read brought. True when there is something to read, or no more will come.</summary>
        private bool Take(int read)
        {
            int have = _held + read, skip = 0;
            _short = have < _bytes.Length;
            if (!_started)
            {
                skip = Mark(have, read == 0);
                if (skip < 0) { _held = have; return false; }
                _started = true;
            }
            _held = 0;
            // What is left of a character from before is at most three bytes.
            int room = Math.Max(_bytes.Length + 4, _encoding.GetMaxCharCount(_bytes.Length));
            if (_chars.Length < room) _chars = new char[room];
            _pos = 0;
            _len = _decoder.GetChars(_bytes, skip, have - skip, _chars, 0, read == 0);
            return _len > 0 || read == 0;
        }

        /// <summary>How many bytes of the text's first are its mark, or -1 when more are needed to say.</summary>
        private int Mark(int have, bool last)
        {
            byte[] b = _bytes;
            if (_detect && have >= 2)
            {
                if (b[0] == 0xFE && b[1] == 0xFF) return Found(Encoding.BigEndianUnicode, 2);
                if (b[0] == 0xFF && b[1] == 0xFE) return have < 4 || b[2] != 0 || b[3] != 0 ? Found(Encoding.Unicode, 2) : Found(Encoding.UTF32, 4);
                if (b[0] == 0xEF && b[1] == 0xBB)
                {
                    if (have >= 3 && b[2] == 0xBF) return Found(Encoding.UTF8, 3);
                    if (have < 3 && !last) return -1;
                }
                if (have >= 4 && b[0] == 0 && b[1] == 0 && b[2] == 0xFE && b[3] == 0xFF) return Found(new UTF32Encoding(true, true), 4);
            }
            else if (_detect && have == 1 && !last && b[0] is 0xFE or 0xFF or 0xEF) return -1;
            byte[] mark = _encoding.GetPreamble();
            for (int i = 0; i < mark.Length; i++)
            {
                if (i >= have) return last ? 0 : -1;
                if (b[i] != mark[i]) return 0;
            }
            return mark.Length;
        }

        private int Found(Encoding encoding, int skip)
        {
            _encoding = encoding;
            _decoder = (Decoder)(object)encoding.GetDecoder();
            return skip;
        }

        public override int Peek()
        {
            EnsureOpen();
            return _pos < _len || Fill() ? _chars[_pos] : -1;
        }

        public override int Read()
        {
            EnsureOpen();
            return _pos < _len || Fill() ? _chars[_pos++] : -1;
        }

        public override int Read(char[] buffer, int index, int count)
        {
            IoErrors.CheckRange(buffer, index, count);
            EnsureOpen();
            int total = 0;
            while (total < count)
            {
                if (_pos >= _len && !Fill()) break;
                int n = Math.Min(_len - _pos, count - total);
                Array.Copy(_chars, _pos, buffer, index + total, n);
                _pos += n;
                total += n;
                // Waiting for the rest could take for ever.
                if (_short) break;
            }
            return total;
        }

        /// <summary>The line up to its end in what is decoded, or null; what there is of it is then in <paramref name="before"/>.</summary>
        private string Line(ref StringBuilder before, out bool half)
        {
            half = false;
            int n = new ReadOnlySpan<char>(_chars, _pos, _len - _pos).IndexOfAny('\r', '\n');
            if (n < 0)
            {
                before ??= new StringBuilder(_len - _pos + 80);
                before.Append(_chars, _pos, _len - _pos);
                _pos = _len;
                return null;
            }
            string line = before == null ? new string(_chars, _pos, n) : before.Append(_chars, _pos, n).ToString();
            _pos += n + 1;
            if (_chars[_pos - 1] != '\r') return line;
            if (_pos >= _len) half = true;
            else if (_chars[_pos] == '\n') _pos++;
            return line;
        }

        public override string ReadLine()
        {
            EnsureOpen();
            if (_pos >= _len && !Fill()) return null;
            StringBuilder before = null;
            do
            {
                string line = Line(ref before, out bool half);
                if (half && Fill() && _chars[_pos] == '\n') _pos++;
                if (line != null) return line;
            }
            while (Fill());
            return before.ToString();
        }

        public override Task<string> ReadLineAsync() => LineAsync(CancellationToken.None);

        public override ValueTask<string> ReadLineAsync(CancellationToken cancellationToken) => new ValueTask<string>(LineAsync(cancellationToken));

        private async Task<string> LineAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureOpen();
            if (_pos >= _len && !await FillAsync(cancellationToken).ConfigureAwait(false)) return null;
            StringBuilder before = null;
            do
            {
                string line = Line(ref before, out bool half);
                if (half && await FillAsync(cancellationToken).ConfigureAwait(false) && _chars[_pos] == '\n') _pos++;
                if (line != null) return line;
            }
            while (await FillAsync(cancellationToken).ConfigureAwait(false));
            return before.ToString();
        }

        public override string ReadToEnd()
        {
            EnsureOpen();
            StringBuilder all = new StringBuilder(_len - _pos);
            do
            {
                all.Append(_chars, _pos, _len - _pos);
                _pos = _len;
            }
            while (Fill());
            return all.ToString();
        }

        public override Task<string> ReadToEndAsync() => ReadToEndAsync(CancellationToken.None);

        public override async Task<string> ReadToEndAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureOpen();
            StringBuilder all = new StringBuilder(_len - _pos);
            do
            {
                all.Append(_chars, _pos, _len - _pos);
                _pos = _len;
            }
            while (await FillAsync(cancellationToken).ConfigureAwait(false));
            return all.ToString();
        }

        public override async Task<int> ReadAsync(char[] buffer, int index, int count)
        {
            IoErrors.CheckRange(buffer, index, count);
            return await ReadAsync(new Memory<char>(buffer, index, count)).ConfigureAwait(false);
        }

        public override async ValueTask<int> ReadAsync(Memory<char> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureOpen();
            int total = 0;
            while (total < buffer.Length)
            {
                if (_pos >= _len && !await FillAsync(cancellationToken).ConfigureAwait(false)) break;
                int n = Math.Min(_len - _pos, buffer.Length - total);
                new ReadOnlySpan<char>(_chars, _pos, n).CopyTo(buffer.Span.Slice(total));
                _pos += n;
                total += n;
                if (_short) break;
            }
            return total;
        }

        public override void Close() => Dispose(true);

        protected override void Dispose(bool disposing)
        {
            if (_closed) return;
            _closed = true;
            if (disposing && !_leaveOpen) _stream.Close();
            _pos = _len = 0;
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// Writes text to a stream, encoded when the buffer is full and on
    /// <see cref="Flush"/> (and on every write when <see cref="AutoFlush"/> is
    /// set). Text that starts a stream begins with the encoding's mark, which
    /// the default UTF-8 has none of.
    /// </summary>
    public class StreamWriter : TextWriter
    {
        public static readonly new StreamWriter Null = new StreamWriter(Stream.Null, new UTF8Encoding(false, true), 128, true);

        private readonly Stream _stream;
        private readonly Encoding _encoding;
        private readonly Encoder _encoder;
        private readonly bool _leaveOpen;
        private readonly char[] _chars;
        private int _pos;
        private bool _marked;
        private bool _autoFlush;
        private bool _closed;

        public StreamWriter(string path) : this(path, false, null, 4096) { }
        public StreamWriter(string path, bool append) : this(path, append, null, 4096) { }
        public StreamWriter(string path, bool append, Encoding encoding) : this(path, append, encoding, 4096) { }
        public StreamWriter(string path, bool append, Encoding encoding, int bufferSize) : this(StreamReader.Opened(path, append ? FileMode.Append : FileMode.Create, FileAccess.Write), encoding, bufferSize, false) { }
        public StreamWriter(string path, FileStreamOptions options) : this(path, null, options) { }
        public StreamWriter(string path, Encoding encoding, FileStreamOptions options) : this(StreamReader.Opened(path, options, FileAccess.Write), encoding, 4096, false) { }

        public StreamWriter(Stream stream) : this(stream, null, -1, false) { }
        public StreamWriter(Stream stream, Encoding encoding) : this(stream, encoding, -1, false) { }
        public StreamWriter(Stream stream, Encoding encoding, int bufferSize) : this(stream, encoding, bufferSize, false) { }

        public StreamWriter(Stream stream, Encoding encoding = null, int bufferSize = -1, bool leaveOpen = false)
        {
            if (stream == null) throw new ArgumentNullException("stream");
            if (!stream.CanWrite) throw new ArgumentException("Stream was not writable.");
            if (bufferSize == -1) bufferSize = 1024;
            else if (bufferSize <= 0) throw new ArgumentOutOfRangeException("bufferSize", "Positive number required.");
            _stream = stream;
            _encoding = encoding ?? new UTF8Encoding(false, true);
            _encoder = (Encoder)(object)_encoding.GetEncoder();
            _chars = new char[Math.Max(bufferSize, 128)];
            _leaveOpen = leaveOpen;
            // Only what starts a stream is marked.
            _marked = stream.CanSeek && stream.Position > 0;
        }

        public virtual bool AutoFlush
        {
            get => _autoFlush;
            set
            {
                EnsureOpen();
                _autoFlush = value;
                if (value) Out(true, false);
            }
        }

        public virtual Stream BaseStream => _stream;

        public override Encoding Encoding => _encoding;

        private void EnsureOpen()
        {
            if (_closed) throw new ObjectDisposedException(null, "Cannot write to a closed TextWriter.");
        }

        /// <summary>What is waiting, as bytes, after the mark if that is still to come.</summary>
        private byte[] Encoded(bool last)
        {
            byte[] mark = _marked ? new byte[0] : _encoding.GetPreamble();
            _marked = true;
            byte[] bytes = new byte[mark.Length + _encoder.GetByteCount(_chars, 0, _pos, last)];
            Array.Copy(mark, 0, bytes, 0, mark.Length);
            _encoder.GetBytes(_chars, 0, _pos, bytes, mark.Length, last);
            _pos = 0;
            return bytes;
        }

        private void Out(bool stream, bool last)
        {
            if (_pos > 0 || stream || last)
            {
                byte[] bytes = Encoded(last);
                if (bytes.Length > 0) _stream.Write(bytes, 0, bytes.Length);
            }
            if (stream) _stream.Flush();
        }

        private async Task OutAsync(bool stream, bool last, CancellationToken cancellationToken)
        {
            if (_pos > 0 || stream || last)
            {
                byte[] bytes = Encoded(last);
                if (bytes.Length > 0) await _stream.WriteAsync(new ReadOnlyMemory<byte>(bytes), cancellationToken).ConfigureAwait(false);
            }
            if (stream) await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        public override void Write(char value)
        {
            EnsureOpen();
            if (_pos == _chars.Length) Out(false, false);
            _chars[_pos++] = value;
            if (_autoFlush) Out(true, false);
        }

        public override void Write(char[] buffer)
        {
            if (buffer != null) Write(buffer, 0, buffer.Length);
        }

        public override void Write(char[] buffer, int index, int count)
        {
            IoErrors.CheckRange(buffer, index, count);
            EnsureOpen();
            Put(buffer, index, count);
            if (_autoFlush) Out(true, false);
        }

        private void Put(char[] buffer, int index, int count)
        {
            while (count > 0)
            {
                if (_pos == _chars.Length) Out(false, false);
                int n = Math.Min(_chars.Length - _pos, count);
                Array.Copy(buffer, index, _chars, _pos, n);
                _pos += n;
                index += n;
                count -= n;
            }
        }

        private void Put(string text)
        {
            int at = 0, count = text.Length;
            while (count > 0)
            {
                if (_pos == _chars.Length) Out(false, false);
                int n = Math.Min(_chars.Length - _pos, count);
                text.CopyTo(at, _chars, _pos, n);
                _pos += n;
                at += n;
                count -= n;
            }
        }

        public override void Write(ReadOnlySpan<char> buffer)
        {
            if (GetType() != typeof(StreamWriter)) { base.Write(buffer); return; }
            Put(buffer);
            if (_autoFlush) Out(true, false);
        }

        private void Put(ReadOnlySpan<char> text)
        {
            EnsureOpen();
            while (text.Length > 0)
            {
                if (_pos == _chars.Length) Out(false, false);
                int n = Math.Min(_chars.Length - _pos, text.Length);
                text.Slice(0, n).CopyTo(new Span<char>(_chars, _pos, n));
                _pos += n;
                text = text.Slice(n);
            }
        }

        public override void Write(string value)
        {
            EnsureOpen();
            if (value != null) Put(value);
            if (_autoFlush) Out(true, false);
        }

        public override void WriteLine(string value)
        {
            EnsureOpen();
            if (value != null) Put(value);
            Put(CoreNewLine, 0, CoreNewLine.Length);
            if (_autoFlush) Out(true, false);
        }

        public override void Flush()
        {
            EnsureOpen();
            Out(true, true);
        }

        public override Task FlushAsync() => FlushAsync(CancellationToken.None);

        public override async Task FlushAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureOpen();
            await OutAsync(true, true, cancellationToken).ConfigureAwait(false);
        }

        private async Task PutAsync(ReadOnlyMemory<char> text, bool line, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureOpen();
            for (int part = 0; part < (line ? 2 : 1); part++)
            {
                if (part == 1) text = new ReadOnlyMemory<char>(CoreNewLine);
                while (text.Length > 0)
                {
                    if (_pos == _chars.Length) await OutAsync(false, false, cancellationToken).ConfigureAwait(false);
                    int n = Math.Min(_chars.Length - _pos, text.Length);
                    text.Span.Slice(0, n).CopyTo(new Span<char>(_chars, _pos, n));
                    _pos += n;
                    text = text.Slice(n);
                }
            }
            if (_autoFlush) await OutAsync(true, false, cancellationToken).ConfigureAwait(false);
        }

        public override Task WriteAsync(char value) => PutAsync(new ReadOnlyMemory<char>(new[] { value }), false, CancellationToken.None);
        public override Task WriteAsync(string value) => PutAsync(value.AsMemory(), false, CancellationToken.None);
        public override Task WriteAsync(char[] buffer, int index, int count) { IoErrors.CheckRange(buffer, index, count); return PutAsync(new ReadOnlyMemory<char>(buffer, index, count), false, CancellationToken.None); }
        public override Task WriteAsync(ReadOnlyMemory<char> buffer, CancellationToken cancellationToken = default) => PutAsync(buffer, false, cancellationToken);
        public override Task WriteLineAsync() => PutAsync(default, true, CancellationToken.None);
        public override Task WriteLineAsync(char value) => PutAsync(new ReadOnlyMemory<char>(new[] { value }), true, CancellationToken.None);
        public override Task WriteLineAsync(string value) => PutAsync(value.AsMemory(), true, CancellationToken.None);
        public override Task WriteLineAsync(char[] buffer, int index, int count) { IoErrors.CheckRange(buffer, index, count); return PutAsync(new ReadOnlyMemory<char>(buffer, index, count), true, CancellationToken.None); }
        public override Task WriteLineAsync(ReadOnlyMemory<char> buffer, CancellationToken cancellationToken = default) => PutAsync(buffer, true, cancellationToken);

        public override void Close() { Dispose(true); GC.SuppressFinalize(this); }

        protected override void Dispose(bool disposing)
        {
            if (_closed) return;
            try
            {
                if (disposing) Out(true, true);
            }
            finally
            {
                _closed = true;
                if (disposing && !_leaveOpen) _stream.Close();
                base.Dispose(disposing);
            }
        }

        public override async ValueTask DisposeAsync()
        {
            if (GetType() != typeof(StreamWriter)) { await base.DisposeAsync().ConfigureAwait(false); return; }
            if (_closed) return;
            try
            {
                await OutAsync(true, true, CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                _closed = true;
                if (!_leaveOpen) await _stream.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
