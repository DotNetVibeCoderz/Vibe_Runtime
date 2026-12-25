// System.Console: the terminal's size and cursor, its colours, the keys typed
// on it, and Ctrl+C.
//
// The host's half is crates/rustclr-core/src/terminal.rs. Text travels as a
// terminal speaks it: colours and cursor moves are escape sequences written
// with the text, an arrow key is read as ESC [ A.

using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace RustBCL.Members;

/// <summary>The questions of <c>TerminalOp</c>. -1 = there is no terminal, or it cannot say.</summary>
static class Terminal
{
    [MethodImpl(MethodImplOptions.InternalCall)] static extern long Ask(int what, int value);
    [MethodImpl(MethodImplOptions.InternalCall)] static extern int Take(byte[] into, int millis);
    /// <summary>Straight to the terminal, whatever Console.SetOut said.</summary>
    [MethodImpl(MethodImplOptions.InternalCall)] public static extern void Put(string sequence);
    /// <summary>A line of the program's input; null at its end.</summary>
    [MethodImpl(MethodImplOptions.InternalCall)] public static extern string Line();

    static long s_streams = -2;

    static long Streams()
    {
        if (s_streams == -2) s_streams = Math.Max(0, Ask(0, 0));
        return s_streams;
    }

    public static bool In => (Streams() & 1) != 0;
    public static bool Out => (Streams() & 2) != 0;
    public static bool Error => (Streams() & 4) != 0;

    public static bool Size(out int columns, out int rows)
    {
        long size = Out ? Ask(1, 0) : -1;
        (columns, rows) = size < 0 ? (0, 0) : ((int)(size & 0xFFFF), (int)(size >> 16) & 0xFFFF);
        return columns > 0 && rows > 0;
    }

    // ---- keys -------------------------------------------------------------------

    public static readonly object Gate = new object();
    static readonly Decoder s_text = Encoding.UTF8.GetDecoder();
    /// <summary>Typed and not read yet: s_typed[s_at..].</summary>
    static string s_typed = "";
    static int s_at;
    static int s_input = -1;
    static bool s_control;

    static bool Left => s_at < s_typed.Length;

    /// <summary>0 = lines, 1 = keys, 2 = keys and Ctrl+C too.</summary>
    static void Input(int how)
    {
        if (s_input == how) return;
        s_input = how;
        Ask(3, how);
    }

    public static bool ControlC
    {
        get => s_control;
        set { lock (Gate) { s_control = value; Input(value ? 2 : 1); } }
    }

    /// <summary>Waits for something typed. False when nothing came in time, or ever will.</summary>
    static bool More(int millis, out bool end)
    {
        var bytes = new byte[256];
        int n = Take(bytes, millis);
        end = n < 0;
        if (n <= 0) return false;
        var chars = new char[n + 1];
        s_typed = s_typed.Substring(s_at) + new string(chars, 0, s_text.GetChars(bytes, 0, n, chars, 0));
        s_at = 0;
        return true;
    }

    public static bool KeyWaits()
    {
        lock (Gate)
        {
            Input(s_control ? 2 : 1);
            return Left || (More(0, out _) && Left);
        }
    }

    public static ConsoleKeyInfo Key()
    {
        lock (Gate)
        {
            Input(s_control ? 2 : 1);
            while (!Left)
                if (!More(-1, out bool end) && end) throw new InvalidOperationException("Cannot read keys when either application does not have a console or when console input has been redirected. Try Console.Read.");
            // A sequence comes in one piece; Escape alone is the key.
            if (s_typed[s_at] == '\u001b' && s_at + 1 == s_typed.Length) More(25, out _);
            return KeySequences.Next(s_typed, ref s_at);
        }
    }

    /// <summary>Bytes for a program that reads the keys itself.</summary>
    public static int Bytes(byte[] into, int offset, int count)
    {
        lock (Gate)
        {
            if (s_input <= 0) return -1;
            while (!Left) if (!More(-1, out bool end) && end) return 0;
            int take = 0, size = 0;
            while (s_at + take < s_typed.Length)
            {
                int step = char.IsHighSurrogate(s_typed[s_at + take]) && s_at + take + 1 < s_typed.Length ? 2 : 1;
                int more = Encoding.UTF8.GetByteCount(s_typed.Substring(s_at + take, step));
                if (size + more > count) break;
                (take, size) = (take + step, size + more);
            }
            var bytes = Encoding.UTF8.GetBytes(s_typed.Substring(s_at, take));
            s_at += take;
            Array.Copy(bytes, 0, into, offset, bytes.Length);
            return bytes.Length;
        }
    }

