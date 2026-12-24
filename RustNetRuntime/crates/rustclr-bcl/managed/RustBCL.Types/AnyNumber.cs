using System;
using System.Globalization;
using System.Numerics;
using System.Reflection;

namespace RustBCL.Further
{
    /// <summary>
    /// What a number of one type says it is as another: `RustBCL.Members.Into.Ask`,
    /// found by name. Only an interface that extends INumberBase may ask, and one
    /// here would shape this assembly by the one that has INumberBase, which is
    /// shaped by enumerations of this one.
    /// </summary>
    static class Asked
    {
        public static MethodInfo Method(Type to, Type from) =>
            Type.GetType("RustBCL.Members.Into").GetMethod("Ask", BindingFlags.Static | BindingFlags.NonPublic).MakeGenericMethod(to, from);
    }

    static class Asked<TTo, TFrom>
    {
        public static readonly Func<TFrom, int, TTo> Ask = Asked.Method(typeof(TTo), typeof(TFrom)).CreateDelegate<Func<TFrom, int, TTo>>();
    }

    /// <summary>
    /// What a number of the framework answers a member of <c>INumber&lt;T&gt;</c> and its
    /// family with, when neither the type nor a native does. The type is the
    /// first type argument.
    /// </summary>
    static class AnyNumber
    {
        public static T get_AdditiveIdentity<T>() where T : INumberBase<T> => T.Zero;
        public static T get_MultiplicativeIdentity<T>() where T : INumberBase<T> => T.One;
        public static T get_NegativeOne<T>() where T : INumberBase<T> => -T.One;
        public static int get_Radix<T>() => typeof(T) == typeof(decimal) ? 10 : 2;
        public static T get_AllBitsSet<T>() where T : IBinaryInteger<T> => ~T.Zero;

        public static T op_UnaryPlus<T>(T value) => value;
        public static T op_Increment<T>(T value) where T : INumberBase<T> => value + T.One;
        public static T op_Decrement<T>(T value) where T : INumberBase<T> => value - T.One;
        public static T op_CheckedIncrement<T>(T value) where T : INumberBase<T> => checked(value + T.One);
        public static T op_CheckedDecrement<T>(T value) where T : INumberBase<T> => checked(value - T.One);
        // These have no other kind for a type that does not wrap.
        public static T op_CheckedAddition<T>(T left, T right) where T : INumberBase<T> => unchecked(left + right);
        public static T op_CheckedSubtraction<T>(T left, T right) where T : INumberBase<T> => unchecked(left - right);
        public static T op_CheckedMultiply<T>(T left, T right) where T : INumberBase<T> => unchecked(left * right);
        public static T op_CheckedDivision<T>(T left, T right) where T : INumberBase<T> => unchecked(left / right);
        public static T op_CheckedUnaryNegation<T>(T value) where T : INumberBase<T> => unchecked(-value);

        public static bool IsCanonical<T>(T value) => true;
        public static bool IsComplexNumber<T>(T value) => false;
        public static bool IsImaginaryNumber<T>(T value) => false;
        public static bool IsRealNumber<T>(T value) => true;
        public static bool IsFinite<T>(T value) => true;
        public static bool IsInfinity<T>(T value) => false;
        public static bool IsNaN<T>(T value) => false;
        public static bool IsNegativeInfinity<T>(T value) => false;
        public static bool IsPositiveInfinity<T>(T value) => false;
        public static bool IsSubnormal<T>(T value) => false;
        public static bool IsNormal<T>(T value) where T : INumberBase<T> => value != T.Zero;
        public static bool IsZero<T>(T value) where T : INumberBase<T> => value == T.Zero;
        public static bool IsInteger<T>(T value) => true;
        public static bool IsNegative<T>(T value) where T : INumber<T> => value < T.Zero;
        public static bool IsPositive<T>(T value) where T : INumber<T> => value >= T.Zero;
        public static bool IsEvenInteger<T>(T value) where T : IBinaryInteger<T> => (value & T.One) == T.Zero;
        public static bool IsOddInteger<T>(T value) where T : IBinaryInteger<T> => (value & T.One) != T.Zero;
        public static bool IsPow2<T>(T value) where T : IBinaryInteger<T> => value > T.Zero && (value & value - T.One) == T.Zero;

