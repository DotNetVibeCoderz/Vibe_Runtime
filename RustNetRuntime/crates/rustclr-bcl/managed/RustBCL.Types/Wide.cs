// Written by numbers.py. Do not edit.
using System.Globalization;

namespace System
{
    /// <summary>A signed integer of 128 bits, in two halves.</summary>
    public readonly struct Int128 : IComparable, IComparable<Int128>, IEquatable<Int128>, IFormattable, ISpanFormattable, IUtf8SpanFormattable
    {
        readonly ulong low, high;
        public Int128(ulong upper, ulong lower) { low = lower; high = upper; }
        internal ulong Low => low;
        internal ulong High => high;

        public static Int128 MinValue => new Int128(1UL << 63, 0);
        public static Int128 MaxValue => new Int128(long.MaxValue, ulong.MaxValue);
        public static Int128 Zero => default;
        public static Int128 One => new Int128(0, 1);
        public static Int128 NegativeOne => new Int128(ulong.MaxValue, ulong.MaxValue);

        public static implicit operator Int128(byte value) => new Int128(0, value);
        public static implicit operator Int128(char value) => new Int128(0, value);
        public static implicit operator Int128(ushort value) => new Int128(0, value);
        public static implicit operator Int128(uint value) => new Int128(0, value);
        public static implicit operator Int128(ulong value) => new Int128(0, value);
        public static implicit operator Int128(nuint value) => new Int128(0, value);
        public static implicit operator Int128(sbyte value) => new Int128((ulong)((long)value >> 63), (ulong)(long)value);
        public static implicit operator Int128(short value) => new Int128((ulong)((long)value >> 63), (ulong)(long)value);
        public static implicit operator Int128(int value) => new Int128((ulong)((long)value >> 63), (ulong)(long)value);
        public static implicit operator Int128(long value) => new Int128((ulong)((long)value >> 63), (ulong)(long)value);
        public static implicit operator Int128(nint value) => new Int128((ulong)((long)value >> 63), (ulong)(long)value);
        public static explicit operator byte(Int128 value) => unchecked((byte)value.low);
        public static explicit operator checked byte(Int128 value) => value == (Int128)unchecked((byte)value.low) ? unchecked((byte)value.low) : throw Wide.Over();
        public static explicit operator sbyte(Int128 value) => unchecked((sbyte)value.low);
        public static explicit operator checked sbyte(Int128 value) => value == (Int128)unchecked((sbyte)value.low) ? unchecked((sbyte)value.low) : throw Wide.Over();
        public static explicit operator char(Int128 value) => unchecked((char)value.low);
        public static explicit operator checked char(Int128 value) => value == (Int128)unchecked((char)value.low) ? unchecked((char)value.low) : throw Wide.Over();
        public static explicit operator short(Int128 value) => unchecked((short)value.low);
        public static explicit operator checked short(Int128 value) => value == (Int128)unchecked((short)value.low) ? unchecked((short)value.low) : throw Wide.Over();
        public static explicit operator ushort(Int128 value) => unchecked((ushort)value.low);
        public static explicit operator checked ushort(Int128 value) => value == (Int128)unchecked((ushort)value.low) ? unchecked((ushort)value.low) : throw Wide.Over();
        public static explicit operator int(Int128 value) => unchecked((int)value.low);
        public static explicit operator checked int(Int128 value) => value == (Int128)unchecked((int)value.low) ? unchecked((int)value.low) : throw Wide.Over();
        public static explicit operator uint(Int128 value) => unchecked((uint)value.low);
        public static explicit operator checked uint(Int128 value) => value == (Int128)unchecked((uint)value.low) ? unchecked((uint)value.low) : throw Wide.Over();
        public static explicit operator long(Int128 value) => unchecked((long)value.low);
        public static explicit operator checked long(Int128 value) => value == (Int128)unchecked((long)value.low) ? unchecked((long)value.low) : throw Wide.Over();
        public static explicit operator ulong(Int128 value) => unchecked((ulong)value.low);
        public static explicit operator checked ulong(Int128 value) => value == (Int128)unchecked((ulong)value.low) ? unchecked((ulong)value.low) : throw Wide.Over();
        public static explicit operator nint(Int128 value) => unchecked((nint)value.low);
        public static explicit operator checked nint(Int128 value) => value == (Int128)unchecked((nint)value.low) ? unchecked((nint)value.low) : throw Wide.Over();
        public static explicit operator nuint(Int128 value) => unchecked((nuint)value.low);
        public static explicit operator checked nuint(Int128 value) => value == (Int128)unchecked((nuint)value.low) ? unchecked((nuint)value.low) : throw Wide.Over();
        public static explicit operator UInt128(Int128 value) => new UInt128(value.high, value.low);
        public static explicit operator checked UInt128(Int128 value) => (long)value.high >= 0 ? new UInt128(value.high, value.low) : throw Wide.Over();
        public static explicit operator double(Int128 value) => (long)value.high < 0 ? -(double)(UInt128)(-value) : (double)(UInt128)value;
        public static explicit operator Int128(double value) => value < 0 ? value <= -170141183460469231731687303715884105728.0 ? MinValue : -(Int128)(UInt128)(-value) : value >= 170141183460469231731687303715884105728.0 ? MaxValue : (Int128)(UInt128)value;
        public static explicit operator checked Int128(double value) => value < -170141183460469231731687303715884105728.0 || !(value < 170141183460469231731687303715884105728.0) ? throw Wide.Over() : (Int128)value;
        public static explicit operator decimal(Int128 value) => (long)value.high < 0 ? -(decimal)(UInt128)(-value) : (decimal)(UInt128)value;
        public static explicit operator Int128(decimal value) => value < 0 ? -(Int128)(UInt128)(-value) : (Int128)(UInt128)value;
        public static explicit operator float(Int128 value) => (float)(double)value;
        public static explicit operator Int128(float value) => (Int128)(double)value;
        public static explicit operator Half(Int128 value) => (Half)(double)value;
        public static explicit operator Int128(Half value) => (Int128)(double)value;

        public static Int128 operator +(Int128 left, Int128 right) { ulong l = unchecked(left.low + right.low); return new Int128(unchecked(left.high + right.high + (l < left.low ? 1UL : 0)), l); }
        public static Int128 operator -(Int128 left, Int128 right) => new Int128(unchecked(left.high - right.high - (left.low < right.low ? 1UL : 0)), unchecked(left.low - right.low));
        public static Int128 operator -(Int128 value) => default(Int128) - value;
        public static Int128 operator +(Int128 value) => value;
        public static Int128 operator ~(Int128 value) => new Int128(~value.high, ~value.low);
        public static Int128 operator &(Int128 left, Int128 right) => new Int128(left.high & right.high, left.low & right.low);
        public static Int128 operator |(Int128 left, Int128 right) => new Int128(left.high | right.high, left.low | right.low);
        public static Int128 operator ^(Int128 left, Int128 right) => new Int128(left.high ^ right.high, left.low ^ right.low);
        public static Int128 operator ++(Int128 value) => value + One;
        public static Int128 operator --(Int128 value) => value - One;
        public static Int128 operator checked ++(Int128 value) => checked(value + One);
        public static Int128 operator checked /(Int128 left, Int128 right) => left / right;
        public static explicit operator checked Int128(float value) => checked((Int128)(double)value);
        public static Int128 BigMul(Int128 left, Int128 right, out Int128 lower)
        {
            UInt128 upper = UInt128.BigMul((UInt128)left, (UInt128)right, out UInt128 low);
            lower = (Int128)low;
            return (Int128)upper - (left >> 127 & right) - (right >> 127 & left);
        }
        public static Int128 operator checked --(Int128 value) => checked(value - One);
        public static bool operator ==(Int128 left, Int128 right) => left.low == right.low && left.high == right.high;
        public static bool operator !=(Int128 left, Int128 right) => left.low != right.low || left.high != right.high;
        public static bool operator >(Int128 left, Int128 right) => right < left;
        public static bool operator <=(Int128 left, Int128 right) => !(right < left);
        public static bool operator >=(Int128 left, Int128 right) => !(left < right);

        public static Int128 operator <<(Int128 value, int shiftAmount)
        {
            shiftAmount &= 127;
            if (shiftAmount == 0) return value;
            return shiftAmount >= 64 ? new Int128(value.low << shiftAmount - 64, 0) : new Int128(value.high << shiftAmount | value.low >> 64 - shiftAmount, value.low << shiftAmount);
        }

        public static Int128 operator >>>(Int128 value, int shiftAmount)
        {
            shiftAmount &= 127;
            if (shiftAmount == 0) return value;
            return shiftAmount >= 64 ? new Int128(0, value.high >> shiftAmount - 64) : new Int128(value.high >> shiftAmount, value.low >> shiftAmount | value.high << 64 - shiftAmount);
        }

        public static Int128 operator *(Int128 left, Int128 right)
        {
            ulong high = Math.BigMul(left.low, right.low, out ulong low);
            return new Int128(unchecked(high + left.high * right.low + left.low * right.high), low);
        }

        public static bool operator <(Int128 left, Int128 right) => left.high == right.high ? left.low < right.low : (long)left.high < (long)right.high;

        public static Int128 operator >>(Int128 value, int shiftAmount)
        {
            shiftAmount &= 127;
            if (shiftAmount == 0) return value;
            ulong sign = (ulong)((long)value.high >> 63);
            return shiftAmount >= 64 ? new Int128(sign, (ulong)((long)value.high >> shiftAmount - 64)) : new Int128((ulong)((long)value.high >> shiftAmount), value.low >> shiftAmount | value.high << 64 - shiftAmount);
        }

        public static Int128 operator checked +(Int128 left, Int128 right) { var r = left + right; return ((long)((left.high ^ r.high) & (right.high ^ r.high))) < 0 ? throw Wide.Over() : r; }
        public static Int128 operator checked -(Int128 left, Int128 right) { var r = left - right; return ((long)((left.high ^ right.high) & (left.high ^ r.high))) < 0 ? throw Wide.Over() : r; }
        public static Int128 operator checked -(Int128 value) => value == MinValue ? throw Wide.Over() : -value;

        public static Int128 operator checked *(Int128 left, Int128 right)
        {
            bool minus = IsNegative(left) != IsNegative(right);
            var r = checked(Size(left) * Size(right));
            if (r > (minus ? new UInt128(1UL << 63, 0) : new UInt128(long.MaxValue, ulong.MaxValue))) throw Wide.Over();
            return minus ? -(Int128)r : (Int128)r;
        }

        static UInt128 Size(Int128 value) => (UInt128)((long)value.high < 0 ? -value : value);

        public static Int128 operator /(Int128 left, Int128 right)
        {
            if (right == NegativeOne && left == MinValue) throw Wide.Over();
            var r = (Int128)(Size(left) / Size(right));
            return IsNegative(left) != IsNegative(right) ? -r : r;
        }

        public static Int128 operator %(Int128 left, Int128 right)
        {
            var r = (Int128)(Size(left) % Size(right));
            return IsNegative(left) ? -r : r;
        }

        public static Int128 Abs(Int128 value) => !IsNegative(value) ? value : value == MinValue ? throw new OverflowException("Negating the minimum value of a twos complement number is invalid.") : -value;
        public static bool IsNegative(Int128 value) => (long)value.high < 0;
        public static bool IsPositive(Int128 value) => (long)value.high >= 0;
        public static int Sign(Int128 value) => IsNegative(value) ? -1 : value == default ? 0 : 1;
        public static Int128 CopySign(Int128 value, Int128 sign) => IsNegative(value) == IsNegative(sign) ? value : value == MinValue ? throw new OverflowException("Negating the minimum value of a twos complement number is invalid.") : -value;
        public static Int128 MaxMagnitude(Int128 x, Int128 y) => Size(x) > Size(y) || Size(x) == Size(y) && !IsNegative(x) ? x : y;
        public static Int128 MinMagnitude(Int128 x, Int128 y) => Size(x) < Size(y) || Size(x) == Size(y) && IsNegative(x) ? x : y;

        public static bool IsEvenInteger(Int128 value) => (value.low & 1) == 0;
        public static bool IsOddInteger(Int128 value) => (value.low & 1) != 0;
        public static bool IsPow2(Int128 value) => PopCount(value) == One && !IsNegative(value);
        public static Int128 PopCount(Int128 value) => new Int128(0, (ulong)(System.Numerics.BitOperations.PopCount(value.low) + System.Numerics.BitOperations.PopCount(value.high)));
        public static Int128 LeadingZeroCount(Int128 value) => new Int128(0, (ulong)(value.high != 0 ? System.Numerics.BitOperations.LeadingZeroCount(value.high) : 64 + System.Numerics.BitOperations.LeadingZeroCount(value.low)));
        public static Int128 TrailingZeroCount(Int128 value) => new Int128(0, (ulong)(value.low != 0 ? System.Numerics.BitOperations.TrailingZeroCount(value.low) : 64 + System.Numerics.BitOperations.TrailingZeroCount(value.high)));
        public static Int128 Log2(Int128 value) => IsNegative(value) ? throw new ArgumentOutOfRangeException("value", "Non-negative number required.") : value == default ? default : new Int128(0, 127 - LeadingZeroCount(value).low);
        public static Int128 RotateLeft(Int128 value, int rotateAmount) => value << rotateAmount | value >>> 128 - rotateAmount;
        public static Int128 RotateRight(Int128 value, int rotateAmount) => value >>> rotateAmount | value << 128 - rotateAmount;
        public static Int128 Max(Int128 x, Int128 y) => x >= y ? x : y;
        public static Int128 Min(Int128 x, Int128 y) => x <= y ? x : y;
        public static Int128 Clamp(Int128 value, Int128 min, Int128 max) => min > max ? throw new ArgumentException("'" + min + "' cannot be greater than " + max + ".") : value < min ? min : value > max ? max : value;
        public static (Int128 Quotient, Int128 Remainder) DivRem(Int128 left, Int128 right) { var q = left / right; return (q, left - q * right); }
        public static Int128 CreateChecked<T>(T value) where T : System.Numerics.INumberBase<T> => Wide.Signed(value, 0);
        public static Int128 CreateSaturating<T>(T value) where T : System.Numerics.INumberBase<T> => Wide.Signed(value, 1);
        public static Int128 CreateTruncating<T>(T value) where T : System.Numerics.INumberBase<T> => Wide.Signed(value, 2);

        public int CompareTo(object value) => value == null ? 1 : value is Int128 o ? CompareTo(o) : throw new ArgumentException("Object must be of type Int128.");
        public int CompareTo(Int128 value) => this < value ? -1 : this == value ? 0 : 1;
        public bool Equals(Int128 other) => this == other;
        public override bool Equals(object obj) => obj is Int128 o && this == o;
        public override int GetHashCode() => HashCode.Combine(low, high);

        public override string ToString() => ToString(null, null);
        public string ToString(string format) => ToString(format, null);
        public string ToString(IFormatProvider provider) => ToString(null, provider);
        public string ToString(string format, IFormatProvider provider) => Wide.Format((UInt128)Abs1(this), IsNegative(this), new UInt128(high, low), format, provider);

        public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format = default, IFormatProvider provider = null)
        {
            string s = ToString(format.ToString(), provider);
            bool fits = s.TryCopyTo(destination);
            charsWritten = fits ? s.Length : 0;
            return fits;
        }

