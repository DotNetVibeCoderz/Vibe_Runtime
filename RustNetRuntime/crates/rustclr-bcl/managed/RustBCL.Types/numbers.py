# Writes Half.cs and Wide.cs (Int128, UInt128): the operators and
# conversions of a number type are the same few lines over and over.
import io, os
here = os.path.dirname(os.path.abspath(__file__))
HEAD = "// Written by numbers.py. Do not edit.\nusing System.Globalization;\n\nnamespace System\n{\n"

def half():
    o = io.StringIO()
    w = o.write
    w(HEAD)
    w('''    /// <summary>Sixteen bits of floating point; every operation goes through float.</summary>
    public readonly struct Half : IComparable, IComparable<Half>, IEquatable<Half>, IFormattable, ISpanFormattable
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
''')
    for t, implicit in (("byte", 1), ("sbyte", 1), ("char", 0), ("short", 0), ("int", 0), ("long", 0), ("nint", 0), ("ushort", 0), ("uint", 0), ("ulong", 0), ("nuint", 0)):
        w(f"        public static {'implicit' if implicit else 'explicit'} operator Half({t} value) => (Half)(double){'(ulong)' if t == 'nuint' else '(long)' if t == 'nint' else ''}value;\n")
        w(f"        public static explicit operator {t}(Half value) => ({t})(float)value;\n")
        w(f"        public static explicit operator checked {t}(Half value) => checked(({t})(float)value);\n")
    for op in "+-*/%":
        w(f"        public static Half operator {op}(Half left, Half right) => (Half)((float)left {op} (float)right);\n")
    for op in ("==", "!=", "<", ">", "<=", ">="):
        w(f"        public static bool operator {op}(Half left, Half right) => (float)left {op} (float)right;\n")
    w('''        public static Half operator +(Half value) => value;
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

''')
    one = "Abs Sqrt Cbrt Exp Log Log2 Log10 Sin Cos Tan Asin Acos Atan Sinh Cosh Tanh Asinh Acosh Atanh Floor Ceiling Truncate"
    for f in one.split():
        w(f"        public static Half {f}(Half x) => (Half)MathF.{f}((float)x);\n")
    for f in "Exp2 Exp10 ExpM1 Exp2M1 Exp10M1 LogP1 Log2P1 Log10P1 SinPi CosPi TanPi AsinPi AcosPi AtanPi DegreesToRadians RadiansToDegrees ReciprocalEstimate ReciprocalSqrtEstimate".split():
        w(f"        public static Half {f}(Half x) => (Half)float.{f}((float)x);\n")
    for f in "Pow Atan2 CopySign Max Min MaxMagnitude MinMagnitude".split():
        w(f"        public static Half {f}(Half x, Half y) => (Half)MathF.{f}((float)x, (float)y);\n")
    for f in "Hypot Ieee754Remainder MaxNumber MinNumber MaxMagnitudeNumber MinMagnitudeNumber Atan2Pi".split():
        w(f"        public static Half {f}(Half x, Half y) => (Half)float.{f}((float)x, (float)y);\n")
    w('''        public static Half Log(Half x, Half newBase) => (Half)MathF.Log((float)x, (float)newBase);
        public static Half FusedMultiplyAdd(Half left, Half right, Half addend) => (Half)((double)left * (double)right + (double)addend);
        public static Half MultiplyAddEstimate(Half left, Half right, Half addend) => FusedMultiplyAdd(left, right, addend);
        public static Half Lerp(Half value1, Half value2, Half amount) => (Half)float.Lerp((float)value1, (float)value2, (float)amount);
        public static Half RootN(Half x, int n) => (Half)float.RootN((float)x, n);
        public static Half ScaleB(Half x, int n) => (Half)MathF.ScaleB((float)x, n);
        public static int ILogB(Half x) => MathF.ILogB((float)x);
        public static int Sign(Half value) => MathF.Sign((float)value);
        public static (Half Sin, Half Cos) SinCos(Half x) => (Sin(x), Cos(x));
        public static (Half SinPi, Half CosPi) SinCosPi(Half x) => (SinPi(x), CosPi(x));
        public static Half Clamp(Half value, Half min, Half max) => (Half)Math.Clamp((float)value, (float)min, (float)max);
        public static Half Round(Half x) => (Half)MathF.Round((float)x);
        public static Half Round(Half x, int digits) => (Half)MathF.Round((float)x, digits);
        public static Half Round(Half x, MidpointRounding mode) => (Half)MathF.Round((float)x, mode);
        public static Half Round(Half x, int digits, MidpointRounding mode) => (Half)MathF.Round((float)x, digits, mode);
        public static Half BitIncrement(Half x) => !IsFinite(x) ? x.bits == 0xFC00 ? MinValue : x : x.bits == 0x8000 ? Epsilon : Of(x.bits + (IsNegative(x) ? -1 : 1));
        public static Half BitDecrement(Half x) => !IsFinite(x) ? x.bits == 0x7C00 ? MaxValue : x : x.bits == 0 ? Of(0x8001) : Of(x.bits + (IsNegative(x) ? 1 : -1));
        public static Half CreateChecked<T>(T value) where T : System.Numerics.INumberBase<T> => (Half)double.CreateChecked(value);
        public static Half CreateSaturating<T>(T value) where T : System.Numerics.INumberBase<T> => (Half)double.CreateSaturating(value);
        public static Half CreateTruncating<T>(T value) where T : System.Numerics.INumberBase<T> => (Half)double.CreateTruncating(value);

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
''')
    return o.getvalue()