        public static T Abs<T>(T value) where T : INumber<T> => value < T.Zero ? checked(-value) : value;
        public static int Sign<T>(T value) where T : INumber<T> => value < T.Zero ? -1 : value == T.Zero ? 0 : 1;
        public static T Max<T>(T x, T y) where T : INumber<T> => x < y ? y : x;
        public static T Min<T>(T x, T y) where T : INumber<T> => y < x ? y : x;
        public static T MaxNumber<T>(T x, T y) where T : INumber<T> => T.Max(x, y);
        public static T MinNumber<T>(T x, T y) where T : INumber<T> => T.Min(x, y);

        // Compared as negative numbers, of which there is one more.
        static T Below<T>(T value) where T : INumber<T> => value > T.Zero ? -value : value;

        public static T MaxMagnitude<T>(T x, T y) where T : INumber<T>
        {
            if (!T.IsNegative(x) && !T.IsNegative(y)) return T.Max(x, y);
            T a = Below(x), b = Below(y);
            return a < b || a == b && T.IsPositive(x) ? x : y;
        }

        public static T MinMagnitude<T>(T x, T y) where T : INumber<T>
        {
            if (!T.IsNegative(x) && !T.IsNegative(y)) return T.Min(x, y);
            T a = Below(x), b = Below(y);
            return a > b || a == b && T.IsNegative(x) ? x : y;
        }

        public static T MaxMagnitudeNumber<T>(T x, T y) where T : INumberBase<T> => T.MaxMagnitude(x, y);
        public static T MinMagnitudeNumber<T>(T x, T y) where T : INumberBase<T> => T.MinMagnitude(x, y);
        public static T MultiplyAddEstimate<T>(T left, T right, T addend) where T : INumberBase<T> => left * right + addend;

        public static T CopySign<T>(T value, T sign) where T : INumber<T>
        {
            if (T.IsNegative(value) == T.IsNegative(sign) || get_IsUnsigned<T>()) return value;
            T other = unchecked(-value);
            if (T.IsNegative(value) && T.IsNegative(other)) throw new OverflowException("Negating the minimum value of a twos complement number is invalid.");
            return other;
        }

        static bool get_IsUnsigned<T>() where T : INumberBase<T> => T.IsPositive(unchecked(T.Zero - T.One));

        public static T CreateChecked<T, TOther>(TOther value) where T : INumberBase<T> where TOther : INumberBase<TOther> => Cast.To<T, TOther>(value, 0);
        public static T CreateSaturating<T, TOther>(TOther value) where T : INumberBase<T> where TOther : INumberBase<TOther> => Cast.To<T, TOther>(value, 1);
        public static T CreateTruncating<T, TOther>(TOther value) where T : INumberBase<T> where TOther : INumberBase<TOther> => Cast.To<T, TOther>(value, 2);

        public static bool TryConvertFromChecked<T, TOther>(TOther value, out T result) where T : INumberBase<T> where TOther : INumberBase<TOther> => Cast.Try(value, 0, out result);
        public static bool TryConvertFromSaturating<T, TOther>(TOther value, out T result) where T : INumberBase<T> where TOther : INumberBase<TOther> => Cast.Try(value, 1, out result);
        public static bool TryConvertFromTruncating<T, TOther>(TOther value, out T result) where T : INumberBase<T> where TOther : INumberBase<TOther> => Cast.Try(value, 2, out result);
        public static bool TryConvertToChecked<T, TOther>(T value, out TOther result) where T : INumberBase<T> where TOther : INumberBase<TOther> => Cast.Try(value, 0, out result);
        public static bool TryConvertToSaturating<T, TOther>(T value, out TOther result) where T : INumberBase<T> where TOther : INumberBase<TOther> => Cast.Try(value, 1, out result);
        public static bool TryConvertToTruncating<T, TOther>(T value, out TOther result) where T : INumberBase<T> where TOther : INumberBase<TOther> => Cast.Try(value, 2, out result);

