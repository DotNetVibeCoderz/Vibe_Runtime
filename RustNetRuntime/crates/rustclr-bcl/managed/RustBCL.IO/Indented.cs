using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace System.CodeDom.Compiler
{
    /// <summary>Writes to another writer, each line behind as many tab strings
    /// as <see cref="Indent"/> says. Source generators write with it.</summary>
    public class IndentedTextWriter : TextWriter
    {
        public const string DefaultTabString = "    ";

        private readonly TextWriter _writer;
        private readonly string _tab;
        private int _indent;
        private bool _pending;

        public IndentedTextWriter(TextWriter writer) : this(writer, DefaultTabString) { }

        public IndentedTextWriter(TextWriter writer, string tabString) : base(CultureInfo.InvariantCulture)
        {
            ArgumentNullException.ThrowIfNull(writer);
            _writer = writer;
            _tab = tabString;
        }

        public override Encoding Encoding => _writer.Encoding;
        public override string NewLine { get => _writer.NewLine; set => _writer.NewLine = value; }
        public int Indent { get => _indent; set => _indent = Math.Max(value, 0); }
        public TextWriter InnerWriter => _writer;

        public override void Close() => _writer.Close();
        public override ValueTask DisposeAsync() => _writer.DisposeAsync();
        public override void Flush() => _writer.Flush();
        public override Task FlushAsync() => _writer.FlushAsync();
        public override Task FlushAsync(CancellationToken cancellationToken) => _writer.FlushAsync(cancellationToken);

        protected virtual void OutputTabs()
        {
            if (!_pending) return;
            for (int i = 0; i < _indent; i++) _writer.Write(_tab);
            _pending = false;
        }

        protected virtual async Task OutputTabsAsync()
        {
            if (!_pending) return;
            for (int i = 0; i < _indent; i++) await _writer.WriteAsync(_tab).ConfigureAwait(false);
            _pending = false;
        }

        public override void Write(string s) { OutputTabs(); _writer.Write(s); }
        public override void Write(bool value) { OutputTabs(); _writer.Write(value); }
        public override void Write(char value) { OutputTabs(); _writer.Write(value); }
        public override void Write(char[] buffer) { OutputTabs(); _writer.Write(buffer); }
        public override void Write(char[] buffer, int index, int count) { OutputTabs(); _writer.Write(buffer, index, count); }
        public override void Write(ReadOnlySpan<char> buffer) { OutputTabs(); _writer.Write(buffer); }
        public override void Write(double value) { OutputTabs(); _writer.Write(value); }
        public override void Write(float value) { OutputTabs(); _writer.Write(value); }
        public override void Write(int value) { OutputTabs(); _writer.Write(value); }
        public override void Write(long value) { OutputTabs(); _writer.Write(value); }
        public override void Write(object value) { OutputTabs(); _writer.Write(value); }
        public override void Write(string format, object arg0) { OutputTabs(); _writer.Write(format, arg0); }
        public override void Write(string format, object arg0, object arg1) { OutputTabs(); _writer.Write(format, arg0, arg1); }
        public override void Write(string format, params object[] arg) { OutputTabs(); _writer.Write(format, arg); }

        public override async Task WriteAsync(char value) { await OutputTabsAsync().ConfigureAwait(false); await _writer.WriteAsync(value).ConfigureAwait(false); }
        public override async Task WriteAsync(char[] buffer, int index, int count) { await OutputTabsAsync().ConfigureAwait(false); await _writer.WriteAsync(buffer, index, count).ConfigureAwait(false); }
        public override async Task WriteAsync(string value) { await OutputTabsAsync().ConfigureAwait(false); await _writer.WriteAsync(value).ConfigureAwait(false); }

        public void WriteLineNoTabs(string s) => _writer.WriteLine(s);
        public Task WriteLineNoTabsAsync(string s) => _writer.WriteLineAsync(s);

        public override void WriteLine() { OutputTabs(); _writer.WriteLine(); _pending = true; }
        public override void WriteLine(string s) { OutputTabs(); _writer.WriteLine(s); _pending = true; }
        public override void WriteLine(bool value) { OutputTabs(); _writer.WriteLine(value); _pending = true; }
        public override void WriteLine(char value) { OutputTabs(); _writer.WriteLine(value); _pending = true; }
        public override void WriteLine(char[] buffer) { OutputTabs(); _writer.WriteLine(buffer); _pending = true; }
        public override void WriteLine(char[] buffer, int index, int count) { OutputTabs(); _writer.WriteLine(buffer, index, count); _pending = true; }
        public override void WriteLine(double value) { OutputTabs(); _writer.WriteLine(value); _pending = true; }
        public override void WriteLine(float value) { OutputTabs(); _writer.WriteLine(value); _pending = true; }
        public override void WriteLine(int value) { OutputTabs(); _writer.WriteLine(value); _pending = true; }
        public override void WriteLine(long value) { OutputTabs(); _writer.WriteLine(value); _pending = true; }
        public override void WriteLine(uint value) { OutputTabs(); _writer.WriteLine(value); _pending = true; }
        public override void WriteLine(object value) { OutputTabs(); _writer.WriteLine(value); _pending = true; }
        public override void WriteLine(string format, object arg0) { OutputTabs(); _writer.WriteLine(format, arg0); _pending = true; }
        public override void WriteLine(string format, object arg0, object arg1) { OutputTabs(); _writer.WriteLine(format, arg0, arg1); _pending = true; }
        public override void WriteLine(string format, params object[] arg) { OutputTabs(); _writer.WriteLine(format, arg); _pending = true; }

        public override async Task WriteLineAsync() { await OutputTabsAsync().ConfigureAwait(false); await _writer.WriteLineAsync().ConfigureAwait(false); _pending = true; }
        public override async Task WriteLineAsync(char value) { await OutputTabsAsync().ConfigureAwait(false); await _writer.WriteLineAsync(value).ConfigureAwait(false); _pending = true; }
        public override async Task WriteLineAsync(string value) { await OutputTabsAsync().ConfigureAwait(false); await _writer.WriteLineAsync(value).ConfigureAwait(false); _pending = true; }
    }
}