def wide(name, signed):
    other = "UInt128" if signed else "Int128"
    o = io.StringIO()
    w = o.write
    w(f'''    /// <summary>{'A signed' if signed else 'An unsigned'} integer of 128 bits, in two halves.</summary>
    public readonly struct {name} : IComparable, IComparable<{name}>, IEquatable<{name}>, IFormattable, ISpanFormattable
    {{
        readonly ulong low, high;
        public {name}(ulong upper, ulong lower) {{ low = lower; high = upper; }}
        internal ulong Low => low;
        internal ulong High => high;

        public static {name} MinValue => new {name}({'1UL << 63' if signed else '0'}, 0);
        public static {name} MaxValue => new {name}({'long.MaxValue' if signed else 'ulong.MaxValue'}, ulong.MaxValue);
        public static {name} Zero => default;
        public static {name} One => new {name}(0, 1);
''')
    if signed:
        w("        public static Int128 NegativeOne => new Int128(ulong.MaxValue, ulong.MaxValue);\n")
    w("\n")
    for t in ("byte", "char", "ushort", "uint", "ulong", "nuint"):
        w(f"        public static implicit operator {name}({t} value) => new {name}(0, value);\n")
    for t in ("sbyte", "short", "int", "long", "nint"):
        w(f"        public static {'implicit' if signed else 'explicit'} operator {name}({t} value) => new {name}((ulong)((long)value >> 63), (ulong)(long)value);\n")
        if not signed:
            w(f"        public static explicit operator checked UInt128({t} value) => value >= 0 ? new UInt128(0, (ulong)value) : throw Wide.Over();\n")
    for t in ("byte", "sbyte", "char", "short", "ushort", "int", "uint", "long", "ulong", "nint", "nuint"):
        w(f"        public static explicit operator {t}({name} value) => unchecked(({t})value.low);\n")
        w(f"        public static explicit operator checked {t}({name} value) => value == ({name})unchecked(({t})value.low) ? unchecked(({t})value.low) : throw Wide.Over();\n" if signed or t in ("byte", "char", "ushort", "uint", "ulong", "nuint")
          else f"        public static explicit operator checked {t}({name} value) => value.high == 0 ? checked(({t})value.low) : throw Wide.Over();\n")
    if signed:
        w('''        public static explicit operator UInt128(Int128 value) => new UInt128(value.high, value.low);
        public static explicit operator checked UInt128(Int128 value) => (long)value.high >= 0 ? new UInt128(value.high, value.low) : throw Wide.Over();
        public static explicit operator double(Int128 value) => (long)value.high < 0 ? -(double)(UInt128)(-value) : (double)(UInt128)value;
        public static explicit operator Int128(double value) => value < 0 ? value <= -170141183460469231731687303715884105728.0 ? MinValue : -(Int128)(UInt128)(-value) : value >= 170141183460469231731687303715884105728.0 ? MaxValue : (Int128)(UInt128)value;
        public static explicit operator checked Int128(double value) => value < -170141183460469231731687303715884105728.0 || !(value < 170141183460469231731687303715884105728.0) ? throw Wide.Over() : (Int128)value;
        public static explicit operator decimal(Int128 value) => (long)value.high < 0 ? -(decimal)(UInt128)(-value) : (decimal)(UInt128)value;
        public static explicit operator Int128(decimal value) => value < 0 ? -(Int128)(UInt128)(-value) : (Int128)(UInt128)value;
''')
    else:
        w('''        public static explicit operator Int128(UInt128 value) => new Int128(value.high, value.low);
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
''')
    w(f"        public static explicit operator float({name} value) => (float)(double)value;\n")
    w(f"        public static explicit operator {name}(float value) => ({name})(double)value;\n")
    w(f"        public static explicit operator Half({name} value) => (Half)(double)value;\n")
    w(f"        public static explicit operator {name}(Half value) => ({name})(double)value;\n")
    w(f'''
        public static {name} operator +({name} left, {name} right) {{ ulong l = unchecked(left.low + right.low); return new {name}(unchecked(left.high + right.high + (l < left.low ? 1UL : 0)), l); }}
        public static {name} operator -({name} left, {name} right) => new {name}(unchecked(left.high - right.high - (left.low < right.low ? 1UL : 0)), unchecked(left.low - right.low));
        public static {name} operator -({name} value) => default({name}) - value;
        public static {name} operator +({name} value) => value;
        public static {name} operator ~({name} value) => new {name}(~value.high, ~value.low);
        public static {name} operator &({name} left, {name} right) => new {name}(left.high & right.high, left.low & right.low);
        public static {name} operator |({name} left, {name} right) => new {name}(left.high | right.high, left.low | right.low);
        public static {name} operator ^({name} left, {name} right) => new {name}(left.high ^ right.high, left.low ^ right.low);
        public static {name} operator ++({name} value) => value + One;
        public static {name} operator --({name} value) => value - One;
        public static {name} operator checked ++({name} value) => checked(value + One);
        public static {name} operator checked --({name} value) => checked(value - One);
        public static bool operator ==({name} left, {name} right) => left.low == right.low && left.high == right.high;
        public static bool operator !=({name} left, {name} right) => left.low != right.low || left.high != right.high;
        public static bool operator >({name} left, {name} right) => right < left;
        public static bool operator <=({name} left, {name} right) => !(right < left);
        public static bool operator >=({name} left, {name} right) => !(left < right);

        public static {name} operator <<({name} value, int shiftAmount)
        {{
            shiftAmount &= 127;
            if (shiftAmount == 0) return value;
            return shiftAmount >= 64 ? new {name}(value.low << shiftAmount - 64, 0) : new {name}(value.high << shiftAmount | value.low >> 64 - shiftAmount, value.low << shiftAmount);
        }}

        public static {name} operator >>>({name} value, int shiftAmount)
        {{
            shiftAmount &= 127;
            if (shiftAmount == 0) return value;
            return shiftAmount >= 64 ? new {name}(0, value.high >> shiftAmount - 64) : new {name}(value.high >> shiftAmount, value.low >> shiftAmount | value.high << 64 - shiftAmount);
        }}

        public static {name} operator *({name} left, {name} right)
        {{
            ulong high = Math.BigMul(left.low, right.low, out ulong low);
            return new {name}(unchecked(high + left.high * right.low + left.low * right.high), low);
        }}
''')
    if signed:
        w('''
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
        public static Int128 CopySign(Int128 value, Int128 sign) => IsNegative(value) == IsNegative(sign) ? value : value == MinValue ? throw Wide.Over() : -value;
        public static Int128 MaxMagnitude(Int128 x, Int128 y) => Size(x) > Size(y) || Size(x) == Size(y) && !IsNegative(x) ? x : y;
        public static Int128 MinMagnitude(Int128 x, Int128 y) => Size(x) < Size(y) || Size(x) == Size(y) && IsNegative(x) ? x : y;
''')
    else:
        w('''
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
''')
    w(f'''
        public static bool IsEvenInteger({name} value) => (value.low & 1) == 0;
        public static bool IsOddInteger({name} value) => (value.low & 1) != 0;
        public static bool IsPow2({name} value) => PopCount(value) == One{' && !IsNegative(value)' if signed else ''};
        public static {name} PopCount({name} value) => new {name}(0, (ulong)(System.Numerics.BitOperations.PopCount(value.low) + System.Numerics.BitOperations.PopCount(value.high)));
        public static {name} LeadingZeroCount({name} value) => new {name}(0, (ulong)(value.high != 0 ? System.Numerics.BitOperations.LeadingZeroCount(value.high) : 64 + System.Numerics.BitOperations.LeadingZeroCount(value.low)));
        public static {name} TrailingZeroCount({name} value) => new {name}(0, (ulong)(value.low != 0 ? System.Numerics.BitOperations.TrailingZeroCount(value.low) : 64 + System.Numerics.BitOperations.TrailingZeroCount(value.high)));
        public static {name} Log2({name} value) => {'IsNegative(value) ? throw new ArgumentOutOfRangeException("value", "Non-negative number required.") : ' if signed else ''}value == default ? default : new {name}(0, 127 - LeadingZeroCount(value).low);
        public static {name} RotateLeft({name} value, int rotateAmount) => value << rotateAmount | value >>> 128 - rotateAmount;
        public static {name} RotateRight({name} value, int rotateAmount) => value >>> rotateAmount | value << 128 - rotateAmount;
        public static {name} Max({name} x, {name} y) => x >= y ? x : y;
        public static {name} Min({name} x, {name} y) => x <= y ? x : y;
        public static {name} Clamp({name} value, {name} min, {name} max) => min > max ? throw new ArgumentException("'" + min + "' cannot be greater than " + max + ".") : value < min ? min : value > max ? max : value;
        public static ({name} Quotient, {name} Remainder) DivRem({name} left, {name} right) {{ var q = left / right; return (q, left - q * right); }}
        public static {name} CreateChecked<T>(T value) where T : System.Numerics.INumberBase<T> => Wide.{'Signed' if signed else 'Unsigned'}(value, 0);
        public static {name} CreateSaturating<T>(T value) where T : System.Numerics.INumberBase<T> => Wide.{'Signed' if signed else 'Unsigned'}(value, 1);
        public static {name} CreateTruncating<T>(T value) where T : System.Numerics.INumberBase<T> => Wide.{'Signed' if signed else 'Unsigned'}(value, 2);

        public int CompareTo(object value) => value == null ? 1 : value is {name} o ? CompareTo(o) : throw new ArgumentException("Object must be of type {name}.");
        public int CompareTo({name} value) => this < value ? -1 : this == value ? 0 : 1;
        public bool Equals({name} other) => this == other;
        public override bool Equals(object obj) => obj is {name} o && this == o;
        public override int GetHashCode() => HashCode.Combine(low, high);

        public override string ToString() => ToString(null, null);
        public string ToString(string format) => ToString(format, null);
        public string ToString(IFormatProvider provider) => ToString(null, provider);
        public string ToString(string format, IFormatProvider provider) => Wide.Format({'(UInt128)Abs1(this), IsNegative(this)' if signed else 'this, false'}, new UInt128(high, low), format, provider);

        public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format = default, IFormatProvider provider = null)
        {{
            string s = ToString(format.ToString(), provider);
            bool fits = s.TryCopyTo(destination);
            charsWritten = fits ? s.Length : 0;
            return fits;
        }}

        public static {name} Parse(string s) => Parse(s, NumberStyles.Integer, null);
        public static {name} Parse(string s, NumberStyles style) => Parse(s, style, null);
        public static {name} Parse(string s, IFormatProvider provider) => Parse(s, NumberStyles.Integer, provider);
        public static {name} Parse(ReadOnlySpan<char> s, IFormatProvider provider) => Parse(s.ToString(), NumberStyles.Integer, provider);
        public static {name} Parse(ReadOnlySpan<char> s, NumberStyles style = NumberStyles.Integer, IFormatProvider provider = null) => Parse(s.ToString(), style, provider);

        public static {name} Parse(string s, NumberStyles style, IFormatProvider provider)
        {{
            ArgumentNullException.ThrowIfNull(s);
            return Wide.Parse(s, style, provider, {'true' if signed else 'false'}, out var r) switch
            {{
                0 => {'(Int128)r' if signed else 'r'},
                1 => throw new FormatException("The input string '" + s + "' was not in a correct format."),
                _ => throw new OverflowException("Value was either too large or too small for {'an' if signed else 'a'} {name}."),
            }};
        }}

        public static bool TryParse(string s, out {name} result) => TryParse(s, NumberStyles.Integer, null, out result);
        public static bool TryParse(string s, IFormatProvider provider, out {name} result) => TryParse(s, NumberStyles.Integer, provider, out result);
        public static bool TryParse(ReadOnlySpan<char> s, out {name} result) => TryParse(s.ToString(), out result);
        public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format = default, IFormatProvider provider = null) => RustBCL.Further.Put.In(ToString(format.ToString(), provider), utf8Destination, out bytesWritten);
        public static {name} Parse(ReadOnlySpan<byte> utf8Text, IFormatProvider provider) => Parse(RustBCL.Further.Put.Text(utf8Text), provider);
        public static {name} Parse(ReadOnlySpan<byte> utf8Text, NumberStyles style = NumberStyles.Integer, IFormatProvider provider = null) => Parse(RustBCL.Further.Put.Text(utf8Text), style, provider);
        public static bool TryParse(ReadOnlySpan<byte> utf8Text, out {name} result) => TryParse(RustBCL.Further.Put.Text(utf8Text), out result);
        public static bool TryParse(ReadOnlySpan<byte> utf8Text, IFormatProvider provider, out {name} result) => TryParse(RustBCL.Further.Put.Text(utf8Text), provider, out result);
        public static bool TryParse(ReadOnlySpan<byte> utf8Text, NumberStyles style, IFormatProvider provider, out {name} result) => TryParse(RustBCL.Further.Put.Text(utf8Text), style, provider, out result);
        public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider provider, out {name} result) => TryParse(s.ToString(), provider, out result);
        public static bool TryParse(ReadOnlySpan<char> s, NumberStyles style, IFormatProvider provider, out {name} result) => TryParse(s.ToString(), style, provider, out result);

        public static bool TryParse(string s, NumberStyles style, IFormatProvider provider, out {name} result)
        {{
            result = default;
            if (s == null || Wide.Parse(s, style, provider, {'true' if signed else 'false'}, out var r) != 0) return false;
            result = {'(Int128)r' if signed else 'r'};
            return true;
        }}
''')
    if signed:
        w("\n        static Int128 Abs1(Int128 value) => (long)value.high < 0 ? -value : value;\n")
    w("    }\n\n")
    return o.getvalue()

open(os.path.join(here, "Half.cs"), "w", newline="\n").write(half())
open(os.path.join(here, "Wide.cs"), "w", newline="\n").write(HEAD + wide("Int128", True) + wide("UInt128", False).rstrip("\n") + "\n}\n")