        // Text.
        public static T Parse<T>(string s, NumberStyles style, IFormatProvider provider) where T : INumberBase<T> => T.Parse(s.AsSpan(), style, provider);
        public static T Parse<T>(string s, IFormatProvider provider) where T : INumberBase<T> => T.Parse(s, Cast.Style<T>(), provider);
        public static T Parse<T>(ReadOnlySpan<char> s, NumberStyles style, IFormatProvider provider) where T : INumberBase<T> => T.Parse(s.ToString(), style, provider);
        public static T Parse<T>(ReadOnlySpan<char> s, IFormatProvider provider) where T : INumberBase<T> => T.Parse(s.ToString(), Cast.Style<T>(), provider);
        public static T Parse<T>(ReadOnlySpan<byte> s, NumberStyles style, IFormatProvider provider) where T : INumberBase<T> => T.Parse(Put.Text(s), style, provider);
        public static T Parse<T>(ReadOnlySpan<byte> s, IFormatProvider provider) where T : INumberBase<T> => T.Parse(Put.Text(s), Cast.Style<T>(), provider);
        public static bool TryParse<T>(string s, IFormatProvider provider, out T result) where T : INumberBase<T> => T.TryParse(s, Cast.Style<T>(), provider, out result);
        public static bool TryParse<T>(ReadOnlySpan<char> s, NumberStyles style, IFormatProvider provider, out T result) where T : INumberBase<T> => T.TryParse(s.ToString(), style, provider, out result);
        public static bool TryParse<T>(ReadOnlySpan<char> s, IFormatProvider provider, out T result) where T : INumberBase<T> => T.TryParse(s.ToString(), Cast.Style<T>(), provider, out result);
        public static bool TryParse<T>(ReadOnlySpan<byte> s, NumberStyles style, IFormatProvider provider, out T result) where T : INumberBase<T> => T.TryParse(Put.Text(s), style, provider, out result);
        public static bool TryParse<T>(ReadOnlySpan<byte> s, IFormatProvider provider, out T result) where T : INumberBase<T> => T.TryParse(Put.Text(s), Cast.Style<T>(), provider, out result);

        // Integers as bits.
        public static (T Quotient, T Remainder) DivRem<T>(T left, T right) where T : IBinaryInteger<T> { T q = left / right; return (q, left - q * right); }

        public static T RotateLeft<T>(T value, int rotateAmount) where T : IBinaryInteger<T>
        {
            int bits = Cast.Size(typeof(T)) * 8, n = rotateAmount & bits - 1;
            return n == 0 ? value : value << n | value >>> bits - n;
        }

        public static T RotateRight<T>(T value, int rotateAmount) where T : IBinaryInteger<T> => RotateLeft(value, -rotateAmount);

        public static int GetByteCount<T>(T value) => Cast.Size(typeof(T));

        public static int GetShortestBitLength<T>(T value) where T : IBinaryInteger<T>
        {
            int bits = Cast.Size(typeof(T)) * 8;
            int free = (int)Cast.Whole(T.LeadingZeroCount(T.IsNegative(value) ? ~value : value));
            return T.IsNegative(value) ? bits + 1 - free : bits - free;
        }

        public static bool TryReadBigEndian<T>(ReadOnlySpan<byte> source, bool isUnsigned, out T value) => Read(new BigInteger(source, isUnsigned, true), out value);
        public static bool TryReadLittleEndian<T>(ReadOnlySpan<byte> source, bool isUnsigned, out T value) => Read(new BigInteger(source, isUnsigned, false), out value);

        static bool Read<T>(BigInteger n, out T value)
        {
            bool fits = Cast.Fits(typeof(T), n);
            value = fits ? (T)Cast.Made(typeof(T), n, 0) : default;
            return fits;
        }

        public static bool TryWriteBigEndian<T>(T value, Span<byte> destination, out int bytesWritten) => Write(value, destination, true, out bytesWritten);
        public static bool TryWriteLittleEndian<T>(T value, Span<byte> destination, out int bytesWritten) => Write(value, destination, false, out bytesWritten);

        static bool Write<T>(T value, Span<byte> to, bool big, out int written)
        {
            int size = value is BigInteger whole ? System_Numerics_BigInteger.GetByteCount(whole) : Cast.Size(typeof(T));
            written = 0;
            if (to.Length < size) return false;
            BigInteger n = Cast.Whole(value);
            byte[] bytes = n.ToByteArray();
            byte fill = n.Sign < 0 ? (byte)255 : (byte)0;
            for (int i = 0; i < size; i++) to[big ? size - 1 - i : i] = i < bytes.Length ? bytes[i] : fill;
            written = size;
            return true;
        }