    public static string ReadLine()
    {
        lock (Gate)
        {
            if (In) Input(0);
            if (!Left) return Line();
            // Typed ahead, while keys were read one by one.
            int end = s_typed.IndexOfAny(['\r', '\n'], s_at);
            string line = end < 0 ? s_typed.Substring(s_at) + Line() : s_typed.Substring(s_at, end - s_at);
            s_at = end < 0 ? s_typed.Length : end + 1;
            return line;
        }
    }

    /// <summary>Asks where the cursor is, and keeps what is typed meanwhile.</summary>
    public static bool Cursor(out int left, out int top)
    {
        (left, top) = (0, 0);
        if (!Out) return false;
        long at = Ask(2, 0);
        if (at >= 0)
        {
            (left, top) = ((int)(at & 0xFFFF), (int)(at >> 16) & 0xFFFF);
            return true;
        }
        if (!In) return false;
        lock (Gate)
        {
            int before = s_input;
            Input(s_control ? 2 : 1);
            Put("\u001b[6n");
            bool found = false;
            for (int tries = 0; tries < 20 && !found; tries++)
            {
                if (!More(100, out bool end) && end) break;
                found = Report(ref left, ref top);
            }
            if (before == 0) Input(0);
            return found;
        }
    }

    /// <summary>Takes ESC [ row ; column R out of what was typed.</summary>
    static bool Report(ref int left, ref int top)
    {
        for (int i = s_at; i + 5 < s_typed.Length + 1; i++)
        {
            if (s_typed[i] != '\u001b' || i + 1 >= s_typed.Length || s_typed[i + 1] != '[') continue;
            int at = i + 2, row = 0, column = 0;
            while (at < s_typed.Length && char.IsAsciiDigit(s_typed[at])) row = row * 10 + s_typed[at++] - '0';
            if (at >= s_typed.Length || s_typed[at] != ';') continue;
            at++;
            while (at < s_typed.Length && char.IsAsciiDigit(s_typed[at])) column = column * 10 + s_typed[at++] - '0';
            if (at >= s_typed.Length || s_typed[at] != 'R' || row == 0 || column == 0) continue;
            s_typed = s_typed.Substring(s_at, i - s_at) + s_typed.Substring(at + 1);
            s_at = 0;
            (left, top) = (column - 1, row - 1);
            return true;
        }
        return false;
    }
}

/// <summary>What a terminal sends for a key, as a ConsoleKeyInfo.</summary>
static class KeySequences
{
    public static ConsoleKeyInfo Next(string typed, ref int at)
    {
        int length = typed.Length - at;
        if (typed[at] == '\u001b' && length > 2)
        {
            // ESC before a sequence: Alt.
            if (length > 3 && typed[at + 1] == '\u001b')
            {
                int inner = at + 1;
                if (Sequence(typed, ref inner, out var key))
                {
                    at = inner;
                    return new ConsoleKeyInfo(key.KeyChar, key.Key, (key.Modifiers & ConsoleModifiers.Shift) != 0, true, (key.Modifiers & ConsoleModifiers.Control) != 0);
                }
            }
            else if (Sequence(typed, ref at, out var key)) return key;
        }
        if (length == 2 && typed[at] == '\u001b' && typed[at + 1] != '\u001b')
        {
            at += 2;
            return Single(typed[at - 1], true);
        }
        return Single(typed[at++], false);
    }

