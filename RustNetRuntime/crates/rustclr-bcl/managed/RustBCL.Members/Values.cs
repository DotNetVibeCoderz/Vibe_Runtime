using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace RustBCL.Members;

static partial class System_Math
{
    public static decimal Clamp(decimal value, decimal min, decimal max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;
    public static (double Sin, double Cos) SinCos(double x) => (Math.Sin(x), Math.Cos(x));
    public static ulong BigMul(uint a, uint b) => (ulong)a * b;
    public static long BigMul(int a, int b) => (long)a * b;

    public static long BigMul(long a, long b, out long low)
    {
        ulong high = Math.BigMul((ulong)a, (ulong)b, out ulong l);
        low = (long)l;
        return (long)high - ((a >> 63) & b) - ((b >> 63) & a);
    }

    public static double BitIncrement(double x)
    {
        long bits = BitConverter.DoubleToInt64Bits(x);
        if ((bits >> 32 & 0x7FF00000) >= 0x7FF00000) return bits == unchecked((long)0xFFF0000000000000) ? double.MinValue : x;
        return bits == long.MinValue ? double.Epsilon : BitConverter.Int64BitsToDouble(bits + (bits < 0 ? -1 : 1));
    }

    public static double BitDecrement(double x)
    {
        long bits = BitConverter.DoubleToInt64Bits(x);
        if ((bits >> 32 & 0x7FF00000) >= 0x7FF00000) return bits == 0x7FF0000000000000 ? double.MaxValue : x;
        return bits == 0 ? -double.Epsilon : BitConverter.Int64BitsToDouble(bits + (bits < 0 ? 1 : -1));
    }

    public static double CopySign(double x, double y) => BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(x) & long.MaxValue | BitConverter.DoubleToInt64Bits(y) & long.MinValue);

    public static double IEEERemainder(double x, double y)
    {
        if (x != x) return x;
        if (y != y) return y;
        double regular = x % y;
        if (regular != regular) return double.NaN;
        if (regular == 0 && double.IsNegative(x)) return -0.0;
        double other = regular - Math.Abs(y) * Math.Sign(x);
        if (Math.Abs(other) == Math.Abs(regular)) return Math.Abs(Math.Round(x / y)) > Math.Abs(x / y) ? other : regular;
        return Math.Abs(other) < Math.Abs(regular) ? other : regular;
    }

    public static int ILogB(double x)
    {
        if (x != x) return int.MaxValue;
        if (double.IsInfinity(x)) return int.MaxValue;
        if (x == 0) return int.MinValue;
        long bits = BitConverter.DoubleToInt64Bits(x);
        int e = (int)(bits >> 52) & 0x7FF;
        return e != 0 ? e - 1023 : -1011 - BitOperations.LeadingZeroCount((ulong)bits << 1 >> 1);
    }

    public static double MaxMagnitude(double x, double y)
    {
        double a = Math.Abs(x), b = Math.Abs(y);
        return a > b || a != a ? x : a == b ? double.IsNegative(x) ? y : x : y;
    }

    public static double MinMagnitude(double x, double y)
    {
        double a = Math.Abs(x), b = Math.Abs(y);
        return a < b || a != a ? x : a == b ? double.IsNegative(x) ? x : y : y;
    }

    public static double ReciprocalEstimate(double x) => 1 / x;
    public static double ReciprocalSqrtEstimate(double x) => 1 / Math.Sqrt(x);

    public static double ScaleB(double x, int n)
    {
        double y = x;
        if (n > 1023)
        {
            y *= 8.98846567431158E+307;
            n -= 1023;
            if (n > 1023)
            {
                y *= 8.98846567431158E+307;
                n = Math.Min(n - 1023, 1023);
            }
        }
        else if (n < -1022)
        {
            y *= 2.004168360008973E-292;
            n += 969;
            if (n < -1022)
            {
                y *= 2.004168360008973E-292;
                n = Math.Max(n + 969, -1022);
            }
        }
        return y * BitConverter.Int64BitsToDouble((long)(0x3FF + n) << 52);
    }
}

