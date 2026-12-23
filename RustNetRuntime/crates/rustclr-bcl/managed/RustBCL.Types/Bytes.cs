using System.Globalization;

namespace System.Buffers
{
    /// <summary>A format character with a precision.</summary>
    public readonly struct StandardFormat : IEquatable<StandardFormat>
    {
        public const byte NoPrecision = 255, MaxPrecision = 99;
        readonly byte symbol, precision;

        public StandardFormat(char symbol, byte precision = NoPrecision)
        {
            if (precision != NoPrecision && precision > MaxPrecision) throw new ArgumentOutOfRangeException(nameof(precision), "Precision cannot be larger than 99.");
            if (symbol != (byte)symbol) throw new ArgumentException("Format specifier was invalid.");
            this.symbol = (byte)symbol;
            this.precision = precision;
        }

        public char Symbol => (char)symbol;
        public byte Precision => precision;
        public bool HasPrecision => precision != NoPrecision;
        public bool IsDefault => (symbol | precision) == 0;
        internal string Digits => HasPrecision && !IsDefault ? precision.ToString() : "";

        public static implicit operator StandardFormat(char symbol) => new StandardFormat(symbol);
        public static StandardFormat Parse(string format) => format == null ? default : Parse(format.AsSpan());

        public static StandardFormat Parse(ReadOnlySpan<char> format)
            => TryParse(format, out var r) ? r : throw new FormatException("Input string was not in a correct format.");

        public static bool TryParse(ReadOnlySpan<char> format, out StandardFormat result)
        {
            result = default;
            if (format.Length == 0) return true;
            int precision = NoPrecision;
            if (format.Length > 1)
            {
                precision = 0;
                for (int i = 1; i < format.Length; i++)
                {
                    int d = format[i] - '0';
                    if (d < 0 || d > 9 || (precision = precision * 10 + d) > MaxPrecision) return false;
                }
            }
            if (format[0] > 255) return false;
            result = new StandardFormat(format[0], (byte)precision);
            return true;
        }

        public bool Equals(StandardFormat other) => symbol == other.symbol && precision == other.precision;
        public override bool Equals(object obj) => obj is StandardFormat o && Equals(o);
        public override int GetHashCode() => symbol.GetHashCode() ^ precision.GetHashCode();
        public override string ToString() => IsDefault ? "" : Symbol + Digits;
        public static bool operator ==(StandardFormat a, StandardFormat b) => a.Equals(b);
        public static bool operator !=(StandardFormat a, StandardFormat b) => !a.Equals(b);
    }
}

namespace System.Buffers.Text
{
    /// <summary>Values as UTF-8 text: what the invariant culture writes.</summary>
    public static class Utf8Formatter
    {
        static bool Put(string s, Span<byte> to, out int written)
        {
            written = 0;
            if (s.Length > to.Length) return false;
            for (int i = 0; i < s.Length; i++) to[i] = (byte)s[i];
            written = s.Length;
            return true;
        }

        static Exception Wrong() => new FormatException("Format specifier was invalid.");

        static string Whole<T>(T value, StandardFormat f) where T : IFormattable
        {
            switch (f.IsDefault ? 'G' : f.Symbol)
            {
                case 'G': case 'g':
                    if (f.HasPrecision && !f.IsDefault) throw new NotSupportedException("The 'G' format combined with a precision is not supported.");
                    return value.ToString("D", CultureInfo.InvariantCulture);
                case 'D': case 'd': return value.ToString("D" + f.Digits, CultureInfo.InvariantCulture);
                case 'N': case 'n': return value.ToString("N" + f.Digits, CultureInfo.InvariantCulture);
                case 'X': return value.ToString("X" + f.Digits, CultureInfo.InvariantCulture);
                case 'x': return value.ToString("x" + f.Digits, CultureInfo.InvariantCulture);
            }
            throw Wrong();
        }

        static string Real<T>(T value, StandardFormat f) where T : IFormattable
        {
            switch (f.IsDefault ? 'G' : f.Symbol)
            {
                case 'G': case 'g':
                    if (f.HasPrecision && !f.IsDefault) throw new NotSupportedException("The 'G' format combined with a precision is not supported.");
                    return value.ToString(f.IsDefault ? "G" : f.Symbol.ToString(), CultureInfo.InvariantCulture);
                case 'F': case 'f': case 'E': case 'e': return value.ToString(f.Symbol + f.Digits, CultureInfo.InvariantCulture);
            }
            throw Wrong();
        }