        // The parts of a floating-point number.
        public static int GetExponentByteCount<T>(T value) => Cast.Parts(value).ExponentBytes;
        public static int GetExponentShortestBitLength<T>(T value) { int e = Cast.Parts(value).Exponent; return e >= 0 ? 32 - BitOperations.LeadingZeroCount((uint)e) : 33 - BitOperations.LeadingZeroCount((uint)~e); }
        public static int GetSignificandByteCount<T>(T value) => Cast.Parts(value).SignificandBytes;
        public static int GetSignificandBitLength<T>(T value) => Cast.Parts(value).SignificandBits;
        public static bool TryWriteExponentBigEndian<T>(T value, Span<byte> destination, out int bytesWritten) => Exponent(value, destination, true, out bytesWritten);
        public static bool TryWriteExponentLittleEndian<T>(T value, Span<byte> destination, out int bytesWritten) => Exponent(value, destination, false, out bytesWritten);
        public static bool TryWriteSignificandBigEndian<T>(T value, Span<byte> destination, out int bytesWritten) => Significand(value, destination, true, out bytesWritten);
        public static bool TryWriteSignificandLittleEndian<T>(T value, Span<byte> destination, out int bytesWritten) => Significand(value, destination, false, out bytesWritten);

        static bool Exponent<T>(T value, Span<byte> to, bool big, out int written)
        {
            var p = Cast.Parts(value);
            written = 0;
            if (to.Length < p.ExponentBytes) return false;
            for (int i = 0; i < p.ExponentBytes; i++) to[big ? p.ExponentBytes - 1 - i : i] = (byte)(p.Exponent >> 8 * i);
            written = p.ExponentBytes;
            return true;
        }

        static bool Significand<T>(T value, Span<byte> to, bool big, out int written)
        {
            var p = Cast.Parts(value);
            written = 0;
            if (to.Length < p.SignificandBytes) return false;
            for (int i = 0; i < p.SignificandBytes; i++) to[big ? p.SignificandBytes - 1 - i : i] = (byte)(ulong)(p.Significand >> 8 * i);
            written = p.SignificandBytes;
            return true;
        }

        public static TInteger ConvertToInteger<T, TInteger>(T value) where T : INumberBase<T> where TInteger : INumberBase<TInteger> => Cast.To<TInteger, T>(value, 1);
        public static TInteger ConvertToIntegerNative<T, TInteger>(T value) where T : INumberBase<T> where TInteger : INumberBase<TInteger> => Cast.To<TInteger, T>(value, 1);
        public static T Truncate<T>(T x) where T : IFloatingPoint<T> => T.Round(x, 0, MidpointRounding.ToZero);
        public static T Ceiling<T>(T x) where T : IFloatingPoint<T> => T.Round(x, 0, MidpointRounding.ToPositiveInfinity);
        public static T Floor<T>(T x) where T : IFloatingPoint<T> => T.Round(x, 0, MidpointRounding.ToNegativeInfinity);
    }

    /// <summary>One number type to another.</summary>
    static class Cast
    {
        static OverflowException Over() => new OverflowException("Arithmetic operation resulted in an overflow.");

        public static int Size(Type t) =>
            t == typeof(sbyte) || t == typeof(byte) ? 1
            : t == typeof(short) || t == typeof(ushort) || t == typeof(char) || t == typeof(Half) ? 2
            : t == typeof(int) || t == typeof(uint) || t == typeof(float) ? 4
            : t == typeof(Int128) || t == typeof(UInt128) || t == typeof(decimal) ? 16 : 8;

        static bool Unsigned(Type t) => t == typeof(byte) || t == typeof(ushort) || t == typeof(char) || t == typeof(uint) || t == typeof(ulong) || t == typeof(nuint) || t == typeof(UInt128);

        static bool Known(Type t) => t.IsPrimitive && t != typeof(bool) || t == typeof(decimal) || t == typeof(Half) || t == typeof(Int128) || t == typeof(UInt128) || t == typeof(BigInteger) || t == typeof(Complex);