static class System_MathF
{
    public static (float Sin, float Cos) SinCos(float x) => (MathF.Sin(x), MathF.Cos(x));
    public static float Log(float x, float y) => x != x ? x : y != y ? y : y == 1 ? float.NaN : x != 1 && (y == 0 || float.IsPositiveInfinity(y)) ? float.NaN : MathF.Log(x) / MathF.Log(y);
    public static float ReciprocalEstimate(float x) => 1 / x;
    public static float ReciprocalSqrtEstimate(float x) => 1 / MathF.Sqrt(x);
    public static float CopySign(float x, float y) => BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(x) & int.MaxValue | BitConverter.SingleToInt32Bits(y) & int.MinValue);
    public static float Round(float x, MidpointRounding mode) => Round(x, 0, mode);
    public static float Round(float x, int digits) => Round(x, digits, MidpointRounding.ToEven);

    public static float Round(float x, int digits, MidpointRounding mode)
    {
        if (digits < 0 || digits > 6) throw new ArgumentOutOfRangeException("digits", "Rounding digits must be between 0 and 6, inclusive.");
        if (MathF.Abs(x) >= 1e8f) return x;
        float power = digits switch { 0 => 1, 1 => 10, 2 => 100, 3 => 1000, 4 => 10000, 5 => 100000, _ => 1000000 };
        // Exact in a double, so its rounding is this one's.
        return (float)Math.Round((double)(x * power), 0, mode) / power;
    }

    public static float BitIncrement(float x)
    {
        int bits = BitConverter.SingleToInt32Bits(x);
        if ((bits & 0x7F800000) == 0x7F800000) return bits == unchecked((int)0xFF800000) ? float.MinValue : x;
        return bits == int.MinValue ? float.Epsilon : BitConverter.Int32BitsToSingle(bits + (bits < 0 ? -1 : 1));
    }

    public static float BitDecrement(float x)
    {
        int bits = BitConverter.SingleToInt32Bits(x);
        if ((bits & 0x7F800000) == 0x7F800000) return bits == 0x7F800000 ? float.MaxValue : x;
        return bits == 0 ? -float.Epsilon : BitConverter.Int32BitsToSingle(bits + (bits < 0 ? 1 : -1));
    }

    public static float IEEERemainder(float x, float y)
    {
        if (x != x) return x;
        if (y != y) return y;
        float regular = x % y;
        if (regular != regular) return float.NaN;
        if (regular == 0 && float.IsNegative(x)) return -0.0f;
        float other = regular - MathF.Abs(y) * MathF.Sign(x);
        if (MathF.Abs(other) == MathF.Abs(regular)) return MathF.Abs(MathF.Round(x / y)) > MathF.Abs(x / y) ? other : regular;
        return MathF.Abs(other) < MathF.Abs(regular) ? other : regular;
    }

    public static int ILogB(float x) => Math.ILogB(x);

    public static float MaxMagnitude(float x, float y)
    {
        float a = MathF.Abs(x), b = MathF.Abs(y);
        return a > b || a != a ? x : a == b ? float.IsNegative(x) ? y : x : y;
    }

    public static float MinMagnitude(float x, float y)
    {
        float a = MathF.Abs(x), b = MathF.Abs(y);
        return a < b || a != a ? x : a == b ? float.IsNegative(x) ? x : y : y;
    }

    public static float ScaleB(float x, int n) => (float)Math.ScaleB(x, n);
}

