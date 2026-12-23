// Console.Out and Console.Error as writers, and Console.SetOut.

using System.Runtime.CompilerServices;
using System.Text;

namespace System.IO
{
    /// <summary>The natives of System.Console forward here.</summary>
    public static class ConsoleWriters
    {
        [MethodImpl(MethodImplOptions.InternalCall)]
        static extern void Raw(string text, bool error);

        sealed class HostWriter : TextWriter
        {
            readonly bool _error;
            internal HostWriter(bool error) { _error = error; }
            public override Encoding Encoding => Encoding.UTF8;
            public override void Write(char value) => Raw(value.ToString(), _error);
            public override void Write(string value) { if (value != null) Raw(value, _error); }
            public override void Write(char[] buffer, int index, int count) => Raw(new string(buffer, index, count), _error);
            public override void WriteLine(string value) => Raw(value + "\n", _error);
        }

        static readonly TextWriter s_host = new HostWriter(false);
        static TextWriter s_out = s_host, s_error = new HostWriter(true);

        public static TextWriter Out() => s_out;
        public static TextWriter Error() => s_error;
        public static void SetOut(TextWriter writer) => s_out = writer ?? throw new ArgumentNullException("newOut");
        public static void SetError(TextWriter writer) => s_error = writer ?? throw new ArgumentNullException("newError");

        /// <summary>Whether the program's own writer took the text.</summary>
        public static bool Redirect(string text)
        {
            if (s_out == s_host) return false;
            s_out.Write(text);
            return true;
        }
    }
}