        public static NumberStyles Style<T>() =>
            typeof(T) == typeof(decimal) ? NumberStyles.Number
            : typeof(T) == typeof(float) || typeof(T) == typeof(double) || typeof(T) == typeof(Half) ? NumberStyles.Float | NumberStyles.AllowThousands
            : NumberStyles.Integer;

        static BigInteger Highest(Type t) => (BigInteger.One << Size(t) * 8 - (Unsigned(t) ? 0 : 1)) - 1;
        static BigInteger Lowest(Type t) => Unsigned(t) ? BigInteger.Zero : -(BigInteger.One << Size(t) * 8 - 1);
        public static bool Fits(Type t, BigInteger n) => t == typeof(BigInteger) || n <= Highest(t) && n >= Lowest(t);

        /// <summary>An integer of any type.</summary>
        public static BigInteger Whole(object value) => value switch
        {
            int v => v, long v => v, sbyte v => v, byte v => v, short v => v, ushort v => v, char v => (ushort)v, uint v => v, ulong v => v,
            nint v => (long)v, nuint v => (ulong)v, BigInteger v => v,
            Int128 v => new BigInteger((long)(v >> 64)) * (BigInteger.One << 64) + (ulong)v,
            UInt128 v => new BigInteger((ulong)(v >> 64)) * (BigInteger.One << 64) + (ulong)v,
            _ => throw new NotSupportedException("Specified method is not supported."),
        };

        /// <summary>The low bits of an integer as a <paramref name="t"/>.</summary>
        public static object Low(Type t, BigInteger n)
        {
            if (t == typeof(BigInteger)) return n;
            BigInteger all = (BigInteger.One << 64) - 1;
            ulong low = (ulong)(n & all);
            if (t == typeof(int)) return unchecked((int)low);
            if (t == typeof(long)) return unchecked((long)low);
            if (t == typeof(byte)) return unchecked((byte)low);
            if (t == typeof(uint)) return unchecked((uint)low);
            if (t == typeof(ulong)) return low;
            if (t == typeof(short)) return unchecked((short)low);
            if (t == typeof(ushort)) return unchecked((ushort)low);
            if (t == typeof(char)) return unchecked((char)low);
            if (t == typeof(sbyte)) return unchecked((sbyte)low);
            if (t == typeof(nint)) return unchecked((nint)low);
            if (t == typeof(nuint)) return unchecked((nuint)low);
            ulong high = (ulong)(n >> 64 & all);
            if (t == typeof(Int128)) return new Int128(high, low);
            if (t == typeof(UInt128)) return new UInt128(high, low);
            throw new NotSupportedException("Specified method is not supported.");
        }

        static string Name(Type t) => t == typeof(nint) ? "an Int64" : t == typeof(nuint) ? "a UInt64" : (Unsigned(t) ? "a " : "an ") + t.Name;

        /// <summary>A whole number as a <paramref name="t"/>; <paramref name="from"/> says it was a BigInteger, which has words of its own.</summary>
        static object Integer(Type t, BigInteger n, int how, bool from = false)
        {
            if (Fits(t, n) || how == 2) return Low(t, n);
            if (how == 0) throw from && Size(t) >= 4 ? new OverflowException("Value was either too large or too small for " + Name(t) + ".") : from && !Fits(typeof(int), n) ? new OverflowException("Value was either too large or too small for an Int32.") : Over();
            return Low(t, n.Sign < 0 ? Lowest(t) : Highest(t));
        }

        static double Real(object value) => value switch
        {
            double v => v, float v => v, Half v => (double)v, decimal v => (double)v, int v => v, long v => v, ulong v => v, uint v => v,
            Int128 v => (double)v, UInt128 v => (double)v, _ => (double)Whole(value),
        };

        static object Money(object value, int how)
        {
            const double Edge = 79228162514264337593543950336.0;
            if (value is double or float or Half)
            {
                double d = Real(value);
                if (how != 0)
                {
                    if (d >= Edge) return decimal.MaxValue;
                    if (d <= -Edge) return decimal.MinValue;
                    if (double.IsNaN(d)) return 0m;
                }
                return value is double ? (decimal)d : (decimal)(float)d;
            }
            BigInteger n = Whole(value), most = (BigInteger.One << 96) - 1;
            if (n > most || n < -most)
            {
                if (how == 0) throw new OverflowException("Value was either too large or too small for a Decimal.");
                return n.Sign > 0 ? decimal.MaxValue : decimal.MinValue;
            }
            return (decimal)n;
        }