static class System_Decimal
{
    public static decimal FromOACurrency(long cy) => new decimal(cy) / 10000m is decimal d && d == decimal.Truncate(d) ? decimal.Truncate(d) : new decimal(cy) / 10000m;
    public static long ToOACurrency(decimal value) => decimal.Round(value * 10000m) is decimal d && d >= long.MinValue && d <= long.MaxValue ? (long)d : throw Wrong.Range("a Currency");
    public static sbyte ToSByte(decimal value) => (sbyte)Whole(value, sbyte.MinValue, sbyte.MaxValue, "a signed byte");
    public static ushort ToUInt16(decimal value) => (ushort)Whole(value, 0, ushort.MaxValue, "a UInt16");
    static int Whole(decimal value, int min, int max, string said) => decimal.Truncate(value) is decimal d && d >= min && d <= max ? (int)d : throw Wrong.Range(said);
    public static TypeCode GetTypeCode(decimal value) => TypeCode.Decimal;
    public static decimal Clamp(decimal value, decimal min, decimal max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;
    public static decimal CopySign(decimal value, decimal sign) => IsNegative(value) == IsNegative(sign) ? value : -value;
    public static decimal Max(decimal x, decimal y) => x >= y ? x : y;
    public static decimal Min(decimal x, decimal y) => x < y ? x : y;
    public static int Sign(decimal value) => value > 0 ? 1 : value < 0 ? -1 : 0;
    public static decimal Abs(decimal value) => value < 0 ? -value : value;
    public static bool IsCanonical(decimal value) => (byte)(decimal.GetBits(value)[3] >> 16) is byte scale && (scale == 0 || value % (1m / Power(scale - 1)) != 0);
    static decimal Power(int n) { decimal p = 1; while (n-- > 0) p *= 10; return p; }
    public static bool IsInteger(decimal value) => value == decimal.Truncate(value);
    public static bool IsEvenInteger(decimal value) => IsInteger(value) && value % 2 == 0;
    public static bool IsOddInteger(decimal value) => IsInteger(value) && value % 2 != 0;
    public static bool IsNegative(decimal value) => decimal.GetBits(value)[3] < 0;
    public static bool IsPositive(decimal value) => decimal.GetBits(value)[3] >= 0;
    public static decimal MaxMagnitude(decimal x, decimal y) => Abs(x) is decimal a && Abs(y) is decimal b && a > b ? x : a == b ? IsNegative(x) ? y : x : y;
    public static decimal MinMagnitude(decimal x, decimal y) => Abs(x) is decimal a && Abs(y) is decimal b && a < b ? x : a == b ? IsNegative(x) ? x : y : y;
    public static decimal CreateChecked<TOther>(TOther value) where TOther : INumberBase<TOther> => Made(Into.Known<decimal, TOther>(value, 0), false);
    public static decimal CreateSaturating<TOther>(TOther value) where TOther : INumberBase<TOther> => Made(Into.Known<decimal, TOther>(value, 1), true);
    public static decimal CreateTruncating<TOther>(TOther value) where TOther : INumberBase<TOther> => Made(Into.Known<decimal, TOther>(value, 2), true);
    public static TInteger ConvertToInteger<TInteger>(decimal value) where TInteger : IBinaryInteger<TInteger> => TInteger.CreateSaturating(value);
    public static TInteger ConvertToIntegerNative<TInteger>(decimal value) where TInteger : IBinaryInteger<TInteger> => TInteger.CreateSaturating(value);

    static decimal Made(object value, bool saturate)
    {
        if (value is not (double or float)) return Convert.ToDecimal(value);
        double d = Convert.ToDouble(value);
        if (saturate) { if (d != d) return 0; if (d >= (double)decimal.MaxValue) return decimal.MaxValue; if (d <= (double)decimal.MinValue) return decimal.MinValue; }
        return value is float f ? (decimal)f : (decimal)d;
    }
}

static class System_Boolean
{
    public static readonly string TrueString = "True", FalseString = "False";

