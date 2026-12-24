using System;
using System.Numerics;

namespace RustBCL.Members;

/// <summary>What .NET says when it says no.</summary>
static class Wrong
{
    public static Exception Order<T>(T min, T max) => new ArgumentException("'" + min + "' cannot be greater than " + max + ".");
    public static Exception Negative() => new ArgumentOutOfRangeException("value", "Non-negative number required.");
    public static Exception Negated() => new OverflowException("Negating the minimum value of a twos complement number is invalid.");
    public static Exception Type(string name) => new ArgumentException("Object must be of type " + name + ".");
    public static Exception Cast(string from, string to) => new InvalidCastException("Invalid cast from '" + from + "' to '" + to + "'.");
    public static Exception Range(string said) => new OverflowException("Value was either too large or too small for " + said + ".");
    public static Exception Index(string name = "index") => new ArgumentOutOfRangeException(name, "Index was out of range. Must be non-negative and less than the size of the collection.");
    public static Exception Start(string name = "startIndex") => new ArgumentOutOfRangeException(name, "Index was out of range. Must be non-negative and less than or equal to the size of the collection.");
    public static Exception Count(string name = "count") => new ArgumentOutOfRangeException(name, "Count must be positive and count must refer to a location within the string/array/collection.");
    public static Exception Below(string name) => new ArgumentOutOfRangeException(name, "Non-negative number required.");
    public static Exception Lengths() => new ArgumentException("Offset and length were out of bounds for the array or count is greater than the number of elements from index to the end of the source collection.");
    public static Exception Room() => new ArgumentException("Destination array is not long enough to copy all the items in the collection. Check array index and length.");
    public static Exception Here() => new PlatformNotSupportedException("Operation is not supported on this platform.");

    public static void Null(object value, string name)
    {
        if (value == null) throw new ArgumentNullException(name);
    }

    /// <summary>The checks CopyTo makes.</summary>
    public static void Copy(Array array, int index, int count, string at = "arrayIndex")
    {
        Null(array, "array");
        if (index < 0) throw Below(at);
        if (array.Length - index < count) throw Room();
    }
}

/// <summary>Its members may ask a number of any type, a program's own among them, what it is as another.</summary>
interface IAsk<TSelf> : INumberBase<TSelf> where TSelf : INumberBase<TSelf>
{
    internal static TTo Ask<TTo, TFrom>(TFrom value, int how) where TTo : INumberBase<TTo> where TFrom : INumberBase<TFrom> =>
        (how == 0 ? TFrom.TryConvertToChecked(value, out TTo r) : how == 1 ? TFrom.TryConvertToSaturating(value, out r) : TFrom.TryConvertToTruncating(value, out r))
            ? r : throw new NotSupportedException("Specified method is not supported.");
}

/// <summary>Any number into an integer, for CreateChecked and its two companions (0, 1 and 2).</summary>
static class Into
{
    /// <summary>RustBCL.Types asks through this one, by name.</summary>
    internal static TTo Ask<TTo, TFrom>(TFrom value, int how) where TTo : INumberBase<TTo> where TFrom : INumberBase<TFrom> => IAsk<int>.Ask<TTo, TFrom>(value, how);

    /// <summary>A number of a type C# has a word for: the value, or what its type says it is as a TTo.</summary>
    public static object Known<TTo, TFrom>(TFrom value, int how) where TTo : INumberBase<TTo> where TFrom : INumberBase<TFrom>
    {
        object o = value;
        return Plain(o) ? o : Ask<TTo, TFrom>(value, how);
    }

    static bool Plain(object o) => o.GetType().IsPrimitive || o is decimal;

    public static long Signed<TTo, T>(T value, long min, long max, int how) where TTo : INumberBase<TTo> where T : INumberBase<T>
    {
        object o = Known<TTo, T>(value, how);
        switch (o)
        {
            case double d: d = Math.Truncate(d); return d >= min && d < -(double)min ? (long)d : how == 0 ? throw Over() : d != d ? 0 : d < 0 ? min : max;
            case float f: return Signed<TTo, double>(f, min, max, how);
            case decimal m: m = decimal.Truncate(m); return m >= min && m <= max ? (long)m : how == 0 ? throw Over() : m < 0 ? min : max;
            case ulong or nuint when Bits(o) > long.MaxValue: return how == 0 ? throw Over() : how == 1 ? max : unchecked((long)Bits(o));
        }
        long n = Whole(o);
        return how == 2 || n >= min && n <= max ? n : how == 0 ? throw Over() : n < 0 ? min : max;
    }

    public static ulong Unsigned<TTo, T>(T value, ulong max, int how) where TTo : INumberBase<TTo> where T : INumberBase<T>
    {
        object o = Known<TTo, T>(value, how);
        switch (o)
        {
            case double d: return d > -1 && d < (max == ulong.MaxValue ? 18446744073709551616.0 : max + 1.0) ? (ulong)d : how == 0 ? throw Over() : d > 0 ? max : 0;
            case float f: return Unsigned<TTo, double>(f, max, how);
            case decimal m: m = decimal.Truncate(m); return m >= 0 && m <= max ? (ulong)m : how == 0 ? throw Over() : m < 0 ? 0 : max;
            case ulong or nuint: ulong u = Bits(o); return how == 2 || u <= max ? u : how == 0 ? throw Over() : max;
        }
        long n = Whole(o);
        return how == 2 || n >= 0 && (ulong)n <= max ? unchecked((ulong)n) : how == 0 ? throw Over() : n < 0 ? 0 : max;
    }