        static object Any(Type t, object value, int how)
        {
            if (value is Complex c)
            {
                if (t == typeof(Complex)) return value;
                if (how == 0 && c.Imaginary != 0) throw Over();
                value = c.Real;
            }
            if (t == typeof(double)) return Real(value);
            if (t == typeof(float)) return value is long l ? l : value is ulong u ? u : value is decimal m ? (float)m : (object)(float)Real(value);
            if (t == typeof(Half)) return (Half)Real(value);
            if (t == typeof(Complex)) return new Complex(Real(value), 0);
            if (t == typeof(decimal)) return value is decimal ? value : Money(value, how);
            if (value is decimal d) return Integer(t, new BigInteger(d), how == 0 ? 0 : 1);
            if (value is double or float or Half)
            {
                double r = Real(value);
                if (t == typeof(BigInteger))
                {
                    if (double.IsFinite(r)) return new BigInteger(r);
                    if (how != 0 && double.IsNaN(r)) return BigInteger.Zero;
                    return new BigInteger(r);
                }
                if (double.IsNaN(r)) return how == 0 ? throw Over() : Low(t, BigInteger.Zero);
                if (double.IsInfinity(r)) return how == 0 ? throw Over() : Low(t, r < 0 ? Lowest(t) : Highest(t));
                return Integer(t, new BigInteger(r), how == 0 ? 0 : 1);
            }
            return Integer(t, Whole(value), how, value is BigInteger);
        }

        public static TTo To<TTo, TFrom>(TFrom value, int how) where TTo : INumberBase<TTo> where TFrom : INumberBase<TFrom>
        {
            if (typeof(TTo) == typeof(TFrom)) return (TTo)(object)value;
            return Known(typeof(TFrom)) && Known(typeof(TTo)) ? (TTo)Any(typeof(TTo), value, how) : Asked<TTo, TFrom>.Ask(value, how);
        }

        /// <summary><see cref="To"/> for the types here, which C# does not know as numbers.</summary>
        public static object Made<TFrom>(Type t, TFrom value, int how) where TFrom : INumberBase<TFrom> =>
            Known(typeof(TFrom)) ? Any(t, value, how)
            : Asked.Method(t, typeof(TFrom)).Invoke(null, BindingFlags.DoNotWrapExceptions, null, new object[] { value, how }, null);

        public static bool Try<TTo, TFrom>(TFrom value, int how, out TTo result) where TTo : INumberBase<TTo> where TFrom : INumberBase<TFrom>
        {
            result = default;
            if (!Known(typeof(TTo)) || !Known(typeof(TFrom))) return false;
            result = To<TTo, TFrom>(value, how);
            return true;
        }

        public struct Pieces { public int Exponent, ExponentBytes, SignificandBytes, SignificandBits; public UInt128 Significand; }

        /// <summary>A floating-point number apart, as <c>IFloatingPoint</c> shows it.</summary>
        public static Pieces Parts(object value)
        {
            Pieces p = default;
            switch (value)
            {
                case double d:
                {
                    long b = BitConverter.DoubleToInt64Bits(d);
                    int e = (int)(b >> 52) & 0x7FF;
                    ulong s = (ulong)b & 0xFFFFFFFFFFFFF;
                    p.Exponent = e - 1023; p.ExponentBytes = 2; p.SignificandBytes = 8; p.SignificandBits = 53;
                    p.Significand = e == 0 ? s : s | 0x10000000000000;
                    return p;
                }
                case float f:
                {
                    int b = BitConverter.SingleToInt32Bits(f);
                    int e = b >> 23 & 0xFF;
                    uint s = (uint)b & 0x7FFFFF;
                    p.Exponent = e - 127; p.ExponentBytes = 1; p.SignificandBytes = 4; p.SignificandBits = 24;
                    p.Significand = e == 0 ? s : s | 0x800000;
                    return p;
                }
                case Half h:
                {
                    int e = h.Bits >> 10 & 31;
                    uint s = (uint)h.Bits & 1023;
                    p.Exponent = e - 15; p.ExponentBytes = 1; p.SignificandBytes = 2; p.SignificandBits = 11;
                    p.Significand = e == 0 ? s : s | 1024;
                    return p;
                }
                case decimal m:
                {
                    int[] bits = decimal.GetBits(m);
                    p.Exponent = 95 - (bits[3] >> 16 & 0xFF); p.ExponentBytes = 1; p.SignificandBytes = 12; p.SignificandBits = 96;
                    p.Significand = new UInt128((uint)bits[2], (ulong)(uint)bits[1] << 32 | (uint)bits[0]);
                    return p;
                }
            }
            throw new NotSupportedException("Specified method is not supported.");
        }
    }

