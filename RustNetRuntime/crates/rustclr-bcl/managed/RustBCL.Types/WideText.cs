using System.Globalization;
using System.Text;

namespace System
{
    /// <summary>What Int128 and UInt128 share: text and conversions from other numbers.</summary>
    static class Wide
    {
        public static Exception Over() => new OverflowException("Arithmetic operation resulted in an overflow.");
        static Exception Out(string name) => new OverflowException("Value was either too large or too small for " + name + ".");

        const ulong Part = 10_000_000_000_000_000_000;

        static string Digits(UInt128 value)
        {
            var part = new UInt128(0, Part);
            if (value < part) return value.Low.ToString(CultureInfo.InvariantCulture);
            var up = value / part;
            string low = (value - up * part).Low.ToString("D19", CultureInfo.InvariantCulture);
            return Digits(up) + low;
        }

        public static string Format(UInt128 size, bool minus, UInt128 bits, string format, IFormatProvider provider)
        {
            var info = NumberFormatInfo.GetInstance(provider);
            char kind = string.IsNullOrEmpty(format) ? 'G' : format[0];
            int digits = -1;
            if (format?.Length > 1 && !int.TryParse(format.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out digits))
                return Custom(size, minus, format, provider);
            string sign = minus ? info.NegativeSign : "", s;
            switch (kind)
            {
                case 'G' or 'g' or 'R' or 'r' when digits <= 0 || Digits(size).Length <= digits: return sign + Digits(size);
                case 'G' or 'g': case 'E' or 'e': return Rounded(size, minus, kind, digits, info);
                case 'D' or 'd': return sign + Digits(size).PadLeft(Math.Max(digits, 0), '0');
                case 'X' or 'x':
                    s = bits.High != 0 ? bits.High.ToString(kind.ToString()) + bits.Low.ToString(kind + "16") : bits.Low.ToString(kind.ToString());
                    return s.PadLeft(Math.Max(digits, 0), '0');
                case 'B' or 'b':
                    s = bits.High != 0 ? bits.High.ToString("B") + bits.Low.ToString("B64") : bits.Low.ToString("B");
                    return s.PadLeft(Math.Max(digits, 0), '0');
                case 'F' or 'f':
                    if (digits < 0) digits = info.NumberDecimalDigits;
                    return sign + Digits(size) + (digits > 0 ? info.NumberDecimalSeparator + new string('0', digits) : "");
                case 'N' or 'n': case 'P' or 'p': case 'C' or 'c': return Grouped(size, minus, kind, digits, provider);
            }
            return format.Length == 1 && char.IsLetter(kind) ? throw new FormatException("Format specifier was invalid.") : Custom(size, minus, format, provider);
        }

        // What a decimal says of the last digits, with the first ones put before them.
        static string Grouped(UInt128 size, bool minus, char kind, int digits, IFormatProvider provider)
        {
            string f = kind + (digits < 0 ? "" : digits.ToString(CultureInfo.InvariantCulture));
            if (size.High <= uint.MaxValue / 100) { decimal m = (decimal)size; return (minus ? -m : m).ToString(f, provider); }
            var r = new System.Numerics.BigInteger((decimal)(size >> 64)) * System.Numerics.BigInteger.Pow(2, 64) + size.Low;
            return (minus ? -r : r).ToString(f, provider);
        }

        static string Custom(UInt128 size, bool minus, string format, IFormatProvider provider)
        {
            if (size.High <= uint.MaxValue / 100) { decimal m = (decimal)size; return (minus ? -m : m).ToString(format, provider); }
            var r = new System.Numerics.BigInteger((decimal)(size >> 64)) * System.Numerics.BigInteger.Pow(2, 64) + size.Low;
            return (minus ? -r : r).ToString(format, provider);
        }

        static string Rounded(UInt128 size, bool minus, char kind, int digits, NumberFormatInfo info)
        {
            string s = Digits(size);
            int exponent = s.Length - 1, keep = kind is 'E' or 'e' ? (digits < 0 ? 6 : digits) + 1 : digits;
            var t = new StringBuilder(s.PadRight(keep, '0'));
            if (s.Length > keep)
            {
                bool up = s[keep] >= '5';
                t.Length = keep;
                int i = keep - 1;
                for (; up && i >= 0; i--) { if (t[i] == '9') t[i] = '0'; else { t[i]++; up = false; } }
                if (up) { t.Insert(0, '1').Length = keep; exponent++; }
            }
            string e = kind is 'E' or 'e' ? exponent.ToString("D3", CultureInfo.InvariantCulture) : exponent.ToString("D2", CultureInfo.InvariantCulture);
            string rest = t.ToString(1, t.Length - 1);
            if (!(kind is 'E' or 'e')) rest = rest.TrimEnd('0');
            return (minus ? info.NegativeSign : "") + t[0] + (rest.Length > 0 ? info.NumberDecimalSeparator + rest : "") + (kind is 'E' or 'G' ? "E" : "e") + info.PositiveSign + e;
        }