    public static double Real<TTo, T>(T value, int how) where TTo : INumberBase<TTo> where T : INumberBase<T>
    {
        object o = Known<TTo, T>(value, how);
        return o switch
        {
            double d => d,
            float f => f,
            decimal m => typeof(TTo) == typeof(float) ? (float)m : (double)m,
            ulong u => typeof(TTo) == typeof(float) ? (float)u : u,
            nuint p => typeof(TTo) == typeof(float) ? (float)(ulong)p : (double)(ulong)p,
            long n => typeof(TTo) == typeof(float) ? (float)n : n,
            nint n => typeof(TTo) == typeof(float) ? (float)(long)n : (long)n,
            _ => Whole(o),
        };
    }

    static ulong Bits(object o) => o is ulong u ? u : (ulong)(nuint)o;

    static long Whole(object o) => o switch
    {
        int i => i,
        long l => l,
        byte b => b,
        sbyte s => s,
        short s => s,
        ushort u => u,
        uint u => u,
        char c => c,
        nint n => n,
        ulong u => (long)u,
        nuint u => (long)(ulong)u,
        _ => throw new NotSupportedException("Specified method is not supported."),
    };

    static Exception Over() => new OverflowException("Arithmetic operation resulted in an overflow.");
}

/// <summary>What Math has no function for.</summary>
static class Reals
{
    public static int ToInt32(double value)
    {
        if (value >= 0 && value < 2147483647.5)
        {
            int n = (int)value;
            double rest = value - n;
            return rest > 0.5 || rest == 0.5 && (n & 1) != 0 ? n + 1 : n;
        }
        if (value < 0 && value >= -2147483648.5)
        {
            int n = (int)value;
            double rest = value - n;
            return rest < -0.5 || rest == -0.5 && (n & 1) != 0 ? n - 1 : n;
        }
        throw Wrong.Range("an Int32");
    }

    public static decimal Fit(decimal value, decimal min, decimal max, string said) => decimal.Round(value, 0) is decimal d && d >= min && d <= max ? d : throw Wrong.Range(said);

    public static double Hypot(double x, double y)
    {
        if (double.IsInfinity(x) || double.IsInfinity(y)) return double.PositiveInfinity;
        if (x != x || y != y) return double.NaN;
        x = Math.Abs(x);
        y = Math.Abs(y);
        if (x < y) (x, y) = (y, x);
        if (y == 0 || x / y > 9007199254740992) return x + y;
        double scale = 1;
        if (x > 3.273390607896142E+150) (x, y, scale) = (x * 2.409919865102884E-181, y * 2.409919865102884E-181, 4.149515568880993E+180);
        else if (y < 3.0549363634996047E-151) (x, y, scale) = (x * 4.149515568880993E+180, y * 4.149515568880993E+180, 2.409919865102884E-181);
        double xx = x * x, yy = y * y, sum = xx + yy;
        double left = xx - sum + yy + Math.FusedMultiplyAdd(x, x, -xx) + Math.FusedMultiplyAdd(y, y, -yy);
        double root = Math.Sqrt(sum);
        return (root - (Math.FusedMultiplyAdd(root, root, -sum) - left) / (root + root)) * scale;
    }

    public static double Root(double x, int n)
    {
        if (n == 0 || x != x) return double.NaN;
        bool odd = (n & 1) != 0;
        if (x < 0 && !odd) return double.NaN;
        double size = Math.Abs(x);
        double root = size == 0 ? n > 0 ? 0 : double.PositiveInfinity : double.IsInfinity(size) ? n > 0 ? size : 0 : Math.Pow(size, 1.0 / n);
        return odd ? Math.CopySign(root, x) : root;
    }

    public static double SinPi(double x)
    {
        if (!double.IsFinite(x)) return double.NaN;
        double a = Math.Abs(x), sign = x > 0 ? 1 : -1;
        if (a >= 4503599627370496) return x > 0 ? 0 : -0.0;
        if (a <= 0.25) return a >= 0.0001220703125 ? Math.Sin(x * Math.PI) : a >= 7.450580596923828E-09 ? x * Math.PI - x * x * x * (Math.PI * Math.PI * Math.PI / 6) : x * Math.PI;
        long whole = (long)a;
        double rest = a - whole;
        if ((whole & 1) != 0) sign = -sign;
        return rest == 0 ? x > 0 ? 0 : -0.0
            : rest <= 0.25 ? sign * Math.Sin(rest * Math.PI)
            : rest <= 0.5 ? rest == 0.5 ? sign : sign * Math.Cos((0.5 - rest) * Math.PI)
            : rest <= 0.75 ? sign * Math.Cos((rest - 0.5) * Math.PI)
            : sign * Math.Sin((1 - rest) * Math.PI);
    }

    public static double CosPi(double x)
    {
        if (!double.IsFinite(x)) return double.NaN;
        double a = Math.Abs(x);
        if (a >= 9007199254740992) return 1;
        if (a >= 4503599627370496) return ((long)a & 1) != 0 ? -1 : 1;
        if (a <= 0.25) return a >= 7.450580596923828E-09 ? Math.Cos(x * Math.PI) : 1;
        long whole = (long)a;
        double rest = a - whole, sign = (whole & 1) != 0 ? -1 : 1;
        return rest <= 0.25 ? rest == 0 ? sign : sign * Math.Cos(rest * Math.PI)
            : rest <= 0.5 ? rest == 0.5 ? 0 : sign * Math.Sin((0.5 - rest) * Math.PI)
            : rest <= 0.75 ? -sign * Math.Sin((rest - 0.5) * Math.PI)
            : -sign * Math.Cos((1 - rest) * Math.PI);
    }
}