    static class System_Math
    {
        internal static void ThrowMinMaxException<T>(T min, T max) => throw new ArgumentException("'" + min + "' cannot be greater than " + max + ".");
    }

    static partial class System_Decimal
    {
        public static decimal get_Zero() => 0m;
        public static decimal get_One() => 1m;
        public static decimal get_NegativeOne() => -1m;
        public static decimal get_MinValue() => decimal.MinValue;
        public static decimal get_MaxValue() => decimal.MaxValue;
        public static decimal get_E() => 2.7182818284590452353602874714m;
        public static decimal get_Pi() => 3.1415926535897932384626433833m;
        public static decimal get_Tau() => 6.2831853071795864769252867666m;
    }

    static class System_Char
    {
        static char One(ReadOnlySpan<char> s) => s.Length == 1 ? s[0] : throw new FormatException("String must be exactly one character long.");
        public static bool TryFormat(char c, Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider provider) => Put.In(c.ToString(), destination, out charsWritten);
        public static bool TryFormat(char c, Span<byte> destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider provider) => Put.In(c.ToString(), destination, out bytesWritten);
        static bool Try(ReadOnlySpan<char> s, out char result) { result = s.Length == 1 ? s[0] : default; return s.Length == 1; }
        public static char Parse(string s, NumberStyles style, IFormatProvider provider) => char.Parse(s);
        public static char Parse(string s, IFormatProvider provider) => char.Parse(s);
        public static char Parse(ReadOnlySpan<char> s, NumberStyles style, IFormatProvider provider) => One(s);
        public static char Parse(ReadOnlySpan<char> s, IFormatProvider provider) => One(s);
        public static char Parse(ReadOnlySpan<byte> s, NumberStyles style, IFormatProvider provider) => One(Put.Text(s));
        public static char Parse(ReadOnlySpan<byte> s, IFormatProvider provider) => Put.Text(s) is [char c] ? c : throw new FormatException("Input string was not in a correct format.");
        public static bool TryParse(string s, NumberStyles style, IFormatProvider provider, out char result) => Try(s, out result);
        public static bool TryParse(string s, IFormatProvider provider, out char result) => Try(s, out result);
        public static bool TryParse(ReadOnlySpan<char> s, NumberStyles style, IFormatProvider provider, out char result) => Try(s, out result);
        public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider provider, out char result) => Try(s, out result);
        public static bool TryParse(ReadOnlySpan<byte> s, NumberStyles style, IFormatProvider provider, out char result) => Try(Put.Text(s), out result);
        public static bool TryParse(ReadOnlySpan<byte> s, IFormatProvider provider, out char result) => Try(Put.Text(s), out result);
    }

    static class System_Half
    {
        public static Half get_AllBitsSet() => new Half((ushort)0xFFFF);
        public static Half op_BitwiseAnd(Half left, Half right) => new Half((ushort)(left.Bits & right.Bits));
        public static Half op_BitwiseOr(Half left, Half right) => new Half((ushort)(left.Bits | right.Bits));
        public static Half op_ExclusiveOr(Half left, Half right) => new Half((ushort)(left.Bits ^ right.Bits));
        public static Half op_OnesComplement(Half value) => new Half((ushort)~value.Bits);
    }

    static class System_Numerics_BigInteger
    {
        // It counts in words of 32 bits, as many as the number takes.
        static int Words(BigInteger value)
        {
            if (value.Sign == 0) return 1;
            var size = BigInteger.Abs(value);
            if (size <= int.MaxValue) return 1;
            int words = (int)((size.GetBitLength() + 31) / 32);
            // As a two's complement number a negative one may need another.
            return value.Sign < 0 && -value > BigInteger.One << 32 * words - 1 ? words + 1 : words;
        }

        public static BigInteger CreateChecked<TOther>(TOther value) where TOther : INumberBase<TOther> => Cast.To<BigInteger, TOther>(value, 0);
        public static BigInteger CreateSaturating<TOther>(TOther value) where TOther : INumberBase<TOther> => Cast.To<BigInteger, TOther>(value, 1);
        public static BigInteger CreateTruncating<TOther>(TOther value) where TOther : INumberBase<TOther> => Cast.To<BigInteger, TOther>(value, 2);
        // Between types of two assemblies here.
        public static BigInteger op_Explicit(Half value) => new BigInteger((double)value);
        public static BigInteger op_Implicit(Int128 value) => Cast.Whole(value);
        public static BigInteger op_Implicit(UInt128 value) => Cast.Whole(value);
        public static Half op_Explicit_Half(BigInteger value) => (Half)(double)value;
        public static Int128 op_Explicit_Int128(BigInteger value) => Cast.Fits(typeof(Int128), value) ? (Int128)Cast.Low(typeof(Int128), value) : throw new OverflowException("Value was either too large or too small for an Int128.");
        public static UInt128 op_Explicit_UInt128(BigInteger value) => Cast.Fits(typeof(UInt128), value) ? (UInt128)Cast.Low(typeof(UInt128), value) : throw new OverflowException("Value was either too large or too small for a UInt128.");
        public static int GetByteCount(BigInteger value) => 4 * Words(value);
        public static int GetShortestBitLength(BigInteger value) => value.Sign < 0 ? (int)(~value).GetBitLength() + 1 : (int)value.GetBitLength();
        public static BigInteger get_NegativeOne() => BigInteger.MinusOne;
        public static bool IsNegative(BigInteger value) => value.Sign < 0;
        public static bool IsPositive(BigInteger value) => value.Sign >= 0;
        public static bool IsPow2(BigInteger value) => value.IsPowerOfTwo;
        public static BigInteger LeadingZeroCount(BigInteger value) => value.Sign < 0 ? BigInteger.Zero : 32 * Words(value) - (int)value.GetBitLength();

        public static BigInteger TrailingZeroCount(BigInteger value)
        {
            if (value.Sign == 0) return 32;
            int n = 0;
            for (; (value & 1) == 0; n++) value >>= 1;
            return n;
        }

        public static BigInteger PopCount(BigInteger value)
        {
            int bits = 32 * Words(value), n = 0;
            for (int i = 0; i < bits; i++) if ((value >> i & 1) != 0) n++;
            return n;
        }

        public static BigInteger Log2(BigInteger value) => value.Sign < 0 ? throw new ArgumentOutOfRangeException("value", "Non-negative number required.") : value.Sign == 0 ? BigInteger.Zero : (int)value.GetBitLength() - 1;

        static BigInteger Bits(BigInteger value, int bits) => value & (BigInteger.One << bits) - 1;
        static BigInteger Signed(BigInteger value, int bits, bool negative) => negative && (value >> bits - 1 & 1) != 0 ? value - (BigInteger.One << bits) : value;

        public static BigInteger RotateLeft(BigInteger value, int rotateAmount)
        {
            int bits = 32 * Words(value), n = (rotateAmount % bits + bits) % bits;
            var u = Bits(value, bits);
            return Signed(Bits(u << n, bits) | u >> bits - n, bits, value.Sign < 0);
        }

        public static BigInteger RotateRight(BigInteger value, int rotateAmount) => RotateLeft(value, -rotateAmount);
        public static BigInteger op_UnsignedRightShift(BigInteger value, int shift)
        {
            if (value.Sign >= 0 || shift <= 0) return value >> shift;
            int bits = 32 * Words(value);
            return shift >= bits ? BigInteger.MinusOne : Bits(value, bits) >> shift;
        }

        public static BigInteger CopySign(BigInteger value, BigInteger sign) => value.Sign < 0 == sign.Sign < 0 ? value : -value;
    }
}