        public static Int128 Parse(string s) => Parse(s, NumberStyles.Integer, null);
        public static Int128 Parse(string s, NumberStyles style) => Parse(s, style, null);
        public static Int128 Parse(string s, IFormatProvider provider) => Parse(s, NumberStyles.Integer, provider);
        public static Int128 Parse(ReadOnlySpan<char> s, IFormatProvider provider) => Parse(s.ToString(), NumberStyles.Integer, provider);
        public static Int128 Parse(ReadOnlySpan<char> s, NumberStyles style = NumberStyles.Integer, IFormatProvider provider = null) => Parse(s.ToString(), style, provider);

        public static Int128 Parse(string s, NumberStyles style, IFormatProvider provider)
        {
            ArgumentNullException.ThrowIfNull(s);
            return Wide.Parse(s, style, provider, true, out var r) switch
            {
                0 => (Int128)r,
                1 => throw new FormatException("The input string '" + s + "' was not in a correct format."),
                _ => throw new OverflowException("Value was either too large or too small for an Int128."),
            };
        }

        public static bool TryParse(string s, out Int128 result) => TryParse(s, NumberStyles.Integer, null, out result);
        public static bool TryParse(string s, IFormatProvider provider, out Int128 result) => TryParse(s, NumberStyles.Integer, provider, out result);
        public static bool TryParse(ReadOnlySpan<char> s, out Int128 result) => TryParse(s.ToString(), out result);
        public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format = default, IFormatProvider provider = null) => RustBCL.Further.Put.In(ToString(format.ToString(), provider), utf8Destination, out bytesWritten);
        public static Int128 Parse(ReadOnlySpan<byte> utf8Text, IFormatProvider provider) => Parse(RustBCL.Further.Put.Text(utf8Text), provider);
        public static Int128 Parse(ReadOnlySpan<byte> utf8Text, NumberStyles style = NumberStyles.Integer, IFormatProvider provider = null) => Parse(RustBCL.Further.Put.Text(utf8Text), style, provider);
        public static bool TryParse(ReadOnlySpan<byte> utf8Text, out Int128 result) => TryParse(RustBCL.Further.Put.Text(utf8Text), out result);
        public static bool TryParse(ReadOnlySpan<byte> utf8Text, IFormatProvider provider, out Int128 result) => TryParse(RustBCL.Further.Put.Text(utf8Text), provider, out result);
        public static bool TryParse(ReadOnlySpan<byte> utf8Text, NumberStyles style, IFormatProvider provider, out Int128 result) => TryParse(RustBCL.Further.Put.Text(utf8Text), style, provider, out result);
        public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider provider, out Int128 result) => TryParse(s.ToString(), provider, out result);
        public static bool TryParse(ReadOnlySpan<char> s, NumberStyles style, IFormatProvider provider, out Int128 result) => TryParse(s.ToString(), style, provider, out result);

        public static bool TryParse(string s, NumberStyles style, IFormatProvider provider, out Int128 result)
        {
            result = default;
            if (s == null || Wide.Parse(s, style, provider, true, out var r) != 0) return false;
            result = (Int128)r;
            return true;
        }

        static Int128 Abs1(Int128 value) => (long)value.high < 0 ? -value : value;
    }

    /// <summary>An unsigned integer of 128 bits, in two halves.</summary>
    public readonly struct UInt128 : IComparable, IComparable<UInt128>, IEquatable<UInt128>, IFormattable, ISpanFormattable, IUtf8SpanFormattable
    {
        readonly ulong low, high;
        public UInt128(ulong upper, ulong lower) { low = lower; high = upper; }
        internal ulong Low => low;
        internal ulong High => high;

        public static UInt128 MinValue => new UInt128(0, 0);
        public static UInt128 MaxValue => new UInt128(ulong.MaxValue, ulong.MaxValue);
        public static UInt128 Zero => default;
        public static UInt128 One => new UInt128(0, 1);

        public static implicit operator UInt128(byte value) => new UInt128(0, value);
        public static implicit operator UInt128(char value) => new UInt128(0, value);
        public static implicit operator UInt128(ushort value) => new UInt128(0, value);
        public static implicit operator UInt128(uint value) => new UInt128(0, value);
        public static implicit operator UInt128(ulong value) => new UInt128(0, value);
        public static implicit operator UInt128(nuint value) => new UInt128(0, value);
        public static explicit operator UInt128(sbyte value) => new UInt128((ulong)((long)value >> 63), (ulong)(long)value);
        public static explicit operator checked UInt128(sbyte value) => value >= 0 ? new UInt128(0, (ulong)value) : throw Wide.Over();
        public static explicit operator UInt128(short value) => new UInt128((ulong)((long)value >> 63), (ulong)(long)value);
        public static explicit operator checked UInt128(short value) => value >= 0 ? new UInt128(0, (ulong)value) : throw Wide.Over();
        public static explicit operator UInt128(int value) => new UInt128((ulong)((long)value >> 63), (ulong)(long)value);
        public static explicit operator checked UInt128(int value) => value >= 0 ? new UInt128(0, (ulong)value) : throw Wide.Over();
        public static explicit operator UInt128(long value) => new UInt128((ulong)((long)value >> 63), (ulong)(long)value);
        public static explicit operator checked UInt128(long value) => value >= 0 ? new UInt128(0, (ulong)value) : throw Wide.Over();
        public static explicit operator UInt128(nint value) => new UInt128((ulong)((long)value >> 63), (ulong)(long)value);
        public static explicit operator checked UInt128(nint value) => value >= 0 ? new UInt128(0, (ulong)value) : throw Wide.Over();
        public static explicit operator byte(UInt128 value) => unchecked((byte)value.low);
        public static explicit operator checked byte(UInt128 value) => value == (UInt128)unchecked((byte)value.low) ? unchecked((byte)value.low) : throw Wide.Over();
        public static explicit operator sbyte(UInt128 value) => unchecked((sbyte)value.low);
        public static explicit operator checked sbyte(UInt128 value) => value.high == 0 ? checked((sbyte)value.low) : throw Wide.Over();
        public static explicit operator char(UInt128 value) => unchecked((char)value.low);
        public static explicit operator checked char(UInt128 value) => value == (UInt128)unchecked((char)value.low) ? unchecked((char)value.low) : throw Wide.Over();
        public static explicit operator short(UInt128 value) => unchecked((short)value.low);
        public static explicit operator checked short(UInt128 value) => value.high == 0 ? checked((short)value.low) : throw Wide.Over();
        public static explicit operator ushort(UInt128 value) => unchecked((ushort)value.low);
        public static explicit operator checked ushort(UInt128 value) => value == (UInt128)unchecked((ushort)value.low) ? unchecked((ushort)value.low) : throw Wide.Over();
        public static explicit operator int(UInt128 value) => unchecked((int)value.low);
        public static explicit operator checked int(UInt128 value) => value.high == 0 ? checked((int)value.low) : throw Wide.Over();
        public static explicit operator uint(UInt128 value) => unchecked((uint)value.low);
        public static explicit operator checked uint(UInt128 value) => value == (UInt128)unchecked((uint)value.low) ? unchecked((uint)value.low) : throw Wide.Over();
        public static explicit operator long(UInt128 value) => unchecked((long)value.low);
        public static explicit operator checked long(UInt128 value) => value.high == 0 ? checked((long)value.low) : throw Wide.Over();
        public static explicit operator ulong(UInt128 value) => unchecked((ulong)value.low);
        public static explicit operator checked ulong(UInt128 value) => value == (UInt128)unchecked((ulong)value.low) ? unchecked((ulong)value.low) : throw Wide.Over();
        public static explicit operator nint(UInt128 value) => unchecked((nint)value.low);
        public static explicit operator checked nint(UInt128 value) => value.high == 0 ? checked((nint)value.low) : throw Wide.Over();
        public static explicit operator nuint(UInt128 value) => unchecked((nuint)value.low);
        public static explicit operator checked nuint(UInt128 value) => value == (UInt128)unchecked((nuint)value.low) ? unchecked((nuint)value.low) : throw Wide.Over();
        public static explicit operator Int128(UInt128 value) => new Int128(value.high, value.low);
        public static explicit operator checked Int128(UInt128 value) => (long)value.high >= 0 ? new Int128(value.high, value.low) : throw Wide.Over();

        public static explicit operator double(UInt128 value)
        {
            if (value.high == 0) return value.low;
            // Fifty-five bits and whether anything was below them: rounded once.
            int shift = 128 - System.Numerics.BitOperations.LeadingZeroCount(value.high) - 55;
            var top = value >> shift;
            ulong kept = top.low | ((top << shift) != value ? 1UL : 0);
            return kept * Math.Pow(2, shift);
        }

        public static explicit operator UInt128(double value)
        {
            if (!(value >= 1)) return default;
            if (value >= 340282366920938463463374607431768211456.0) return MaxValue;
            long b = BitConverter.DoubleToInt64Bits(value);
            int shift = (int)(b >> 52 & 0x7FF) - 1075;
            var part = new UInt128(0, (ulong)(b & 0xFFFFFFFFFFFFF | 0x10000000000000));
            return shift >= 0 ? part << shift : part >> -shift;
        }

        public static explicit operator checked UInt128(double value) => !(value > -1 && value < 340282366920938463463374607431768211456.0) ? throw Wide.Over() : (UInt128)value;

        public static explicit operator decimal(UInt128 value)
            => value.high > uint.MaxValue ? throw new OverflowException("Value was either too large or too small for a Decimal.") : new decimal((int)value.low, (int)(value.low >> 32), (int)value.high, false, 0);

        public static explicit operator UInt128(decimal value)
        {
            value = decimal.Truncate(value);
            if (value < 0) throw Wide.Over();
            int[] b = decimal.GetBits(value);
            return new UInt128((uint)b[2], (ulong)(uint)b[1] << 32 | (uint)b[0]);
        }
        public static explicit operator float(UInt128 value) => (float)(double)value;
        public static explicit operator UInt128(float value) => (UInt128)(double)value;
        public static explicit operator Half(UInt128 value) => (Half)(double)value;
        public static explicit operator UInt128(Half value) => (UInt128)(double)value;

        public static UInt128 operator +(UInt128 left, UInt128 right) { ulong l = unchecked(left.low + right.low); return new UInt128(unchecked(left.high + right.high + (l < left.low ? 1UL : 0)), l); }
        public static UInt128 operator -(UInt128 left, UInt128 right) => new UInt128(unchecked(left.high - right.high - (left.low < right.low ? 1UL : 0)), unchecked(left.low - right.low));
        public static UInt128 operator -(UInt128 value) => default(UInt128) - value;
        public static UInt128 operator +(UInt128 value) => value;
        public static UInt128 operator ~(UInt128 value) => new UInt128(~value.high, ~value.low);
        public static UInt128 operator &(UInt128 left, UInt128 right) => new UInt128(left.high & right.high, left.low & right.low);
        public static UInt128 operator |(UInt128 left, UInt128 right) => new UInt128(left.high | right.high, left.low | right.low);
        public static UInt128 operator ^(UInt128 left, UInt128 right) => new UInt128(left.high ^ right.high, left.low ^ right.low);
        public static UInt128 operator ++(UInt128 value) => value + One;
        public static UInt128 operator --(UInt128 value) => value - One;
        public static UInt128 operator checked ++(UInt128 value) => checked(value + One);
        public static UInt128 operator checked /(UInt128 left, UInt128 right) => left / right;
        public static explicit operator checked UInt128(float value) => checked((UInt128)(double)value);
        public static UInt128 BigMul(UInt128 left, UInt128 right, out UInt128 lower)
        {
            ulong top = Math.BigMul(left.low, right.low, out ulong low), a = Math.BigMul(left.high, right.low, out ulong a0), b = Math.BigMul(left.low, right.high, out ulong b0);
            ulong high = Math.BigMul(left.high, right.high, out ulong high0);
            UInt128 middle = new UInt128(0, top) + new UInt128(0, a0) + new UInt128(0, b0);
            lower = new UInt128(middle.low, low);
            return new UInt128(high, high0) + new UInt128(0, a) + new UInt128(0, b) + new UInt128(0, middle.high);
        }
        public static UInt128 operator checked --(UInt128 value) => checked(value - One);
        public static bool operator ==(UInt128 left, UInt128 right) => left.low == right.low && left.high == right.high;
        public static bool operator !=(UInt128 left, UInt128 right) => left.low != right.low || left.high != right.high;
        public static bool operator >(UInt128 left, UInt128 right) => right < left;
        public static bool operator <=(UInt128 left, UInt128 right) => !(right < left);
        public static bool operator >=(UInt128 left, UInt128 right) => !(left < right);

        public static UInt128 operator <<(UInt128 value, int shiftAmount)
        {
            shiftAmount &= 127;
            if (shiftAmount == 0) return value;
            return shiftAmount >= 64 ? new UInt128(value.low << shiftAmount - 64, 0) : new UInt128(value.high << shiftAmount | value.low >> 64 - shiftAmount, value.low << shiftAmount);
        }

        public static UInt128 operator >>>(UInt128 value, int shiftAmount)
        {
            shiftAmount &= 127;
            if (shiftAmount == 0) return value;
            return shiftAmount >= 64 ? new UInt128(0, value.high >> shiftAmount - 64) : new UInt128(value.high >> shiftAmount, value.low >> shiftAmount | value.high << 64 - shiftAmount);
        }

        public static UInt128 operator *(UInt128 left, UInt128 right)
        {
            ulong high = Math.BigMul(left.low, right.low, out ulong low);
            return new UInt128(unchecked(high + left.high * right.low + left.low * right.high), low);
        }

        public static bool operator <(UInt128 left, UInt128 right) => left.high == right.high ? left.low < right.low : left.high < right.high;
        public static UInt128 operator >>(UInt128 value, int shiftAmount) => value >>> shiftAmount;
        public static UInt128 operator checked +(UInt128 left, UInt128 right) { var r = left + right; return r < left ? throw Wide.Over() : r; }
        public static UInt128 operator checked -(UInt128 left, UInt128 right) => left < right ? throw Wide.Over() : left - right;
        public static UInt128 operator checked -(UInt128 value) => value != default ? throw Wide.Over() : value;

        public static UInt128 operator checked *(UInt128 left, UInt128 right)
        {
            if (left.high != 0 && right.high != 0) throw Wide.Over();
            ulong a = Math.BigMul(left.high, right.low, out ulong cross);
            ulong b = Math.BigMul(left.low, right.high, out ulong other);
            ulong high = Math.BigMul(left.low, right.low, out ulong low);
            if (a != 0 || b != 0) throw Wide.Over();
            return new UInt128(checked(high + cross + other), low);
        }

        public static UInt128 operator /(UInt128 left, UInt128 right) => Divide(left, right, out _);
        public static UInt128 operator %(UInt128 left, UInt128 right) { Divide(left, right, out var rest); return rest; }

        static UInt128 Divide(UInt128 left, UInt128 right, out UInt128 rest)
        {
            if (right == default) throw new DivideByZeroException();
            if (left < right) { rest = left; return default; }
            if ((left.high | right.high) == 0) { rest = new UInt128(0, left.low % right.low); return new UInt128(0, left.low / right.low); }
            if (right.high == 0 && right.low <= uint.MaxValue)
            {
                // Four digits of 32 bits, as on paper.
                ulong d = right.low, r = left.high % d, top = left.high / d;
                ulong n = r << 32 | left.low >> 32, q1 = n / d;
                n = n % d << 32 | (uint)left.low;
                rest = new UInt128(0, n % d);
                return new UInt128(top, q1 << 32 | n / d);
            }
            int shift = (int)(LeadingZeroCount(right).low - LeadingZeroCount(left).low);
            UInt128 q = default, part = right << shift;
            for (; shift >= 0; shift--)
            {
                q <<= 1;
                if (part <= left) { left -= part; q |= One; }
                part >>>= 1;
            }
            rest = left;
            return q;
        }

        public static int Sign(UInt128 value) => value == default ? 0 : 1;

        public static bool IsEvenInteger(UInt128 value) => (value.low & 1) == 0;
        public static bool IsOddInteger(UInt128 value) => (value.low & 1) != 0;
        public static bool IsPow2(UInt128 value) => PopCount(value) == One;
        public static UInt128 PopCount(UInt128 value) => new UInt128(0, (ulong)(System.Numerics.BitOperations.PopCount(value.low) + System.Numerics.BitOperations.PopCount(value.high)));
        public static UInt128 LeadingZeroCount(UInt128 value) => new UInt128(0, (ulong)(value.high != 0 ? System.Numerics.BitOperations.LeadingZeroCount(value.high) : 64 + System.Numerics.BitOperations.LeadingZeroCount(value.low)));
        public static UInt128 TrailingZeroCount(UInt128 value) => new UInt128(0, (ulong)(value.low != 0 ? System.Numerics.BitOperations.TrailingZeroCount(value.low) : 64 + System.Numerics.BitOperations.TrailingZeroCount(value.high)));
        public static UInt128 Log2(UInt128 value) => value == default ? default : new UInt128(0, 127 - LeadingZeroCount(value).low);
        public static UInt128 RotateLeft(UInt128 value, int rotateAmount) => value << rotateAmount | value >>> 128 - rotateAmount;
        public static UInt128 RotateRight(UInt128 value, int rotateAmount) => value >>> rotateAmount | value << 128 - rotateAmount;
        public static UInt128 Max(UInt128 x, UInt128 y) => x >= y ? x : y;
        public static UInt128 Min(UInt128 x, UInt128 y) => x <= y ? x : y;
        public static UInt128 Clamp(UInt128 value, UInt128 min, UInt128 max) => min > max ? throw new ArgumentException("'" + min + "' cannot be greater than " + max + ".") : value < min ? min : value > max ? max : value;
        public static (UInt128 Quotient, UInt128 Remainder) DivRem(UInt128 left, UInt128 right) { var q = left / right; return (q, left - q * right); }
        public static UInt128 CreateChecked<T>(T value) where T : System.Numerics.INumberBase<T> => Wide.Unsigned(value, 0);
        public static UInt128 CreateSaturating<T>(T value) where T : System.Numerics.INumberBase<T> => Wide.Unsigned(value, 1);
        public static UInt128 CreateTruncating<T>(T value) where T : System.Numerics.INumberBase<T> => Wide.Unsigned(value, 2);

        public int CompareTo(object value) => value == null ? 1 : value is UInt128 o ? CompareTo(o) : throw new ArgumentException("Object must be of type UInt128.");
        public int CompareTo(UInt128 value) => this < value ? -1 : this == value ? 0 : 1;
        public bool Equals(UInt128 other) => this == other;
        public override bool Equals(object obj) => obj is UInt128 o && this == o;
        public override int GetHashCode() => HashCode.Combine(low, high);

        public override string ToString() => ToString(null, null);
        public string ToString(string format) => ToString(format, null);
        public string ToString(IFormatProvider provider) => ToString(null, provider);
        public string ToString(string format, IFormatProvider provider) => Wide.Format(this, false, new UInt128(high, low), format, provider);

        public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format = default, IFormatProvider provider = null)
        {
            string s = ToString(format.ToString(), provider);
            bool fits = s.TryCopyTo(destination);
            charsWritten = fits ? s.Length : 0;
            return fits;
        }

        public static UInt128 Parse(string s) => Parse(s, NumberStyles.Integer, null);
        public static UInt128 Parse(string s, NumberStyles style) => Parse(s, style, null);
        public static UInt128 Parse(string s, IFormatProvider provider) => Parse(s, NumberStyles.Integer, provider);
        public static UInt128 Parse(ReadOnlySpan<char> s, IFormatProvider provider) => Parse(s.ToString(), NumberStyles.Integer, provider);
        public static UInt128 Parse(ReadOnlySpan<char> s, NumberStyles style = NumberStyles.Integer, IFormatProvider provider = null) => Parse(s.ToString(), style, provider);

        public static UInt128 Parse(string s, NumberStyles style, IFormatProvider provider)
        {
            ArgumentNullException.ThrowIfNull(s);
            return Wide.Parse(s, style, provider, false, out var r) switch
            {
                0 => r,
                1 => throw new FormatException("The input string '" + s + "' was not in a correct format."),
                _ => throw new OverflowException("Value was either too large or too small for a UInt128."),
            };
        }

        public static bool TryParse(string s, out UInt128 result) => TryParse(s, NumberStyles.Integer, null, out result);
        public static bool TryParse(string s, IFormatProvider provider, out UInt128 result) => TryParse(s, NumberStyles.Integer, provider, out result);
        public static bool TryParse(ReadOnlySpan<char> s, out UInt128 result) => TryParse(s.ToString(), out result);
        public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format = default, IFormatProvider provider = null) => RustBCL.Further.Put.In(ToString(format.ToString(), provider), utf8Destination, out bytesWritten);
        public static UInt128 Parse(ReadOnlySpan<byte> utf8Text, IFormatProvider provider) => Parse(RustBCL.Further.Put.Text(utf8Text), provider);
        public static UInt128 Parse(ReadOnlySpan<byte> utf8Text, NumberStyles style = NumberStyles.Integer, IFormatProvider provider = null) => Parse(RustBCL.Further.Put.Text(utf8Text), style, provider);
        public static bool TryParse(ReadOnlySpan<byte> utf8Text, out UInt128 result) => TryParse(RustBCL.Further.Put.Text(utf8Text), out result);
        public static bool TryParse(ReadOnlySpan<byte> utf8Text, IFormatProvider provider, out UInt128 result) => TryParse(RustBCL.Further.Put.Text(utf8Text), provider, out result);
        public static bool TryParse(ReadOnlySpan<byte> utf8Text, NumberStyles style, IFormatProvider provider, out UInt128 result) => TryParse(RustBCL.Further.Put.Text(utf8Text), style, provider, out result);
        public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider provider, out UInt128 result) => TryParse(s.ToString(), provider, out result);
        public static bool TryParse(ReadOnlySpan<char> s, NumberStyles style, IFormatProvider provider, out UInt128 result) => TryParse(s.ToString(), style, provider, out result);

        public static bool TryParse(string s, NumberStyles style, IFormatProvider provider, out UInt128 result)
        {
            result = default;
            if (s == null || Wide.Parse(s, style, provider, false, out var r) != 0) return false;
            result = r;
            return true;
        }
    }
}