    /// <summary>ESC [ or ESC O, numbers, and a letter or ~.</summary>
    static bool Sequence(string typed, ref int from, out ConsoleKeyInfo info)
    {
        info = default;
        int at = from + 1;
        if (at >= typed.Length || typed[at] is not ('[' or 'O')) return false;
        bool application = typed[at++] == 'O';
        int first = 0, second = 0, count = 0;
        while (at < typed.Length && (char.IsAsciiDigit(typed[at]) || typed[at] == ';'))
        {
            if (typed[at] == ';') { count++; at++; continue; }
            ref int number = ref (count == 0 ? ref first : ref second);
            number = number * 10 + typed[at++] - '0';
        }
        if (at >= typed.Length || count > 1) return false;
        char last = typed[at++];
        char symbol = '\0';
        ConsoleKey key = last switch
        {
            'A' => ConsoleKey.UpArrow,
            'B' => ConsoleKey.DownArrow,
            'C' => ConsoleKey.RightArrow,
            'D' => ConsoleKey.LeftArrow,
            'E' => ConsoleKey.NoName,
            'F' => ConsoleKey.End,
            'H' => ConsoleKey.Home,
            'P' => ConsoleKey.F1,
            'Q' => ConsoleKey.F2,
            'R' => ConsoleKey.F3,
            'S' => ConsoleKey.F4,
            'Z' when !application => ConsoleKey.Tab,
            'M' when application => ConsoleKey.Enter,
            '~' when !application => first switch
            {
                1 or 7 => ConsoleKey.Home,
                2 => ConsoleKey.Insert,
                3 => ConsoleKey.Delete,
                4 or 8 => ConsoleKey.End,
                5 => ConsoleKey.PageUp,
                6 => ConsoleKey.PageDown,
                >= 11 and <= 15 => ConsoleKey.F1 + (first - 11),
                >= 17 and <= 21 => ConsoleKey.F6 + (first - 17),
                23 or 24 => ConsoleKey.F11 + (first - 23),
                25 or 26 => ConsoleKey.F13 + (first - 25),
                28 or 29 => ConsoleKey.F15 + (first - 28),
                >= 31 and <= 34 => ConsoleKey.F17 + (first - 31),
                _ => default,
            },
            _ => default,
        };
        if (key == default) return false;
        int modifiers = second > 1 ? second - 1 : 0;
        if (last == 'Z') { modifiers |= 1; symbol = '\t'; }
        if (last == 'M') symbol = '\r';
        from = at;
        info = new ConsoleKeyInfo(symbol, key, (modifiers & 1) != 0, (modifiers & 2) != 0, (modifiers & 4) != 0);
        return true;
    }

    static ConsoleKeyInfo Single(char c, bool alt)
    {
        bool shift = false, control = c is '\b' or '\n';
        char symbol = c;
        ConsoleKey key = default;
        switch (c)
        {
            case '\b': case '\u007f': key = ConsoleKey.Backspace; break;
            case '\t': key = ConsoleKey.Tab; break;
            case '\r': case '\n': key = ConsoleKey.Enter; break;
            case '\u001b': key = ConsoleKey.Escape; break;
            case ' ': key = ConsoleKey.Spacebar; break;
            case '*': key = ConsoleKey.Multiply; break;
            case '/': key = ConsoleKey.Divide; break;
            case '-': key = ConsoleKey.Subtract; break;
            case '+': key = ConsoleKey.Add; break;
            case ',': key = ConsoleKey.OemComma; break;
            case '.': key = ConsoleKey.OemPeriod; break;
            case >= 'a' and <= 'z': key = ConsoleKey.A + (c - 'a'); break;
            case >= 'A' and <= 'Z': key = ConsoleKey.A + (c - 'A'); shift = true; break;
            case >= '0' and <= '9': key = ConsoleKey.D0 + (c - '0'); break;
            case >= '\u0001' and <= '\u001a':
                key = ConsoleKey.A + (c - 1);
                control = true;
                if (alt) symbol = '\0';
                break;
            case '\0': key = ConsoleKey.D2; control = true; break;
            case >= '\u001c' and <= '\u001f': key = ConsoleKey.D4 + (c - '\u001c'); control = true; symbol = '\0'; break;
        }
        return new ConsoleKeyInfo(symbol, key, shift, alt && key != default, control);
    }
}

static class System_Console
{
    const int Unknown = -1;

    static InvalidOperationException NoKeys() => new InvalidOperationException("Cannot read keys when either application does not have a console or when console input has been redirected. Try Console.Read.");

    // ---- size and cursor --------------------------------------------------------

    static void Size(out int columns, out int rows)
    {
        if (Terminal.Size(out columns, out rows)) return;
        // Windows refuses to guess; elsewhere it is the classic screen.
        if (Known.System() == 0) throw new IOException("The handle is invalid.");
        (columns, rows) = (80, 24);
    }