        public static bool TryFormat(sbyte value, Span<byte> destination, out int bytesWritten, StandardFormat format = default) => Put(Whole(value, format), destination, out bytesWritten);
        public static bool TryFormat(byte value, Span<byte> destination, out int bytesWritten, StandardFormat format = default) => Put(Whole(value, format), destination, out bytesWritten);
        public static bool TryFormat(short value, Span<byte> destination, out int bytesWritten, StandardFormat format = default) => Put(Whole(value, format), destination, out bytesWritten);
        public static bool TryFormat(ushort value, Span<byte> destination, out int bytesWritten, StandardFormat format = default) => Put(Whole(value, format), destination, out bytesWritten);
        public static bool TryFormat(int value, Span<byte> destination, out int bytesWritten, StandardFormat format = default) => Put(Whole(value, format), destination, out bytesWritten);
        public static bool TryFormat(uint value, Span<byte> destination, out int bytesWritten, StandardFormat format = default) => Put(Whole(value, format), destination, out bytesWritten);
        public static bool TryFormat(long value, Span<byte> destination, out int bytesWritten, StandardFormat format = default) => Put(Whole(value, format), destination, out bytesWritten);
        public static bool TryFormat(ulong value, Span<byte> destination, out int bytesWritten, StandardFormat format = default) => Put(Whole(value, format), destination, out bytesWritten);
        public static bool TryFormat(float value, Span<byte> destination, out int bytesWritten, StandardFormat format = default) => Put(Real(value, format), destination, out bytesWritten);
        public static bool TryFormat(double value, Span<byte> destination, out int bytesWritten, StandardFormat format = default) => Put(Real(value, format), destination, out bytesWritten);
        public static bool TryFormat(decimal value, Span<byte> destination, out int bytesWritten, StandardFormat format = default) => Put(Real(value, format), destination, out bytesWritten);

        public static bool TryFormat(bool value, Span<byte> destination, out int bytesWritten, StandardFormat format = default)
            => Put((format.IsDefault ? 'G' : format.Symbol) switch { 'G' => value ? "True" : "False", 'l' => value ? "true" : "false", _ => throw Wrong() }, destination, out bytesWritten);

        public static bool TryFormat(Guid value, Span<byte> destination, out int bytesWritten, StandardFormat format = default)
            => Put((format.IsDefault ? 'D' : format.Symbol) switch { 'D' => value.ToString("D"), 'N' => value.ToString("N"), 'B' => value.ToString("B"), 'P' => value.ToString("P"), _ => throw Wrong() }, destination, out bytesWritten);

        public static bool TryFormat(DateTime value, Span<byte> destination, out int bytesWritten, StandardFormat format = default)
            => Put((format.IsDefault ? 'G' : format.Symbol) switch
            {
                'G' => value.ToString("MM/dd/yyyy HH:mm:ss", CultureInfo.InvariantCulture),
                'R' => value.ToString("r", CultureInfo.InvariantCulture),
                'l' => value.ToString("r", CultureInfo.InvariantCulture).ToLowerInvariant(),
                'O' => value.ToString("O", CultureInfo.InvariantCulture),
                _ => throw Wrong(),
            }, destination, out bytesWritten);

        public static bool TryFormat(DateTimeOffset value, Span<byte> destination, out int bytesWritten, StandardFormat format = default)
            => Put((format.IsDefault ? ' ' : format.Symbol) switch
            {
                ' ' => value.ToString("MM/dd/yyyy HH:mm:ss zzz", CultureInfo.InvariantCulture),
                'G' => value.ToString("MM/dd/yyyy HH:mm:ss", CultureInfo.InvariantCulture),
                'R' => value.ToString("r", CultureInfo.InvariantCulture),
                'l' => value.ToString("r", CultureInfo.InvariantCulture).ToLowerInvariant(),
                'O' => value.ToString("O", CultureInfo.InvariantCulture),
                _ => throw Wrong(),
            }, destination, out bytesWritten);

        public static bool TryFormat(TimeSpan value, Span<byte> destination, out int bytesWritten, StandardFormat format = default)
            => Put((format.IsDefault ? 'c' : format.Symbol) switch
            {
                'c' or 't' or 'T' => value.ToString("c", CultureInfo.InvariantCulture),
                'G' => value.ToString("G", CultureInfo.InvariantCulture),
                'g' => value.ToString("g", CultureInfo.InvariantCulture),
                _ => throw Wrong(),
            }, destination, out bytesWritten);
    }