    public static TypeCode GetTypeCode(bool value) => TypeCode.Boolean;
    public static int CompareTo(bool value, object other) => other == null ? 1 : other is bool o ? value.CompareTo(o) : throw Wrong.Type("Boolean");
}

static class System_Char
{
    public static bool IsAscii(char c) => c < 128;
    public static bool IsAsciiLetterLower(char c) => c is >= 'a' and <= 'z';
    public static bool IsAsciiLetterUpper(char c) => c is >= 'A' and <= 'Z';
    public static bool IsBetween(char c, char min, char max) => (uint)(c - min) <= (uint)(max - min);
    public static TypeCode GetTypeCode(char value) => TypeCode.Char;
    public static int CompareTo(char value, object other) => other == null ? 1 : other is char o ? value - o : throw Wrong.Type("Char");
    public static char Parse(string s) => s == null ? throw new ArgumentNullException("s") : s.Length == 1 ? s[0] : throw new FormatException("String must be exactly one character long.");
    static char At(string s, int index) => s == null ? throw new ArgumentNullException("s") : (uint)index < (uint)s.Length ? s[index] : throw new ArgumentOutOfRangeException("index");
    public static bool IsControl(string s, int index) => char.IsControl(At(s, index));
    public static bool IsPunctuation(string s, int index) => char.IsPunctuation(At(s, index));
    public static bool IsSeparator(string s, int index) => char.IsSeparator(At(s, index));
    public static bool IsSymbol(string s, int index) => char.IsSymbol(At(s, index));
    public static double GetNumericValue(string s, int index) => char.GetNumericValue(At(s, index));
}

static class System_String
{
    public static object Clone(string s) => s;
    public static string Copy(string str) => str == null ? throw new ArgumentNullException("str") : new string(str.ToCharArray());
    public static string ToString(string s, IFormatProvider provider) => s;
    public static TypeCode GetTypeCode(string s) => TypeCode.String;
    public static bool Equals(string s, object other) => other is string o && string.Equals(s, o);
    public static int Compare(string a, string b, bool ignoreCase, CultureInfo culture) => string.Compare(a, b, ignoreCase);
    public static int Compare(string a, string b, CultureInfo culture, CompareOptions options) => options is CompareOptions.Ordinal ? string.CompareOrdinal(a, b)
        : options is CompareOptions.OrdinalIgnoreCase ? string.Compare(a, b, StringComparison.OrdinalIgnoreCase) : string.Compare(a, b, (options & CompareOptions.IgnoreCase) != 0);
    public static string Replace(string s, string oldValue, string newValue, bool ignoreCase, CultureInfo culture) => s.Replace(oldValue, newValue, ignoreCase ? StringComparison.CurrentCultureIgnoreCase : StringComparison.CurrentCulture);

    public static string Join(char separator, string[] value, int startIndex, int count)
    {
        Wrong.Null(value, "value");
        return string.Join(separator.ToString(), value, startIndex, count);
    }
}

static class System_Enum
{
    public static TypeCode GetTypeCode(Enum value) => Type.GetTypeCode(Enum.GetUnderlyingType(value.GetType()));
    public static string ToString(Enum value, IFormatProvider provider) => value.ToString();
    public static string ToString(Enum value, string format, IFormatProvider provider) => value.ToString(format);
    public static Array GetValuesAsUnderlyingType<TEnum>() where TEnum : struct, Enum => GetValuesAsUnderlyingType(typeof(TEnum));

    public static Array GetValuesAsUnderlyingType(Type enumType)
    {
        Wrong.Null(enumType, "enumType");
        if (!enumType.IsEnum) throw new ArgumentException("Type provided must be an Enum.", "enumType");
        Array values = Enum.GetValues(enumType);
        Type under = Enum.GetUnderlyingType(enumType);
        Array made = Array.CreateInstance(under, values.Length);
        for (int i = 0; i < made.Length; i++) made.SetValue(Convert.ChangeType(values.GetValue(i), under), i);
        return made;
    }

    public static string Format(Type enumType, object value, string format)
    {
        Wrong.Null(value, "value");
        Wrong.Null(format, "format");
        if (!enumType.IsEnum) throw new ArgumentException("Type provided must be an Enum.", "enumType");
        Type under = Enum.GetUnderlyingType(enumType), given = value.GetType();
        if (given.IsEnum ? given != enumType : given != under)
            throw new ArgumentException(given.IsEnum ? $"Object must be the same type as the enum. The type passed in was '{given}'; the enum type was '{enumType}'."
                : $"Enum underlying type and the object must be same type or object. Type passed in was '{given}'; the enum underlying type was '{under}'.");
        return ((Enum)Enum.ToObject(enumType, value)).ToString(format);
    }
}

static class System_Nullable
{
    public static int Compare<T>(T? n1, T? n2) where T : struct => n1.HasValue ? n2.HasValue ? Comparer<T>.Default.Compare(n1.GetValueOrDefault(), n2.GetValueOrDefault()) : 1 : n2.HasValue ? -1 : 0;
    public static bool Equals<T>(T? n1, T? n2) where T : struct => n1.HasValue ? n2.HasValue && EqualityComparer<T>.Default.Equals(n1.GetValueOrDefault(), n2.GetValueOrDefault()) : !n2.HasValue;
}

static class System_Index
{
    public static Index get_Start() => new Index(0);
    public static Index get_End() => new Index(0, true);
    public static bool Equals(Index index, object other) => other is Index o && Equals(index, o);
    public static bool Equals(Index index, Index other) => index.Value == other.Value && index.IsFromEnd == other.IsFromEnd;
    public static int GetHashCode(Index index) => index.IsFromEnd ? ~index.Value : index.Value;
    public static string ToString(Index index) => index.IsFromEnd ? "^" + (uint)index.Value : ((uint)index.Value).ToString();
}

static class System_Range
{
    public static bool Equals(Range range, object other) => other is Range o && Equals(range, o);
    public static bool Equals(Range range, Range other) => System_Index.Equals(range.Start, other.Start) && System_Index.Equals(range.End, other.End);
    public static int GetHashCode(Range range) => HashCode.Combine(System_Index.GetHashCode(range.Start), System_Index.GetHashCode(range.End));
    public static string ToString(Range range) => System_Index.ToString(range.Start) + ".." + System_Index.ToString(range.End);

