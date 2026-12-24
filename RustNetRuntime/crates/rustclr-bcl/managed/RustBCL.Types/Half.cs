// Written by numbers.py. Do not edit.
using System.Globalization;

namespace System
{
    /// <summary>Sixteen bits of floating point; every operation goes through float.</summary>
    public readonly struct Half : IComparable, IComparable<Half>, IEquatable<Half>, IFormattable, ISpanFormattable, IUtf8SpanFormattable
    {
        readonly ushort bits;
        internal Half(ushort bits) { this.bits = bits; }
        internal ushort Bits => bits;

        static Half Of(int bits) => new Half((ushort)bits);
        public static Half Epsilon => Of(1);
        public static Half PositiveInfinity => Of(0x7C00);
        public static Half NegativeInfinity => Of(0xFC00);
        public static Half NaN => Of(0xFE00);
        public static Half MinValue => Of(0xFBFF);
        public static Half MaxValue => Of(0x7BFF);
        public static Half E => Of(0x4170);
        public static Half Pi => Of(0x4248);
        public static Half Tau => Of(0x4648);
        public static Half NegativeZero => Of(0x8000);
        public static Half MultiplicativeIdentity => Of(0x3C00);
        public static Half One => Of(0x3C00);
        public static Half Zero => Of(0);
        public static Half NegativeOne => Of(0xBC00);

        public static explicit operator float(Half value)
        {
            int b = value.bits, sign = (b & 0x8000) << 16, exponent = b >> 10 & 31, part = b & 1023;
            if (exponent == 31) return BitConverter.Int32BitsToSingle(sign | 0x7F800000 | part << 13);
            if (exponent == 0)
            {
                if (part == 0) return BitConverter.Int32BitsToSingle(sign);
                float small = part * 5.9604645E-08f;
                return sign == 0 ? small : -small;
            }
            return BitConverter.Int32BitsToSingle(sign | exponent + 112 << 23 | part << 13);
        }

        public static explicit operator double(Half value) => (float)value;

        public static explicit operator Half(double value)
        {
            long b = BitConverter.DoubleToInt64Bits(value);
            int sign = (int)(b >> 48) & 0x8000, exponent = (int)(b >> 52) & 0x7FF;
            long part = b & 0xFFFFFFFFFFFFF;
            if (exponent == 0x7FF) return Of(sign | 0x7C00 | (part != 0 ? 0x200 | (int)(part >> 42) : 0));
            exponent -= 1008;
            if (exponent >= 31) return Of(sign | 0x7C00);
            if (exponent < -10) return Of(sign);
            part |= 0x10000000000000;
            int drop = 42 + (exponent <= 0 ? 1 - exponent : 0);
            long kept = part >> drop, rest = part & (1L << drop) - 1, half = 1L << drop - 1;
            if (rest > half || rest == half && (kept & 1) != 0) kept++;
            // The leading one adds itself to the exponent.
            return Of(sign + (exponent <= 0 ? 0 : exponent - 1 << 10) + (int)kept);
        }

        public static explicit operator Half(float value) => (Half)(double)value;
        public static explicit operator Half(decimal value) => (Half)(double)value;
        public static explicit operator decimal(Half value) => (decimal)(float)value;
        public static implicit operator Half(byte value) => (Half)(double)value;
        public static explicit operator byte(Half value) => (byte)(float)value;
        public static explicit operator checked byte(Half value) => checked((byte)(float)value);
        public static implicit operator Half(sbyte value) => (Half)(double)value;
        public static explicit operator sbyte(Half value) => (sbyte)(float)value;
        public static explicit operator checked sbyte(Half value) => checked((sbyte)(float)value);
        public static explicit operator Half(char value) => (Half)(double)value;
        public static explicit operator char(Half value) => (char)(float)value;
        public static explicit operator checked char(Half value) => checked((char)(float)value);
        public static explicit operator Half(short value) => (Half)(double)value;
        public static explicit operator short(Half value) => (short)(float)value;
        public static explicit operator checked short(Half value) => checked((short)(float)value);
        public static explicit operator Half(int value) => (Half)(double)value;
        public static explicit operator int(Half value) => (int)(float)value;
        public static explicit operator checked int(Half value) => checked((int)(float)value);
        public static explicit operator Half(long value) => (Half)(double)value;
        public static explicit operator long(Half value) => (long)(float)value;
        public static explicit operator checked long(Half value) => checked((long)(float)value);
        public static explicit operator Half(nint value) => (Half)(double)(long)value;
        public static explicit operator nint(Half value) => (nint)(float)value;
        public static explicit operator checked nint(Half value) => checked((nint)(float)value);
        public static explicit operator Half(ushort value) => (Half)(double)value;
        public static explicit operator ushort(Half value) => (ushort)(float)value;
        public static explicit operator checked ushort(Half value) => checked((ushort)(float)value);
        public static explicit operator Half(uint value) => (Half)(double)value;
        public static explicit operator uint(Half value) => (uint)(float)value;
        public static explicit operator checked uint(Half value) => checked((uint)(float)value);
        public static explicit operator Half(ulong value) => (Half)(double)value;
        public static explicit operator ulong(Half value) => (ulong)(float)value;
        public static explicit operator checked ulong(Half value) => checked((ulong)(float)value);
        public static explicit operator Half(nuint value) => (Half)(double)(ulong)value;
        public static explicit operator nuint(Half value) => (nuint)(float)value;
        public static explicit operator checked nuint(Half value) => checked((nuint)(float)value);
        public static Half operator +(Half left, Half right) => (Half)((float)left + (float)right);
        public static Half operator -(Half left, Half right) => (Half)((float)left - (float)right);
        public static Half operator *(Half left, Half right) => (Half)((float)left * (float)right);
        public static Half operator /(Half left, Half right) => (Half)((float)left / (float)right);
        public static Half operator %(Half left, Half right) => (Half)((float)left % (float)right);
        public static bool operator ==(Half left, Half right) => (float)left == (float)right;
        public static bool operator !=(Half left, Half right) => (float)left != (float)right;
        public static bool operator <(Half left, Half right) => (float)left < (float)right;
        public static bool operator >(Half left, Half right) => (float)left > (float)right;
        public static bool operator <=(Half left, Half right) => (float)left <= (float)right;
        public static bool operator >=(Half left, Half right) => (float)left >= (float)right;
        public static Half operator +(Half value) => value;
        public static Half operator -(Half value) => Of(value.bits ^ 0x8000);
        public static Half operator ++(Half value) => (Half)((float)value + 1f);
        public static Half operator --(Half value) => (Half)((float)value - 1f);

        public static bool IsNaN(Half value) => (value.bits & 0x7FFF) > 0x7C00;
        public static bool IsInfinity(Half value) => (value.bits & 0x7FFF) == 0x7C00;
        public static bool IsFinite(Half value) => (value.bits & 0x7FFF) < 0x7C00;
        public static bool IsNegative(Half value) => (value.bits & 0x8000) != 0;
        public static bool IsPositive(Half value) => (value.bits & 0x8000) == 0;
        public static bool IsNegativeInfinity(Half value) => value.bits == 0xFC00;
        public static bool IsPositiveInfinity(Half value) => value.bits == 0x7C00;
        public static bool IsSubnormal(Half value) => (value.bits & 0x7C00) == 0 && (value.bits & 0x3FF) != 0;
        public static bool IsNormal(Half value) => IsFinite(value) && (value.bits & 0x7C00) != 0;
        public static bool IsInteger(Half value) => IsFinite(value) && MathF.Truncate((float)value) == (float)value;
        public static bool IsEvenInteger(Half value) => IsInteger(value) && (float)value % 2 == 0;
        public static bool IsOddInteger(Half value) => IsInteger(value) && (float)value % 2 != 0;
        public static bool IsRealNumber(Half value) => !IsNaN(value);
        public static bool IsPow2(Half value) => IsPositive(value) && value.bits != 0 && float.IsPow2((float)value);

        public static Half Abs(Half x) => (Half)MathF.Abs((float)x);
        public static Half Sqrt(Half x) => (Half)MathF.Sqrt((float)x);
        public static Half Cbrt(Half x) => (Half)MathF.Cbrt((float)x);
        public static Half Exp(Half x) => (Half)MathF.Exp((float)x);
        public static Half Log(Half x) => (Half)MathF.Log((float)x);
        public static Half Log2(Half x) => (Half)MathF.Log2((float)x);
        public static Half Log10(Half x) => (Half)MathF.Log10((float)x);
        public static Half Sin(Half x) => (Half)MathF.Sin((float)x);
        public static Half Cos(Half x) => (Half)MathF.Cos((float)x);
        public static Half Tan(Half x) => (Half)MathF.Tan((float)x);
        public static Half Asin(Half x) => (Half)MathF.Asin((float)x);
        public static Half Acos(Half x) => (Half)MathF.Acos((float)x);
        public static Half Atan(Half x) => (Half)MathF.Atan((float)x);
        public static Half Sinh(Half x) => (Half)MathF.Sinh((float)x);
        public static Half Cosh(Half x) => (Half)MathF.Cosh((float)x);
        public static Half Tanh(Half x) => (Half)MathF.Tanh((float)x);
        public static Half Asinh(Half x) => (Half)MathF.Asinh((float)x);
        public static Half Acosh(Half x) => (Half)MathF.Acosh((float)x);
        public static Half Atanh(Half x) => (Half)MathF.Atanh((float)x);
        public static Half Floor(Half x) => (Half)MathF.Floor((float)x);
        public static Half Ceiling(Half x) => (Half)MathF.Ceiling((float)x);
        public static Half Truncate(Half x) => (Half)MathF.Truncate((float)x);
        public static Half Exp2(Half x) => (Half)float.Exp2((float)x);
        public static Half Exp10(Half x) => (Half)float.Exp10((float)x);
        public static Half ExpM1(Half x) => (Half)float.ExpM1((float)x);
        public static Half Exp2M1(Half x) => (Half)float.Exp2M1((float)x);
        public static Half Exp10M1(Half x) => (Half)float.Exp10M1((float)x);
        public static Half LogP1(Half x) => (Half)float.LogP1((float)x);
        public static Half Log2P1(Half x) => (Half)float.Log2P1((float)x);
        public static Half Log10P1(Half x) => (Half)float.Log10P1((float)x);
        public static Half SinPi(Half x) => (Half)float.SinPi((float)x);
        public static Half CosPi(Half x) => (Half)float.CosPi((float)x);
        public static Half TanPi(Half x) => (Half)float.TanPi((float)x);
        public static Half AsinPi(Half x) => (Half)float.AsinPi((float)x);
        public static Half AcosPi(Half x) => (Half)float.AcosPi((float)x);
        public static Half AtanPi(Half x) => (Half)float.AtanPi((float)x);
        public static Half DegreesToRadians(Half x) => (Half)float.DegreesToRadians((float)x);
        public static Half RadiansToDegrees(Half x) => (Half)float.RadiansToDegrees((float)x);
        public static Half ReciprocalEstimate(Half x) => (Half)float.ReciprocalEstimate((float)x);
        public static Half ReciprocalSqrtEstimate(Half x) => (Half)float.ReciprocalSqrtEstimate((float)x);
        public static Half Pow(Half x, Half y) => (Half)MathF.Pow((float)x, (float)y);
        public static Half Atan2(Half x, Half y) => (Half)MathF.Atan2((float)x, (float)y);
        public static Half CopySign(Half x, Half y) => (Half)MathF.CopySign((float)x, (float)y);
        public static Half Max(Half x, Half y) => (Half)MathF.Max((float)x, (float)y);
        public static Half Min(Half x, Half y) => (Half)MathF.Min((float)x, (float)y);
        public static Half MaxMagnitude(Half x, Half y) => (Half)MathF.MaxMagnitude((float)x, (float)y);
        public static Half MinMagnitude(Half x, Half y) => (Half)MathF.MinMagnitude((float)x, (float)y);
        public static Half Hypot(Half x, Half y) => (Half)float.Hypot((float)x, (float)y);
        public static Half Ieee754Remainder(Half x, Half y) => (Half)float.Ieee754Remainder((float)x, (float)y);
        public static Half MaxNumber(Half x, Half y) => (Half)float.MaxNumber((float)x, (float)y);
        public static Half MinNumber(Half x, Half y) => (Half)float.MinNumber((float)x, (float)y);
        public static Half MaxMagnitudeNumber(Half x, Half y) => (Half)float.MaxMagnitudeNumber((float)x, (float)y);
        public static Half MinMagnitudeNumber(Half x, Half y) => (Half)float.MinMagnitudeNumber((float)x, (float)y);
        public static Half Atan2Pi(Half x, Half y) => (Half)float.Atan2Pi((float)x, (float)y);
        public static Half Log(Half x, Half newBase) => (Half)MathF.Log((float)x, (float)newBase);
        public static Half FusedMultiplyAdd(Half left, Half right, Half addend) => (Half)((double)left * (double)right + (double)addend);
        public static Half MultiplyAddEstimate(Half left, Half right, Half addend) => FusedMultiplyAdd(left, right, addend);
        public static Half Lerp(Half value1, Half value2, Half amount) => (Half)float.Lerp((float)value1, (float)value2, (float)amount);
        public static Half RootN(Half x, int n) => (Half)float.RootN((float)x, n);
        public static Half ScaleB(Half x, int n) => (Half)MathF.ScaleB((float)x, n);
        public static int ILogB(Half x) => MathF.ILogB((float)x);
        public static int Sign(Half value) => MathF.Sign((float)value);
        public static (Half Sin, Half Cos) SinCos(Half x) => (Sin(x), Cos(x));
        public static (Half SinPi, Half CosPi) SinCosPi(Half x) => (SinPi(x), CosPi(x));
        public static explicit operator Int128(Half value) => (Int128)(double)value;
        public static explicit operator checked Int128(Half value) => checked((Int128)(double)value);
        public static explicit operator UInt128(Half value) => (UInt128)(double)value;
        public static explicit operator checked UInt128(Half value) => checked((UInt128)(double)value);
        public static TInteger ConvertToInteger<TInteger>(Half value) where TInteger : System.Numerics.IBinaryInteger<TInteger> => TInteger.CreateSaturating((float)value);
        public static TInteger ConvertToIntegerNative<TInteger>(Half value) where TInteger : System.Numerics.IBinaryInteger<TInteger> => TInteger.CreateSaturating((float)value);
        public static Half ClampNative(Half value, Half min, Half max) => min > max ? throw new ArgumentException("'" + min + "' cannot be greater than " + max + ".") : MinNative(MaxNative(value, min), max);
        public static Half MaxNative(Half x, Half y) => x > y ? x : y;
        public static Half MinNative(Half x, Half y) => x < y ? x : y;
        public static Half Clamp(Half value, Half min, Half max) => (Half)Math.Clamp((float)value, (float)min, (float)max);
        public static Half Round(Half x) => (Half)MathF.Round((float)x);
        public static Half Round(Half x, int digits) => (Half)MathF.Round((float)x, digits);
        public static Half Round(Half x, MidpointRounding mode) => (Half)MathF.Round((float)x, mode);
        public static Half Round(Half x, int digits, MidpointRounding mode) => (Half)MathF.Round((float)x, digits, mode);
        public static Half BitIncrement(Half x) => !IsFinite(x) ? x.bits == 0xFC00 ? MinValue : x : x.bits == 0x8000 ? Epsilon : Of(x.bits + (IsNegative(x) ? -1 : 1));
        public static Half BitDecrement(Half x) => !IsFinite(x) ? x.bits == 0x7C00 ? MaxValue : x : x.bits == 0 ? Of(0x8001) : Of(x.bits + (IsNegative(x) ? 1 : -1));
        public static Half CreateChecked<T>(T value) where T : System.Numerics.INumberBase<T> => (Half)RustBCL.Further.Cast.Made(typeof(Half), value, 0);
        public static Half CreateSaturating<T>(T value) where T : System.Numerics.INumberBase<T> => (Half)RustBCL.Further.Cast.Made(typeof(Half), value, 1);
        public static Half CreateTruncating<T>(T value) where T : System.Numerics.INumberBase<T> => (Half)RustBCL.Further.Cast.Made(typeof(Half), value, 2);

        public int CompareTo(object value) => value == null ? 1 : value is Half o ? CompareTo(o) : throw new ArgumentException("Object must be of type Half.");
        public int CompareTo(Half other) => ((float)this).CompareTo((float)other);
        public bool Equals(Half other) => bits == other.bits || ((bits | other.bits) & 0x7FFF) == 0 || IsNaN(this) && IsNaN(other);
        public override bool Equals(object obj) => obj is Half o && Equals(o);
        public override int GetHashCode() => (bits & 0x7FFF) == 0 ? 0 : IsNaN(this) ? 0x7C00 : bits;

        public override string ToString() => ToString(null, null);
        public string ToString(string format) => ToString(format, null);
        public string ToString(IFormatProvider provider) => ToString(null, provider);

        public string ToString(string format, IFormatProvider provider)
        {
            bool plain = string.IsNullOrEmpty(format) || format is "G" or "g" or "R" or "r";
            if (!plain || !IsFinite(this) || (bits & 0x7FFF) == 0) return ((double)(float)this).ToString(plain ? null : format, provider);
            // The fewest digits that are this number and no other.
            for (int n = 1; n < 6; n++)
            {
                string s = ((double)(float)this).ToString("E" + (n - 1), CultureInfo.InvariantCulture);
                if (((Half)double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture)).bits != bits) continue;
                return double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture).ToString(format == "g" ? "g" : null, provider);
            }
            return ((double)(float)this).ToString("G5", provider);
        }

        public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format = default, IFormatProvider provider = null)
        {
            string s = ToString(format.ToString(), provider);
            bool fits = s.TryCopyTo(destination);
            charsWritten = fits ? s.Length : 0;
            return fits;
        }

        public static Half Parse(string s) => Parse(s, NumberStyles.Float | NumberStyles.AllowThousands, null);
        public static Half Parse(string s, NumberStyles style) => Parse(s, style, null);
        public static Half Parse(string s, IFormatProvider provider) => Parse(s, NumberStyles.Float | NumberStyles.AllowThousands, provider);
        public static Half Parse(string s, NumberStyles style = NumberStyles.Float | NumberStyles.AllowThousands, IFormatProvider provider = null) => (Half)double.Parse(s, style, provider);
        public static Half Parse(ReadOnlySpan<char> s, IFormatProvider provider) => Parse(s.ToString(), provider);
        public static Half Parse(ReadOnlySpan<char> s, NumberStyles style = NumberStyles.Float | NumberStyles.AllowThousands, IFormatProvider provider = null) => Parse(s.ToString(), style, provider);
        public static bool TryParse(string s, out Half result) => TryParse(s, NumberStyles.Float | NumberStyles.AllowThousands, null, out result);
        public static bool TryParse(string s, IFormatProvider provider, out Half result) => TryParse(s, NumberStyles.Float | NumberStyles.AllowThousands, provider, out result);
        public static bool TryParse(ReadOnlySpan<char> s, out Half result) => TryParse(s.ToString(), out result);
        public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format = default, IFormatProvider provider = null) => RustBCL.Further.Put.In(ToString(format.ToString(), provider), utf8Destination, out bytesWritten);
        public static Half Parse(ReadOnlySpan<byte> utf8Text, IFormatProvider provider) => Parse(RustBCL.Further.Put.Text(utf8Text), provider);
        public static Half Parse(ReadOnlySpan<byte> utf8Text, NumberStyles style = NumberStyles.Float | NumberStyles.AllowThousands, IFormatProvider provider = null) => Parse(RustBCL.Further.Put.Text(utf8Text), style, provider);
        public static bool TryParse(ReadOnlySpan<byte> utf8Text, out Half result) => TryParse(RustBCL.Further.Put.Text(utf8Text), out result);
        public static bool TryParse(ReadOnlySpan<byte> utf8Text, IFormatProvider provider, out Half result) => TryParse(RustBCL.Further.Put.Text(utf8Text), provider, out result);
        public static bool TryParse(ReadOnlySpan<byte> utf8Text, NumberStyles style, IFormatProvider provider, out Half result) => TryParse(RustBCL.Further.Put.Text(utf8Text), style, provider, out result);
        public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider provider, out Half result) => TryParse(s.ToString(), provider, out result);
        public static bool TryParse(ReadOnlySpan<char> s, NumberStyles style, IFormatProvider provider, out Half result) => TryParse(s.ToString(), style, provider, out result);

        public static bool TryParse(string s, NumberStyles style, IFormatProvider provider, out Half result)
        {
            bool ok = double.TryParse(s, style, provider, out double d);
            result = (Half)d;
            return ok;
        }
    }
}