    static int Columns() { Size(out int columns, out _); return columns; }
    static int Rows() { Size(out _, out int rows); return rows; }

    public static int get_WindowWidth() => Columns();
    public static int get_WindowHeight() => Rows();
    public static int get_BufferWidth() => Columns();
    public static int get_BufferHeight() => Rows();
    public static int get_LargestWindowWidth() => Columns();
    public static int get_LargestWindowHeight() => Rows();
    public static int get_WindowLeft() => 0;
    public static int get_WindowTop() => 0;
    public static void set_WindowLeft(int value) { }
    public static void set_WindowTop(int value) { }
    public static void set_WindowWidth(int value) { }
    public static void set_WindowHeight(int value) { }
    public static void set_BufferWidth(int value) { }
    public static void set_BufferHeight(int value) { }
    public static void SetBufferSize(int width, int height) { }
    public static void SetWindowPosition(int left, int top) { }
    public static void SetWindowSize(int width, int height) { }

    public static (int Left, int Top) GetCursorPosition()
    {
        Terminal.Cursor(out int left, out int top);
        return (left, top);
    }

    public static int get_CursorLeft() => GetCursorPosition().Left;
    public static int get_CursorTop() => GetCursorPosition().Top;
    public static void set_CursorLeft(int value) => SetCursorPosition(value, get_CursorTop());
    public static void set_CursorTop(int value) => SetCursorPosition(get_CursorLeft(), value);

    public static void SetCursorPosition(int left, int top)
    {
        if (left < 0 || left >= short.MaxValue) throw new ArgumentOutOfRangeException("left", left, "The value must be greater than or equal to zero and less than the console's buffer size in that dimension.");
        if (top < 0 || top >= short.MaxValue) throw new ArgumentOutOfRangeException("top", top, "The value must be greater than or equal to zero and less than the console's buffer size in that dimension.");
        Control("\u001b[" + (top + 1) + ";" + (left + 1) + "H");
    }

    static bool s_visible = true;
    public static bool get_CursorVisible() => s_visible;
    public static void set_CursorVisible(bool value) { s_visible = value; Control(value ? "\u001b[?25h" : "\u001b[?25l"); }
    public static int get_CursorSize() => 100;
    public static void set_CursorSize(int value) { }

    // ---- what the terminal does -------------------------------------------------

    /// <summary>An escape sequence, for a terminal only.</summary>
    static void Control(string sequence) { if (Terminal.Out) Terminal.Put(sequence); }

    public static void Clear() => Control("\u001b[H\u001b[2J\u001b[3J");
    public static void Beep() => Control("\a");
    public static void Beep(int frequency, int duration) => Control("\a");

    static string s_title = "";
    public static string get_Title() => s_title;
    public static void set_Title(string value)
    {
        Wrong.Null(value, "value");
        s_title = value;
        Control("\u001b]0;" + value + "\a");
    }

    // ---- colours ----------------------------------------------------------------

    static int s_front = Unknown, s_back = Unknown;

    /// <summary>Windows says grey on black before a colour is set, a Unix that it does not know.</summary>
    static ConsoleColor Colour(int set, ConsoleColor windows) => set != Unknown ? (ConsoleColor)set : Known.System() == 0 ? windows : (ConsoleColor)Unknown;

    public static ConsoleColor get_ForegroundColor() => Colour(s_front, ConsoleColor.Gray);
    public static ConsoleColor get_BackgroundColor() => Colour(s_back, ConsoleColor.Black);
    public static void set_ForegroundColor(ConsoleColor value) => Paint(ref s_front, (int)value, 30);
    public static void set_BackgroundColor(ConsoleColor value) => Paint(ref s_back, (int)value, 40);

    static void Paint(ref int kept, int colour, int code)
    {
        if (colour < Unknown || colour > 15) throw new ArgumentException("The ConsoleColor enum value was not defined on that enum. Please use a defined color from the enum.", "value");
        kept = colour;
        // .NET counts blue 1, green 2, red 4; a terminal red 1, green 2, blue 4.
        int hue = (colour & 2) | (colour & 1) << 2 | (colour & 4) >> 2;
        Control("\u001b[" + (colour == Unknown ? code + 9 : colour > 7 ? code + 60 + hue : code + hue) + "m");
    }