    public static (int Offset, int Length) GetOffsetAndLength(Range range, int length)
    {
        int start = range.Start.GetOffset(length), end = range.End.GetOffset(length);
        return (uint)end > (uint)length || (uint)start > (uint)end ? throw new ArgumentOutOfRangeException("length") : (start, end - start);
    }
}

static class System_BitConverter
{
    public static byte[] GetBytes(bool value) => [value ? (byte)1 : (byte)0];
    public static byte[] GetBytes(char value) => BitConverter.GetBytes((ushort)value);
    public static char ToChar(byte[] value, int startIndex) => (char)BitConverter.ToUInt16(Room(value, startIndex, 2), startIndex);
    public static ulong ToUInt64(byte[] value, int startIndex) => (ulong)BitConverter.ToInt64(Room(value, startIndex, 8), startIndex);

    static byte[] Room(byte[] value, int startIndex, int size)
    {
        Wrong.Null(value, "value");
        if ((uint)startIndex >= (uint)value.Length) throw Wrong.Index("startIndex");
        return startIndex > value.Length - size ? throw new ArgumentException("Destination array is not long enough to copy all the items in the collection. Check array index and length.", "value") : value;
    }

    public static bool ToBoolean(byte[] value, int startIndex)
    {
        Wrong.Null(value, "value");
        if (startIndex < 0 || startIndex > value.Length - 1) throw Wrong.Index("startIndex");
        return value[startIndex] != 0;
    }

    public static string ToString(byte[] value, int startIndex) => ToString(value, startIndex, value == null ? throw new ArgumentNullException("value") : value.Length - startIndex);

    public static string ToString(byte[] value, int startIndex, int length)
    {
        Wrong.Null(value, "value");
        if (startIndex < 0 || startIndex >= value.Length && startIndex > 0) throw Wrong.Index("startIndex");
        if (length < 0) throw new ArgumentOutOfRangeException("length", "'length' must be a non-negative number.");
        if (startIndex > value.Length - length) throw new ArgumentException("Destination array is not long enough to copy all the items in the collection. Check array index and length.", "value");
        var part = new byte[length];
        Array.Copy(value, startIndex, part, 0, length);
        return BitConverter.ToString(part);
    }
}

static class System_Guid
{
    public static Guid New(uint a, ushort b, ushort c, byte d, byte e, byte f, byte g, byte h, byte i, byte j, byte k) => new Guid((int)a, (short)b, (short)c, d, e, f, g, h, i, j, k);

    public static Guid New(int a, short b, short c, byte[] d)
    {
        Wrong.Null(d, "d");
        if (d.Length != 8) throw new ArgumentException("Byte array for Guid must be exactly 8 bytes long.", "d");
        return new Guid(a, b, c, d[0], d[1], d[2], d[3], d[4], d[5], d[6], d[7]);
    }

    public static Guid New(ReadOnlySpan<byte> b) => b.Length == 16 ? new Guid(b.ToArray()) : throw new ArgumentException("Byte array for Guid must be exactly 16 bytes long.", "b");
    public static Guid New(ReadOnlySpan<byte> b, bool bigEndian)
    {
        if (b.Length != 16) throw new ArgumentException("Byte array for Guid must be exactly 16 bytes long.", "b");
        byte[] c = b.ToArray();
        if (bigEndian) (c[0], c[1], c[2], c[3], c[4], c[5], c[6], c[7]) = (c[3], c[2], c[1], c[0], c[5], c[4], c[7], c[6]);
        return new Guid(c);
    }
    public static Guid get_AllBitsSet() => new Guid(-1, -1, -1, 255, 255, 255, 255, 255, 255, 255, 255);
    public static int get_Variant(Guid guid) => guid.ToByteArray()[8] >> 4;
    public static int get_Version(Guid guid) => guid.ToByteArray()[7] >> 4;
    public static Guid CreateVersion7() => CreateVersion7(DateTimeOffset.UtcNow);