    /// <summary>Values out of UTF-8 text, as far as the text is one.</summary>
    public static class Utf8Parser
    {
        static Exception Wrong() => new FormatException("Format specifier was invalid.");
        static bool Digit(byte b) => (uint)(b - '0') <= 9;

        static string Text(ReadOnlySpan<byte> s)
        {
            return string.Create(s.Length, s.ToArray(), static (to, from) => { for (int i = 0; i < from.Length; i++) to[i] = (char)from[i]; });
        }

        /// <summary>Digits up to <paramref name="max"/>, which one too many makes fail.</summary>
        static bool Digits(ReadOnlySpan<byte> s, int at, ulong max, out ulong value, out int end)
        {
            value = 0;
            end = at;
            while (end < s.Length)
            {
                uint d = (uint)(s[end] - '0');
                if (d > 9) break;
                if (value > (max - d) / 10) return false;
                value = value * 10 + d;
                end++;
            }
            return end > at;
        }

        /// <summary>Like Digits, with commas anywhere after the first and a tail of zeros.</summary>
        static bool Grouped(ReadOnlySpan<byte> s, int at, ulong max, out ulong value, out int end)
        {
            value = 0;
            end = at;
            bool any = false;
            for (; end < s.Length; end++)
            {
                if (s[end] == ',' && any) continue;
                uint d = (uint)(s[end] - '0');
                if (d > 9) break;
                if (value > (max - d) / 10) return false;
                value = value * 10 + d;
                any = true;
            }
            if (end < s.Length && s[end] == '.')
            {
                for (end++; end < s.Length && Digit(s[end]); end++)
                {
                    if (s[end] != '0') return false;
                    any = true;
                }
            }
            return any;
        }

        static bool Hex(ReadOnlySpan<byte> s, int most, out ulong value, out int end)
        {
            value = 0;
            int used = 0;
            for (end = 0; end < s.Length; end++)
            {
                int c = s[end] | 0x20, d = Digit(s[end]) ? s[end] - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : -1;
                if (d < 0) break;
                if (value != 0 && ++used >= most) return false;
                value = value << 4 | (uint)d;
            }
            return end > 0;
        }

        static bool Signed(ReadOnlySpan<byte> s, long min, long max, int hex, char format, out long value, out int consumed)
        {
            value = 0;
            consumed = 0;
            if (format is 'x' or 'X')
            {
                if (!Hex(s, hex, out ulong h, out int stop)) return false;
                consumed = stop;
                value = (long)h << 64 - hex * 4 >> 64 - hex * 4;
                return true;
            }
            if (!(format is '\0' or 'g' or 'G' or 'd' or 'D' or 'n' or 'N')) throw Wrong();
            if (s.Length == 0) return false;
            bool minus = s[0] == '-';
            int at = minus || s[0] == '+' ? 1 : 0;
            ulong most = minus ? (ulong)(-(min + 1)) + 1 : (ulong)max, n;
            int end;
            if (!(format is 'n' or 'N' ? Grouped(s, at, most, out n, out end) : Digits(s, at, most, out n, out end))) return false;
            consumed = end;
            value = minus ? unchecked(-(long)n) : (long)n;
            return true;
        }

        static bool Unsigned(ReadOnlySpan<byte> s, ulong max, int hex, char format, out ulong value, out int consumed)
        {
            value = 0;
            consumed = 0;
            int end;
            if (format is 'x' or 'X') { if (!Hex(s, hex, out value, out end)) { value = 0; return false; } consumed = end; return true; }
            if (!(format is '\0' or 'g' or 'G' or 'd' or 'D' or 'n' or 'N')) throw Wrong();
            if (!(format is 'n' or 'N' ? Grouped(s, 0, max, out value, out end) : Digits(s, 0, max, out value, out end))) { value = 0; return false; }
            consumed = end;
            return true;
        }