    public static void ResetColor()
    {
        s_front = s_back = Unknown;
        Control("\u001b[0m");
    }

    // ---- input ------------------------------------------------------------------

    public static bool get_IsInputRedirected() => !Terminal.In;
    public static bool get_IsOutputRedirected() => !Terminal.Out;
    public static bool get_IsErrorRedirected() => !Terminal.Error;
    public static bool get_NumberLock() => false;
    public static bool get_CapsLock() => false;

    public static bool get_KeyAvailable() => Terminal.In ? Terminal.KeyWaits() : throw new InvalidOperationException("Cannot see if a key has been pressed when either application does not have a console or when console input has been redirected from a file. Try Console.In.Peek.");

    public static ConsoleKeyInfo ReadKey() => ReadKey(false);

    public static ConsoleKeyInfo ReadKey(bool intercept)
    {
        if (!Terminal.In) throw NoKeys();
        var key = Terminal.Key();
        if (!intercept) Console.Out.Write(key.Key == ConsoleKey.Enter ? "\n" : key.KeyChar == '\0' || char.IsControl(key.KeyChar) && key.KeyChar is not ('\t' or '\b') ? "" : key.KeyChar.ToString());
        return key;
    }

    public static bool get_TreatControlCAsInput() => Terminal.ControlC;
    public static void set_TreatControlCAsInput(bool value) { if (Terminal.In) Terminal.ControlC = value; }

    static Encoding s_inEncoding, s_outEncoding;
    public static Encoding get_InputEncoding() => s_inEncoding ??= new UTF8Encoding(false);
    public static Encoding get_OutputEncoding() => s_outEncoding ??= new UTF8Encoding(false);
    // Text reaches the host as text: which bytes it would be is only told.
    public static void set_InputEncoding(Encoding value) { Wrong.Null(value, "value"); s_inEncoding = value; }
    public static void set_OutputEncoding(Encoding value) { Wrong.Null(value, "value"); s_outEncoding = value; }

    sealed class Lines : TextReader
    {
        string _line;
        int _at;

        bool Fill()
        {
            if (_line != null && _at < _line.Length) return true;
            _line = Terminal.ReadLine();
            _at = 0;
            if (_line == null) return false;
            _line += "\n";
            return true;
        }

        public override int Peek() => _line != null && _at < _line.Length ? _line[_at] : Terminal.In ? -1 : Fill() ? _line[_at] : -1;
        public override int Read() => Fill() ? _line[_at++] : -1;
        public override int Read(char[] buffer, int index, int count)
        {
            if (count == 0 || !Fill()) return 0;
            int n = Math.Min(count, _line.Length - _at);
            _line.CopyTo(_at, buffer, index, n);
            _at += n;
            return n;
        }
        public override string ReadLine()
        {
            if (_line == null || _at >= _line.Length) return Terminal.ReadLine();
            string rest = _line.Substring(_at, _line.Length - _at - 1);
            _at = _line.Length;
            return rest;
        }
        public override string ReadToEnd()
        {
            var all = new StringBuilder();
            while (Fill()) { all.Append(_line, _at, _line.Length - _at); _at = _line.Length; }
            return all.ToString();
        }
    }

    static TextReader s_in;
    public static TextReader get_In() => s_in ??= new Lines();
    public static void SetIn(TextReader newIn) { Wrong.Null(newIn, "newIn"); s_in = newIn; }
    public static string ReadLine() => get_In().ReadLine();
    public static int Read() => get_In().Read();

    // ---- Ctrl+C -----------------------------------------------------------------

    static ConsoleCancelEventHandler s_cancel;
    static PosixSignalRegistration s_interrupt, s_quit;