    public static Guid CreateVersion7(DateTimeOffset timestamp)
    {
        long ms = timestamp.ToUnixTimeMilliseconds();
        if (ms < 0) throw new ArgumentOutOfRangeException("timestamp", "timestamp ('" + ms + "') must be a non-negative value.");
        byte[] made = Guid.NewGuid().ToByteArray();
        made[0] = (byte)(ms >> 16); made[1] = (byte)(ms >> 24); made[2] = (byte)(ms >> 32); made[3] = (byte)(ms >> 40);
        made[4] = (byte)ms; made[5] = (byte)(ms >> 8);
        made[7] = (byte)(made[7] & 0x0F | 0x70);
        made[8] = (byte)(made[8] & 0x3F | 0x80);
        return new Guid(made);
    }

    public static Guid Parse(string input, IFormatProvider provider) => Guid.Parse(input);
    public static bool TryParse(string s, IFormatProvider provider, out Guid result) => Guid.TryParse(s, out result);

    public static Guid ParseExact(string input, string format)
    {
        Wrong.Null(input, "input");
        Wrong.Null(format, "format");
        if (format.Length != 1 || "NDBPXndbpx".IndexOf(format[0]) < 0) throw new FormatException("Format string can be only \"D\", \"d\", \"N\", \"n\", \"P\", \"p\", \"B\", \"b\", \"X\" or \"x\".");
        input = input.Trim();
        char kind = char.ToUpperInvariant(format[0]);
        char open = input.Length > 0 ? input[0] : ' ';
        bool right = kind switch
        {
            'N' => input.Length == 32 ? true : throw new FormatException("Guid should contain 32 digits with 4 dashes (xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx)."),
            'D' => input.Length == 36,
            'B' => input.Length == 38 && open == '{' ? true : throw new FormatException("Guid should contain 32 digits with 4 dashes (xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx)."),
            'P' => input.Length == 38 && open == '(' ? true : throw new FormatException("Guid should contain 32 digits with 4 dashes (xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx)."),
            _ => true,
        };
        return right ? Guid.Parse(input) : throw new FormatException("Guid should contain 32 digits with 4 dashes (xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx).");
    }

    public static byte[] ToByteArray(Guid guid, bool bigEndian)
    {
        byte[] b = guid.ToByteArray();
        if (bigEndian) (b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7]) = (b[3], b[2], b[1], b[0], b[5], b[4], b[7], b[6]);
        return b;
    }

    public static bool TryWriteBytes(Guid guid, Span<byte> destination, bool bigEndian, out int bytesWritten)
    {
        bool fits = ToByteArray(guid, bigEndian).AsSpan().TryCopyTo(destination);
        bytesWritten = fits ? 16 : 0;
        return fits;
    }

    public static bool op_LessThan(Guid left, Guid right) => left.CompareTo(right) < 0;
    public static bool op_LessThanOrEqual(Guid left, Guid right) => left.CompareTo(right) <= 0;
    public static bool op_GreaterThan(Guid left, Guid right) => left.CompareTo(right) > 0;
    public static bool op_GreaterThanOrEqual(Guid left, Guid right) => left.CompareTo(right) >= 0;
}

static class System_StringComparer
{
    public static StringComparer FromComparison(StringComparison comparisonType) => comparisonType switch
    {
        StringComparison.CurrentCulture => StringComparer.CurrentCulture,
        StringComparison.CurrentCultureIgnoreCase => StringComparer.CurrentCultureIgnoreCase,
        StringComparison.InvariantCulture => StringComparer.InvariantCulture,
        StringComparison.InvariantCultureIgnoreCase => StringComparer.InvariantCultureIgnoreCase,
        StringComparison.Ordinal => StringComparer.Ordinal,
        StringComparison.OrdinalIgnoreCase => StringComparer.OrdinalIgnoreCase,
        _ => throw new ArgumentException("The string comparison type passed in is currently not supported.", "comparisonType"),
    };