        public static bool TryParse(ReadOnlySpan<byte> source, out sbyte value, out int bytesConsumed, char standardFormat = '\0') { bool ok = Signed(source, sbyte.MinValue, sbyte.MaxValue, 2, standardFormat, out long n, out bytesConsumed); value = (sbyte)n; return ok; }
        public static bool TryParse(ReadOnlySpan<byte> source, out short value, out int bytesConsumed, char standardFormat = '\0') { bool ok = Signed(source, short.MinValue, short.MaxValue, 4, standardFormat, out long n, out bytesConsumed); value = (short)n; return ok; }
        public static bool TryParse(ReadOnlySpan<byte> source, out int value, out int bytesConsumed, char standardFormat = '\0') { bool ok = Signed(source, int.MinValue, int.MaxValue, 8, standardFormat, out long n, out bytesConsumed); value = (int)n; return ok; }
        public static bool TryParse(ReadOnlySpan<byte> source, out long value, out int bytesConsumed, char standardFormat = '\0') => Signed(source, long.MinValue, long.MaxValue, 16, standardFormat, out value, out bytesConsumed);
        public static bool TryParse(ReadOnlySpan<byte> source, out byte value, out int bytesConsumed, char standardFormat = '\0') { bool ok = Unsigned(source, byte.MaxValue, 2, standardFormat, out ulong n, out bytesConsumed); value = (byte)n; return ok; }
        public static bool TryParse(ReadOnlySpan<byte> source, out ushort value, out int bytesConsumed, char standardFormat = '\0') { bool ok = Unsigned(source, ushort.MaxValue, 4, standardFormat, out ulong n, out bytesConsumed); value = (ushort)n; return ok; }
        public static bool TryParse(ReadOnlySpan<byte> source, out uint value, out int bytesConsumed, char standardFormat = '\0') { bool ok = Unsigned(source, uint.MaxValue, 8, standardFormat, out ulong n, out bytesConsumed); value = (uint)n; return ok; }
        public static bool TryParse(ReadOnlySpan<byte> source, out ulong value, out int bytesConsumed, char standardFormat = '\0') => Unsigned(source, ulong.MaxValue, 16, standardFormat, out value, out bytesConsumed);

        /// <summary>How much of the text is a number with a point and an exponent.</summary>
        static int Number(ReadOnlySpan<byte> s, char format, bool need)
        {
            int i = 0;
            if (i < s.Length && s[i] is (byte)'-' or (byte)'+') i++;
            int from = i;
            while (i < s.Length && Digit(s[i])) i++;
            int digits = i - from;
            if (i < s.Length && s[i] == '.')
            {
                int point = ++i;
                while (i < s.Length && Digit(s[i])) i++;
                digits += i - point;
            }
            if (digits == 0) return 0;
            if (format is 'f' or 'F') return i;
            if (i < s.Length && (s[i] | 0x20) == 'e')
            {
                int e = i + 1;
                if (e < s.Length && s[e] is (byte)'-' or (byte)'+') e++;
                int first = e;
                while (e < s.Length && Digit(s[e])) e++;
                return e > first ? e : 0;
            }
            return need ? 0 : i;
        }

        static bool Check(char format) => format is '\0' or 'g' or 'G' or 'e' or 'E' or 'f' or 'F' ? true : throw Wrong();

        static bool Same(ReadOnlySpan<byte> s, string word)
        {
            if (s.Length < word.Length) return false;
            for (int i = 0; i < word.Length; i++) if ((s[i] | 0x20) != (word[i] | 0x20)) return false;
            return true;
        }

        public static bool TryParse(ReadOnlySpan<byte> source, out double value, out int bytesConsumed, char standardFormat = '\0')
        {
            Check(standardFormat);
            value = 0;
            bytesConsumed = Number(source, standardFormat, standardFormat is 'e' or 'E');
            if (bytesConsumed > 0) { value = double.Parse(Text(source.Slice(0, bytesConsumed)), NumberStyles.Float, CultureInfo.InvariantCulture); return true; }
            int sign = source.Length > 0 && source[0] is (byte)'-' or (byte)'+' ? 1 : 0;
            var rest = source.Slice(sign);
            if (Same(rest, "NaN")) { value = double.NaN; bytesConsumed = sign + 3; return true; }
            if (Same(rest, "Infinity")) { value = sign > 0 && source[0] == '-' ? double.NegativeInfinity : double.PositiveInfinity; bytesConsumed = sign + 8; return true; }
            return false;
        }

        public static bool TryParse(ReadOnlySpan<byte> source, out float value, out int bytesConsumed, char standardFormat = '\0')
        {
            Check(standardFormat);
            int n = Number(source, standardFormat, standardFormat is 'e' or 'E');
            if (n > 0) { bytesConsumed = n; value = float.Parse(Text(source.Slice(0, n)), NumberStyles.Float, CultureInfo.InvariantCulture); return true; }
            bool ok = TryParse(source, out double d, out bytesConsumed, standardFormat);
            value = (float)d;
            return ok;
        }