    public static void add_CancelKeyPress(ConsoleCancelEventHandler value)
    {
        s_cancel += value;
        if (s_interrupt != null || s_cancel == null) return;
        s_interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Cancelled);
        s_quit = PosixSignalRegistration.Create(PosixSignal.SIGQUIT, Cancelled);
    }

    public static void remove_CancelKeyPress(ConsoleCancelEventHandler value)
    {
        s_cancel -= value;
        if (s_interrupt == null || s_cancel != null) return;
        s_interrupt.Dispose();
        s_quit.Dispose();
        s_interrupt = s_quit = null;
    }

    static void Cancelled(PosixSignalContext context)
    {
        object[] key = [context.Signal == PosixSignal.SIGINT ? ConsoleSpecialKey.ControlC : ConsoleSpecialKey.ControlBreak];
        var said = (ConsoleCancelEventArgs)Activator.CreateInstance(typeof(ConsoleCancelEventArgs), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, key, null);
        s_cancel?.Invoke(null, said);
        context.Cancel = said.Cancel;
    }

    // ---- bytes and the rest of Write --------------------------------------------

    /// <summary>Bytes to and from a console that takes text.</summary>
    sealed class Raw(bool read, bool error) : Stream
    {
        readonly Decoder _text = Encoding.UTF8.GetDecoder();
        byte[] _left = [];
        int _at;

        public override bool CanRead => read;
        public override bool CanWrite => !read;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException("Stream does not support seeking.");
        public override long Position { get => throw new NotSupportedException("Stream does not support seeking."); set => throw new NotSupportedException("Stream does not support seeking."); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("Stream does not support seeking.");
        public override void SetLength(long value) => throw new NotSupportedException("Stream does not support seeking.");
        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (!read) throw new NotSupportedException("Stream does not support reading.");
            if (_at == _left.Length)
            {
                // Keys, for a program that takes them one by one.
                if (Terminal.In && Terminal.Bytes(buffer, offset, count) is >= 0 and var keys) return keys;
                string line = Console.In.ReadLine();
                if (line == null) return 0;
                (_left, _at) = (Encoding.UTF8.GetBytes(line + "\n"), 0);
            }
            int n = Math.Min(count, _left.Length - _at);
            Array.Copy(_left, _at, buffer, offset, n);
            _at += n;
            return n;
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (read) throw new NotSupportedException("Stream does not support writing.");
            var chars = new char[_text.GetCharCount(buffer, offset, count)];
            string s = new string(chars, 0, _text.GetChars(buffer, offset, count, chars, 0));
            if (error) Console.Error.Write(s); else Console.Out.Write(s);
        }
    }

    public static Stream OpenStandardInput() => new Raw(true, false);
    public static Stream OpenStandardInput(int bufferSize) => new Raw(true, false);
    public static Stream OpenStandardOutput() => new Raw(false, false);
    public static Stream OpenStandardOutput(int bufferSize) => new Raw(false, false);
    public static Stream OpenStandardError() => new Raw(false, true);
    public static Stream OpenStandardError(int bufferSize) => new Raw(false, true);

    public static void Write(char[] buffer) { if (buffer != null) Console.Write(new string(buffer)); }
    public static void Write(char[] buffer, int index, int count) => Console.Write(Part(buffer, index, count));
    public static void Write(decimal value) => Console.Write(value.ToString());
    public static void Write(ulong value) => Console.Write(value.ToString());
    public static void Write(string format, object arg0, object arg1) => Console.Write(string.Format(format, arg0, arg1));
    public static void Write(string format, object arg0, object arg1, object arg2) => Console.Write(string.Format(format, arg0, arg1, arg2));
    public static void Write(string format, params object[] arg) => Console.Write(arg == null ? string.Format(format, null, null) : string.Format(format, arg));
    public static void WriteLine(char[] buffer) => Console.WriteLine(buffer == null ? "" : new string(buffer));
    public static void WriteLine(char[] buffer, int index, int count) => Console.WriteLine(Part(buffer, index, count));
    public static void WriteLine(decimal value) => Console.WriteLine(value.ToString());
    public static void WriteLine(string format, object arg0, object arg1, object arg2) => Console.WriteLine(string.Format(format, arg0, arg1, arg2));

    static string Part(char[] buffer, int index, int count)
    {
        Wrong.Null(buffer, "buffer");
        if (index < 0) throw new ArgumentOutOfRangeException("index", index, "index ('" + index + "') must be a non-negative value.");
        if (count < 0) throw new ArgumentOutOfRangeException("count", count, "count ('" + count + "') must be a non-negative value.");
        return buffer.Length - index < count ? throw Wrong.Lengths() : new string(buffer, index, count);
    }
}