    public static StringComparer Create(CultureInfo culture, bool ignoreCase) => culture == null ? throw new ArgumentNullException("culture") : ignoreCase ? StringComparer.CurrentCultureIgnoreCase : StringComparer.CurrentCulture;
    public static StringComparer Create(CultureInfo culture, CompareOptions options) => options == CompareOptions.Ordinal ? StringComparer.Ordinal
        : options == CompareOptions.OrdinalIgnoreCase ? StringComparer.OrdinalIgnoreCase : Create(culture, (options & CompareOptions.IgnoreCase) != 0);
}

static class System_Buffer
{
    public static byte GetByte(Array array, int index) => At(array, index, null);
    public static void SetByte(Array array, int index, byte value) => At(array, index, [value]);

    static byte At(Array array, int index, byte[] set)
    {
        Wrong.Null(array, "array");
        if ((uint)index >= (uint)Buffer.ByteLength(array)) throw new ArgumentOutOfRangeException("index");
        if (set != null) Buffer.BlockCopy(set, 0, array, index, 1);
        var one = new byte[1];
        Buffer.BlockCopy(array, index, one, 0, 1);
        return one[0];
    }
}

static partial class System_Convert
{
    public static readonly object DBNull = System.DBNull.Value;

    public static TypeCode GetTypeCode(object value) => value == null ? TypeCode.Empty : value is IConvertible c ? c.GetTypeCode() : TypeCode.Object;
    public static string ToBase64String(ReadOnlySpan<byte> bytes, Base64FormattingOptions options) => ToBase64String(bytes.ToArray(), options);

    static bool Put(string text, Span<char> chars, out int charsWritten)
    {
        bool fits = text.AsSpan().TryCopyTo(chars);
        charsWritten = fits ? text.Length : 0;
        return fits;
    }

    static bool Put(string text, Span<byte> chars, out int bytesWritten)
    {
        bool fits = Encoding.ASCII.GetBytes(text).AsSpan().TryCopyTo(chars);
        bytesWritten = fits ? text.Length : 0;
        return fits;
    }

    public static bool TryToBase64Chars(ReadOnlySpan<byte> bytes, Span<char> chars, out int charsWritten, Base64FormattingOptions options) => Put(ToBase64String(bytes, options), chars, out charsWritten);
    public static bool TryFromBase64String(string s, Span<byte> bytes, out int bytesWritten) => s == null ? throw new ArgumentNullException("s") : TryFromBase64Chars(s, bytes, out bytesWritten);

    public static bool TryFromBase64Chars(ReadOnlySpan<char> chars, Span<byte> bytes, out int bytesWritten)
    {
        bytesWritten = 0;
        byte[] made;
        try { made = Convert.FromBase64String(chars.ToString()); }
        catch (FormatException) { return false; }
        if (!made.AsSpan().TryCopyTo(bytes)) return false;
        bytesWritten = made.Length;
        return true;
    }