        /// <summary>0 for a number, 1 for no number and 2 for one too large.</summary>
        public static int Parse(string s, NumberStyles style, IFormatProvider provider, bool signed, out UInt128 result)
        {
            result = default;
            if ((style & (NumberStyles.AllowHexSpecifier | NumberStyles.AllowBinarySpecifier)) != 0)
            {
                int bits = (style & NumberStyles.AllowHexSpecifier) != 0 ? 4 : 1, from = 0, to = s.Length;
                if ((style & NumberStyles.AllowLeadingWhite) != 0) while (from < to && char.IsWhiteSpace(s[from])) from++;
                if ((style & NumberStyles.AllowTrailingWhite) != 0) while (to > from && char.IsWhiteSpace(s[to - 1])) to--;
                if (from == to) return 1;
                bool over = false;
                for (; from < to; from++)
                {
                    int c = s[from], d = c >= '0' && c <= '9' ? c - '0' : (c | 32) >= 'a' && (c | 32) <= 'f' ? (c | 32) - 'a' + 10 : 99;
                    if (d >= 1 << bits) return 1;
                    over |= result >> 128 - bits != default;
                    result = result << bits | (UInt128)(uint)d;
                }
                return over ? 2 : 0;
            }
            if (!System.Numerics.BigInteger.TryParse(s, style, provider, out var n))
                return (style & NumberStyles.AllowDecimalPoint) != 0 && double.TryParse(s, style | NumberStyles.AllowExponent, provider, out double part) && double.IsFinite(part) ? 2 : 1;
            bool minus = n.Sign < 0;
            if (minus) n = -n;
            if (n > System.Numerics.BigInteger.Pow(2, 128) - 1) return 2;
            var high = n / System.Numerics.BigInteger.Pow(2, 64);
            result = new UInt128((ulong)high, (ulong)(n - high * System.Numerics.BigInteger.Pow(2, 64)));
            if (signed)
            {
                var most = new UInt128(1UL << 63, 0);
                if (minus ? result > most : result >= most) return 2;
                if (minus) result = (UInt128)(-(Int128)result);
                return 0;
            }
            return minus && !n.IsZero ? 2 : 0;
        }

        public static Int128 Signed<T>(T value, int how) where T : System.Numerics.INumberBase<T>
        {
            object o = value;
            switch (o)
            {
                case Int128 i: return i;
                case UInt128 u: return how == 0 ? checked((Int128)u) : how == 1 && u.High > long.MaxValue ? Int128.MaxValue : (Int128)u;
                case double or float or Half:
                    double d = Real(o);
                    return how == 0 ? checked((Int128)d) : double.IsNaN(d) ? default : (Int128)d;
                case decimal m: return (Int128)m;
                case var _ when !o.GetType().IsPrimitive: return (Int128)RustBCL.Further.Cast.Made(typeof(Int128), value, how);
                case ulong or nuint: return new Int128(0, o is ulong w ? w : (ulong)(nuint)o);
            }
            return (Int128)Whole(o);
        }

        public static UInt128 Unsigned<T>(T value, int how) where T : System.Numerics.INumberBase<T>
        {
            object o = value;
            switch (o)
            {
                case UInt128 u: return u;
                case Int128 i: return how == 0 ? checked((UInt128)i) : how == 1 && Int128.IsNegative(i) ? default : (UInt128)i;
                case double or float or Half:
                    double d = Real(o);
                    return how == 0 ? checked((UInt128)d) : (UInt128)d;
                case var _ when !o.GetType().IsPrimitive && o is not decimal: return (UInt128)RustBCL.Further.Cast.Made(typeof(UInt128), value, how);
                case decimal m: return m < 0 ? how == 0 ? throw Over() : default : (UInt128)m;
                case ulong or nuint: return new UInt128(0, o is ulong w ? w : (ulong)(nuint)o);
            }
            long n = Whole(o);
            return n >= 0 ? new UInt128(0, (ulong)n) : how == 0 ? throw Over() : how == 1 ? default : (UInt128)(Int128)n;
        }

        static double Real(object o) => o is double d ? d : o is float f ? f : (double)(Half)o;

        static long Whole(object o) => o switch
        {
            int i => i, long l => l, uint u => u, short s => s, ushort t => t, byte b => b, sbyte c => c, char h => h, nint p => p,
            _ => throw new NotSupportedException(),
        };
    }
}