        public static bool TryParse(ReadOnlySpan<byte> source, out decimal value, out int bytesConsumed, char standardFormat = '\0')
        {
            Check(standardFormat);
            value = 0;
            bytesConsumed = 0;
            int n = Number(source, standardFormat, standardFormat is 'e' or 'E');
            if (n == 0 || !decimal.TryParse(Text(source.Slice(0, n)), NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return false;
            bytesConsumed = n;
            return true;
        }

        public static bool TryParse(ReadOnlySpan<byte> source, out bool value, out int bytesConsumed, char standardFormat = '\0')
        {
            if (!(standardFormat is '\0' or 'G' or 'l')) throw Wrong();
            value = Same(source, "true");
            bytesConsumed = value ? 4 : Same(source, "false") ? 5 : 0;
            return bytesConsumed > 0;
        }

        public static bool TryParse(ReadOnlySpan<byte> source, out Guid value, out int bytesConsumed, char standardFormat = '\0')
        {
            char f = standardFormat == '\0' ? 'D' : standardFormat;
            int n = f switch { 'D' => 36, 'N' => 32, 'B' or 'P' => 38, _ => throw Wrong() };
            bytesConsumed = 0;
            if (source.Length < n) { value = default; return false; }
            if (!Guid.TryParseExact(Text(source.Slice(0, n)), f.ToString(), out value)) return false;
            bytesConsumed = n;
            return true;
        }

        public static bool TryParse(ReadOnlySpan<byte> source, out DateTime value, out int bytesConsumed, char standardFormat = '\0')
        {
            bytesConsumed = 0;
            value = default;
            switch (standardFormat)
            {
                case '\0' or 'G':
                    if (source.Length < 19 || !DateTime.TryParseExact(Text(source.Slice(0, 19)), "MM/dd/yyyy HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out value)) return false;
                    bytesConsumed = 19;
                    // With an offset after it, the time is that of this place.
                    if (standardFormat == '\0' && source.Length >= 26 && TryParse(source, out DateTimeOffset there, out int all)) { value = there.LocalDateTime; bytesConsumed = all; }
                    return true;
                case 'R' or 'l':
                    if (source.Length < 29 || !DateTime.TryParseExact(Text(source.Slice(0, 29)), "r", CultureInfo.InvariantCulture, DateTimeStyles.None, out value)) return false;
                    bytesConsumed = 29;
                    return true;
                case 'O':
                    foreach (int n in stackalloc int[] { 33, 28, 27 })
                    {
                        if (source.Length < n || (n == 28) != (source[27 < source.Length ? 27 : 0] == 'Z') && n != 27) continue;
                        if (!DateTime.TryParseExact(Text(source.Slice(0, n)), "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out value)) continue;
                        bytesConsumed = n;
                        return true;
                    }
                    return false;
            }
            throw Wrong();
        }

        public static bool TryParse(ReadOnlySpan<byte> source, out DateTimeOffset value, out int bytesConsumed, char standardFormat = '\0')
        {
            bytesConsumed = 0;
            value = default;
            int n = standardFormat switch { '\0' => 26, 'G' => 19, 'R' or 'l' => 29, 'O' => source.Length > 27 && source[27] == 'Z' ? 28 : source.Length > 27 && source[27] is (byte)'+' or (byte)'-' ? 33 : 27, _ => throw Wrong() };
            string f = standardFormat switch { '\0' => "MM/dd/yyyy HH:mm:ss zzz", 'G' => "MM/dd/yyyy HH:mm:ss", 'O' => "O", _ => "r" };
            if (source.Length < n || !DateTimeOffset.TryParseExact(Text(source.Slice(0, n)), f, CultureInfo.InvariantCulture, DateTimeStyles.None, out value)) return false;
            bytesConsumed = n;
            return true;
        }

        public static bool TryParse(ReadOnlySpan<byte> source, out TimeSpan value, out int bytesConsumed, char standardFormat = '\0')
        {
            string f = standardFormat switch { '\0' or 'c' or 't' or 'T' => "c", 'G' => "G", 'g' => "g", _ => throw Wrong() };
            int n = 0;
            while (n < source.Length && (Digit(source[n]) || source[n] is (byte)':' or (byte)'.' || n == 0 && source[n] == '-')) n++;
            bytesConsumed = 0;
            value = default;
            if (n == 0 || !TimeSpan.TryParseExact(Text(source.Slice(0, n)), f, CultureInfo.InvariantCulture, out value)) return false;
            bytesConsumed = n;
            return true;
        }
    }

    /// <summary>Six bits a letter, with the two last letters of an alphabet given.</summary>
    static class Letters
    {
        const string All = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
        public static readonly byte[] Plain = To("+/"), Url = To("-_");
        public static readonly sbyte[] FromPlain = From(Plain), FromUrl = From(Url);

        static byte[] To(string last)
        {
            var r = new byte[64];
            for (int i = 0; i < 64; i++) r[i] = (byte)(i < 62 ? All[i] : last[i - 62]);
            return r;
        }

        static sbyte[] From(byte[] to)
        {
            var r = new sbyte[256];
            Array.Fill(r, (sbyte)-1);
            for (int i = 0; i < 64; i++) r[to[i]] = (sbyte)i;
            return r;
        }

        public static bool Space(int c) => c is ' ' or '\t' or '\r' or '\n';

        public static OperationStatus Encode(ReadOnlySpan<byte> from, Span<byte> to, byte[] letters, bool pad, out int consumed, out int written, bool last)
        {
            consumed = written = 0;
            while (from.Length - consumed >= 3)
            {
                if (to.Length - written < 4) return OperationStatus.DestinationTooSmall;
                int n = from[consumed] << 16 | from[consumed + 1] << 8 | from[consumed + 2];
                to[written] = letters[n >> 18];
                to[written + 1] = letters[n >> 12 & 63];
                to[written + 2] = letters[n >> 6 & 63];
                to[written + 3] = letters[n & 63];
                consumed += 3;
                written += 4;
            }
            int left = from.Length - consumed;
            if (left == 0) return OperationStatus.Done;
            if (!last) return OperationStatus.NeedMoreData;
            if (to.Length - written < (pad ? 4 : left + 1)) return OperationStatus.DestinationTooSmall;
            int rest = from[consumed] << 16 | (left == 2 ? from[consumed + 1] << 8 : 0);
            to[written++] = letters[rest >> 18];
            to[written++] = letters[rest >> 12 & 63];
            if (left == 2) to[written++] = letters[rest >> 6 & 63];
            else if (pad) to[written++] = (byte)'=';
            if (pad) to[written++] = (byte)'=';
            consumed += left;
            return OperationStatus.Done;
        }

        /// <summary>White space is passed over; `=` may be left out where <paramref name="pad"/> is false.</summary>
        public static OperationStatus Decode(ReadOnlySpan<byte> from, Span<byte> to, sbyte[] values, bool pad, out int consumed, out int written, bool last)
        {
            consumed = written = 0;
            int bits = 0, have = 0, at = 0, equals = 0;
            for (; at < from.Length; at++)
            {
                byte c = from[at];
                if (Space(c)) { if (have == 0 && equals == 0) consumed = at + 1; continue; }
                if (c == '=' || !pad && c == '%')
                {
                    if (!last || have < 2 || have + ++equals > 4) return OperationStatus.InvalidData;
                    continue;
                }
                int v = values[c];
                if (v < 0 || equals > 0) return OperationStatus.InvalidData;
                bits = bits << 6 | v;
                if (++have < 4) continue;
                if (to.Length - written < 3) return OperationStatus.DestinationTooSmall;
                to[written] = (byte)(bits >> 16);
                to[written + 1] = (byte)(bits >> 8);
                to[written + 2] = (byte)bits;
                written += 3;
                have = bits = 0;
                consumed = at + 1;
            }
            if (have == 0) return equals > 0 ? OperationStatus.InvalidData : OperationStatus.Done;
            if (!last) return OperationStatus.NeedMoreData;
            if (have == 1 || pad && have + equals != 4 || equals > 0 && have + equals != 4) return OperationStatus.InvalidData;
            // What the letters say beyond the last byte must be nothing.
            if ((have == 2 ? bits & 15 : bits & 3) != 0) return OperationStatus.InvalidData;
            if (to.Length - written < have - 1) return OperationStatus.DestinationTooSmall;
            if (have == 2) to[written++] = (byte)(bits >> 4);
            else { to[written++] = (byte)(bits >> 10); to[written++] = (byte)(bits >> 2); }
            consumed = from.Length;
            return OperationStatus.Done;
        }

        public static bool Valid(ReadOnlySpan<byte> text, sbyte[] values, bool pad, out int decoded)
        {
            int have = 0, equals = 0, last = 0;
            decoded = 0;
            foreach (byte c in text)
            {
                if (Space(c)) continue;
                if (c == '=' || !pad && c == '%') { equals++; continue; }
                if (values[c] < 0 || equals > 0) return false;
                last = values[c];
                have++;
            }
            int over = have & 3;
            if (over == 1 || equals > 0 && over + equals != 4 || pad && over != 0 && equals == 0) return false;
            if (over == 2 && (last & 15) != 0 || over == 3 && (last & 3) != 0) return false;
            decoded = have / 4 * 3 + (over == 0 ? 0 : over - 1);
            return true;
        }

        public static byte[] Narrow(ReadOnlySpan<char> s)
        {
            var r = new byte[s.Length];
            for (int i = 0; i < r.Length; i++) r[i] = s[i] < 256 ? (byte)s[i] : (byte)255;
            return r;
        }
    }

    public static class Base64
    {
        public static OperationStatus EncodeToUtf8(ReadOnlySpan<byte> bytes, Span<byte> utf8, out int bytesConsumed, out int bytesWritten, bool isFinalBlock = true)
            => Letters.Encode(bytes, utf8, Letters.Plain, true, out bytesConsumed, out bytesWritten, isFinalBlock);

        public static OperationStatus DecodeFromUtf8(ReadOnlySpan<byte> utf8, Span<byte> bytes, out int bytesConsumed, out int bytesWritten, bool isFinalBlock = true)
            => Letters.Decode(utf8, bytes, Letters.FromPlain, true, out bytesConsumed, out bytesWritten, isFinalBlock);

        public static int GetMaxEncodedToUtf8Length(int length)
            => (uint)length <= 1610612733 ? (length + 2) / 3 * 4 : throw new ArgumentOutOfRangeException(nameof(length));

        public static int GetMaxDecodedFromUtf8Length(int length) => length >= 0 ? length / 4 * 3 : throw new ArgumentOutOfRangeException(nameof(length));

        public static OperationStatus EncodeToUtf8InPlace(Span<byte> buffer, int dataLength, out int bytesWritten)
        {
            bytesWritten = 0;
            if (buffer.Length < GetMaxEncodedToUtf8Length(dataLength)) return OperationStatus.DestinationTooSmall;
            return EncodeToUtf8(buffer.Slice(0, dataLength).ToArray(), buffer, out _, out bytesWritten);
        }

        public static OperationStatus DecodeFromUtf8InPlace(Span<byte> buffer, out int bytesWritten) => DecodeFromUtf8(buffer, buffer, out _, out bytesWritten);
        public static bool IsValid(ReadOnlySpan<byte> base64TextUtf8) => IsValid(base64TextUtf8, out _);
        public static bool IsValid(ReadOnlySpan<byte> base64TextUtf8, out int decodedLength) => Letters.Valid(base64TextUtf8, Letters.FromPlain, true, out decodedLength);
        public static bool IsValid(ReadOnlySpan<char> base64Text) => IsValid(base64Text, out _);
        public static bool IsValid(ReadOnlySpan<char> base64Text, out int decodedLength) => IsValid(Letters.Narrow(base64Text), out decodedLength);
    }

    public static class Base64Url
    {
        public static int GetEncodedLength(int bytesLength)
            => (uint)bytesLength <= 1610612733 ? bytesLength / 3 * 4 + (bytesLength % 3 is int r and > 0 ? r + 1 : 0) : throw new ArgumentOutOfRangeException(nameof(bytesLength));

        public static int GetMaxDecodedLength(int base64Length)
            => base64Length >= 0 ? (int)((long)base64Length * 3 / 4) : throw new ArgumentOutOfRangeException(nameof(base64Length));

        public static OperationStatus EncodeToUtf8(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesConsumed, out int bytesWritten, bool isFinalBlock = true)
            => Letters.Encode(source, destination, Letters.Url, false, out bytesConsumed, out bytesWritten, isFinalBlock);

        public static OperationStatus DecodeFromUtf8(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesConsumed, out int bytesWritten, bool isFinalBlock = true)
            => Letters.Decode(source, destination, Letters.FromUrl, false, out bytesConsumed, out bytesWritten, isFinalBlock);

        public static byte[] EncodeToUtf8(ReadOnlySpan<byte> source)
        {
            var r = new byte[GetEncodedLength(source.Length)];
            EncodeToUtf8(source, r, out _, out _);
            return r;
        }

        public static int EncodeToUtf8(ReadOnlySpan<byte> source, Span<byte> destination)
            => TryEncodeToUtf8(source, destination, out int n) ? n : throw new ArgumentException("Destination is too short.", nameof(destination));

        public static bool TryEncodeToUtf8(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesWritten)
            => EncodeToUtf8(source, destination, out _, out bytesWritten) == OperationStatus.Done;

        public static bool TryEncodeToUtf8InPlace(Span<byte> buffer, int dataLength, out int bytesWritten)
        {
            bytesWritten = 0;
            return buffer.Length >= GetEncodedLength(dataLength) && TryEncodeToUtf8(buffer.Slice(0, dataLength).ToArray(), buffer, out bytesWritten);
        }

        public static string EncodeToString(ReadOnlySpan<byte> source) => System.Text.Encoding.ASCII.GetString(EncodeToUtf8(source));

        public static OperationStatus EncodeToChars(ReadOnlySpan<byte> source, Span<char> destination, out int bytesConsumed, out int charsWritten, bool isFinalBlock = true)
        {
            var to = new byte[destination.Length];
            var r = EncodeToUtf8(source, to, out bytesConsumed, out charsWritten, isFinalBlock);
            for (int i = 0; i < charsWritten; i++) destination[i] = (char)to[i];
            return r;
        }

        public static int EncodeToChars(ReadOnlySpan<byte> source, Span<char> destination)
            => TryEncodeToChars(source, destination, out int n) ? n : throw new ArgumentException("Destination is too short.", nameof(destination));

        public static char[] EncodeToChars(ReadOnlySpan<byte> source) => EncodeToString(source).ToCharArray();
        public static bool TryEncodeToChars(ReadOnlySpan<byte> source, Span<char> destination, out int charsWritten) => EncodeToChars(source, destination, out _, out charsWritten) == OperationStatus.Done;

        static Exception Bad() => new FormatException("The input is not a valid Base-64 string as it contains a non-base 64 character, more than two padding characters, or an illegal character among the padding characters.");

        public static byte[] DecodeFromUtf8(ReadOnlySpan<byte> source)
        {
            var r = new byte[GetMaxDecodedLength(source.Length)];
            if (DecodeFromUtf8(source, r, out _, out int n) != OperationStatus.Done) throw Bad();
            return n == r.Length ? r : r.AsSpan(0, n).ToArray();
        }

        public static int DecodeFromUtf8(ReadOnlySpan<byte> source, Span<byte> destination)
            => TryDecodeFromUtf8(source, destination, out int n) ? n : throw new ArgumentException("Destination is too short.", nameof(destination));

        public static bool TryDecodeFromUtf8(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesWritten)
            => DecodeFromUtf8(source, destination, out _, out bytesWritten) switch { OperationStatus.Done => true, OperationStatus.DestinationTooSmall => false, _ => throw Bad() };

        public static int DecodeFromUtf8InPlace(Span<byte> buffer) => DecodeFromUtf8(buffer, buffer, out _, out int n) == OperationStatus.Done ? n : throw Bad();
        public static OperationStatus DecodeFromChars(ReadOnlySpan<char> source, Span<byte> destination, out int charsConsumed, out int bytesWritten, bool isFinalBlock = true) => DecodeFromUtf8(Letters.Narrow(source), destination, out charsConsumed, out bytesWritten, isFinalBlock);
        public static byte[] DecodeFromChars(ReadOnlySpan<char> source) => DecodeFromUtf8(Letters.Narrow(source));
        public static int DecodeFromChars(ReadOnlySpan<char> source, Span<byte> destination) => DecodeFromUtf8(Letters.Narrow(source), destination);
        public static bool TryDecodeFromChars(ReadOnlySpan<char> source, Span<byte> destination, out int bytesWritten) => TryDecodeFromUtf8(Letters.Narrow(source), destination, out bytesWritten);
        public static bool IsValid(ReadOnlySpan<byte> utf8Base64UrlText) => IsValid(utf8Base64UrlText, out _);
        public static bool IsValid(ReadOnlySpan<byte> utf8Base64UrlText, out int decodedLength) => Letters.Valid(utf8Base64UrlText, Letters.FromUrl, false, out decodedLength);
        public static bool IsValid(ReadOnlySpan<char> base64UrlText) => IsValid(base64UrlText, out _);
        public static bool IsValid(ReadOnlySpan<char> base64UrlText, out int decodedLength) => IsValid(Letters.Narrow(base64UrlText), out decodedLength);
    }
}