    public static string ToHexString(ReadOnlySpan<byte> bytes) => Convert.ToHexString(bytes.ToArray());
    public static string ToHexStringLower(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(bytes.ToArray());
    public static bool TryToHexString(ReadOnlySpan<byte> source, Span<char> destination, out int charsWritten) => Put(ToHexString(source), destination, out charsWritten);
    public static bool TryToHexStringLower(ReadOnlySpan<byte> source, Span<char> destination, out int charsWritten) => Put(ToHexStringLower(source), destination, out charsWritten);
    public static bool TryToHexString(ReadOnlySpan<byte> source, Span<byte> utf8Destination, out int bytesWritten) => Put(ToHexString(source), utf8Destination, out bytesWritten);
    public static bool TryToHexStringLower(ReadOnlySpan<byte> source, Span<byte> utf8Destination, out int bytesWritten) => Put(ToHexStringLower(source), utf8Destination, out bytesWritten);
    public static byte[] FromHexString(ReadOnlySpan<char> chars) => Convert.FromHexString(chars.ToString());
    public static byte[] FromHexString(ReadOnlySpan<byte> utf8Source) => Convert.FromHexString(Encoding.ASCII.GetString(utf8Source));
    public static System.Buffers.OperationStatus FromHexString(string source, Span<byte> destination, out int charsConsumed, out int bytesWritten) => FromHexString(source.AsSpan(), destination, out charsConsumed, out bytesWritten);

    public static System.Buffers.OperationStatus FromHexString(ReadOnlySpan<char> source, Span<byte> destination, out int charsConsumed, out int bytesWritten)
    {
        int n = 0;
        for (; n * 2 + 1 < source.Length; n++)
        {
            char a = source[n * 2], b = source[n * 2 + 1];
            if (!char.IsAsciiHexDigit(a) || !char.IsAsciiHexDigit(b)) { (charsConsumed, bytesWritten) = (char.IsAsciiHexDigit(a) ? n * 2 + 1 : n * 2, n); return System.Buffers.OperationStatus.InvalidData; }
            if (n == destination.Length) { (charsConsumed, bytesWritten) = (n * 2, n); return System.Buffers.OperationStatus.DestinationTooSmall; }
            destination[n] = (byte)(System_Uri.FromHex(a) << 4 | System_Uri.FromHex(b));
        }
        (charsConsumed, bytesWritten) = (n * 2, n);
        return source.Length % 2 == 0 ? System.Buffers.OperationStatus.Done : System.Buffers.OperationStatus.NeedMoreData;
    }

    public static string ToBase64String(byte[] inArray, Base64FormattingOptions options) => inArray == null ? throw new ArgumentNullException("inArray") : ToBase64String(inArray, 0, inArray.Length, options);
    public static string ToBase64String(byte[] inArray, int offset, int length) => ToBase64String(inArray, offset, length, Base64FormattingOptions.None);

    public static string ToBase64String(byte[] inArray, int offset, int length, Base64FormattingOptions options)
    {
        Wrong.Null(inArray, "inArray");
        if (length < 0) throw new ArgumentOutOfRangeException("length", "Index was out of range. Must be non-negative and less than the size of the collection.");
        if (offset < 0) throw new ArgumentOutOfRangeException("offset", "Value must be positive.");
        if (offset > inArray.Length - length) throw new ArgumentOutOfRangeException("offset", "Offset and length must refer to a position in the string.");
        if ((uint)options > 1) throw new ArgumentException("Illegal enum value: " + (int)options + ".", "options");
        var part = new byte[length];
        Array.Copy(inArray, offset, part, 0, length);
        string text = Convert.ToBase64String(part);
        if (options == Base64FormattingOptions.None) return text;
        var lines = new StringBuilder();
        for (int i = 0; i < text.Length; i += 76)
        {
            if (i > 0) lines.Append("\r\n");
            lines.Append(text, i, Math.Min(76, text.Length - i));
        }
        return lines.ToString();
    }

    public static int ToBase64CharArray(byte[] inArray, int offsetIn, int length, char[] outArray, int offsetOut) => ToBase64CharArray(inArray, offsetIn, length, outArray, offsetOut, Base64FormattingOptions.None);

    public static int ToBase64CharArray(byte[] inArray, int offsetIn, int length, char[] outArray, int offsetOut, Base64FormattingOptions options)
    {
        Wrong.Null(outArray, "outArray");
        string text = ToBase64String(inArray, offsetIn, length, options);
        if (offsetOut < 0 || offsetOut > outArray.Length - text.Length) throw new ArgumentOutOfRangeException("offsetOut", "Either offset did not refer to a position in the string, or there is an insufficient length of destination character array.");
        text.CopyTo(0, outArray, offsetOut, text.Length);
        return text.Length;
    }

    public static byte[] FromBase64CharArray(char[] inArray, int offset, int length)
    {
        Wrong.Null(inArray, "inArray");
        if (length < 0) throw new ArgumentOutOfRangeException("length", "Index was out of range. Must be non-negative and less than the size of the collection.");
        if (offset < 0) throw new ArgumentOutOfRangeException("offset", "Value must be positive.");
        if (offset > inArray.Length - length) throw new ArgumentOutOfRangeException("offset", "Offset and length must refer to a position in the string.");
        return Convert.FromBase64String(new string(inArray, offset, length));
    }
}

static class System_Reflection_ConstructorInfo
{
    public static readonly string ConstructorName = ".ctor", TypeConstructorName = ".cctor";
}
