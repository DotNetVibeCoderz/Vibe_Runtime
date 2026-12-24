// System.Numerics.BigInteger: a sign and 32-bit digits, the least first.
// Multiplication and division are the schoolbook ones, which is quick enough up
// to some thousands of digits.

using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace System.Numerics
{
    public readonly struct BigInteger : IComparable, IComparable<BigInteger>, IEquatable<BigInteger>, IFormattable
    {
        static readonly uint[] None = new uint[0];
        readonly int _sign; // -1, 0, 1
        readonly uint[] _digits; // no zeros at the end; null for the default value

        BigInteger(int sign, uint[] digits)
        {
            int n = digits.Length;
            while (n > 0 && digits[n - 1] == 0) n--;
            if (n != digits.Length) Array.Resize(ref digits, n);
            _digits = digits;
            _sign = n == 0 ? 0 : sign;
        }

        uint[] D => _digits ?? None;

        public BigInteger(int value) : this((long)value) { }
        public BigInteger(uint value) : this((ulong)value) { }
        public BigInteger(long value) : this(value < 0 ? -1 : 1, Split(value < 0 ? (ulong)(-(value + 1)) + 1 : (ulong)value)) { }
        public BigInteger(ulong value) : this(1, Split(value)) { }
        public BigInteger(float value) : this((double)value) { }
        public BigInteger(decimal value)
        {
            int[] bits = decimal.GetBits(decimal.Truncate(value));
            this = new BigInteger(bits[3] < 0 ? -1 : 1, new[] { (uint)bits[0], (uint)bits[1], (uint)bits[2] });
        }

        public BigInteger(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) throw new OverflowException(double.IsNaN(value) ? "The value is not a number." : "BigInteger cannot represent infinity.");
            long bits = BitConverter.DoubleToInt64Bits(value);
            int exponent = (int)((bits >> 52) & 0x7FF) - 1075;
            ulong mantissa = (ulong)(bits & 0xFFFFFFFFFFFFF) | (exponent == -1075 ? 0 : 1UL << 52);
            var m = new BigInteger(1, Split(mantissa));
            m = exponent >= 0 ? m << exponent : m >> -exponent;
            this = new BigInteger(value < 0 ? -1 : 1, m.D);
        }

        public BigInteger(byte[] value) : this(new ReadOnlySpan<byte>(value ?? throw new ArgumentNullException(nameof(value)))) { }

        public BigInteger(ReadOnlySpan<byte> value, bool isUnsigned = false, bool isBigEndian = false)
        {
            byte[] b = value.ToArray();
            if (isBigEndian) Array.Reverse(b);
            bool negative = !isUnsigned && b.Length > 0 && (b[b.Length - 1] & 0x80) != 0;
            var digits = new uint[(b.Length + 3) / 4];
            for (int i = 0; i < b.Length; i++) digits[i >> 2] |= (uint)b[i] << ((i & 3) * 8);
            if (negative)
            {
                for (int i = b.Length; i < digits.Length * 4; i++) digits[i >> 2] |= 0xFFu << ((i & 3) * 8);
                Negate(digits);
            }
            this = new BigInteger(negative ? -1 : 1, digits);
        }

        static uint[] Split(ulong v) => v >> 32 != 0 ? new[] { (uint)v, (uint)(v >> 32) } : new[] { (uint)v };

        /// <summary>The two's complement of the digits.</summary>
        static void Negate(uint[] d)
        {
            ulong carry = 1;
            for (int i = 0; i < d.Length; i++) { carry += ~d[i]; d[i] = (uint)carry; carry >>= 32; }
        }

        public static BigInteger Zero => default;
        public static BigInteger One => new BigInteger(1L);
        public static BigInteger MinusOne => new BigInteger(-1L);
        public int Sign => _sign;
        public bool IsZero => _sign == 0;
        public bool IsOne => _sign == 1 && _digits.Length == 1 && _digits[0] == 1;
        public bool IsEven => _sign == 0 || (_digits[0] & 1) == 0;
        public bool IsPowerOfTwo
        {
            get
            {
                if (_sign != 1) return false;
                for (int i = 0; i < _digits.Length - 1; i++) if (_digits[i] != 0) return false;
                uint top = _digits[_digits.Length - 1];
                return (top & (top - 1)) == 0;
            }
        }

        // ---- magnitudes --------------------------------------------------------------

        static int Compare(uint[] a, uint[] b)
        {
            if (a.Length != b.Length) return a.Length < b.Length ? -1 : 1;
            for (int i = a.Length - 1; i >= 0; i--) if (a[i] != b[i]) return a[i] < b[i] ? -1 : 1;
            return 0;
        }

        static uint[] Add(uint[] a, uint[] b)
        {
            if (a.Length < b.Length) (a, b) = (b, a);
            var r = new uint[a.Length + 1];
            ulong carry = 0;
            for (int i = 0; i < a.Length; i++)
            {
                carry += (ulong)a[i] + (i < b.Length ? b[i] : 0);
                r[i] = (uint)carry;
                carry >>= 32;
            }
            r[a.Length] = (uint)carry;
            return r;
        }

        /// <summary>a - b, where a is the greater.</summary>
        static uint[] Subtract(uint[] a, uint[] b)
        {
            var r = new uint[a.Length];
            long borrow = 0;
            for (int i = 0; i < a.Length; i++)
            {
                long v = (long)a[i] - (i < b.Length ? b[i] : 0) - borrow;
                borrow = v < 0 ? 1 : 0;
                r[i] = (uint)v;
            }
            return r;
        }

        static uint[] Multiply(uint[] a, uint[] b)
        {
            var r = new uint[a.Length + b.Length];
            for (int i = 0; i < a.Length; i++)
            {
                ulong carry = 0, x = a[i];
                if (x == 0) continue;
                for (int k = 0; k < b.Length; k++)
                {
                    carry += x * b[k] + r[i + k];
                    r[i + k] = (uint)carry;
                    carry >>= 32;
                }
                r[i + b.Length] = (uint)carry;
            }
            return r;
        }

        /// <summary>Divides in place by one digit; the remainder.</summary>
        static uint DivideBy(uint[] a, uint by)
        {
            ulong rest = 0;
            for (int i = a.Length - 1; i >= 0; i--)
            {
                rest = rest << 32 | a[i];
                a[i] = (uint)(rest / by);
                rest %= by;
            }
            return (uint)rest;
        }

        /// <summary>Knuth's algorithm D.</summary>
        static uint[] Divide(uint[] a, uint[] b, out uint[] rest)
        {
            if (Compare(a, b) < 0) { rest = a; return None; }
            if (b.Length == 1)
            {
                var one = (uint[])a.Clone();
                rest = new[] { DivideBy(one, b[0]) };
                return one;
            }
            int shift = 0;
            while ((b[b.Length - 1] << shift & 0x80000000) == 0) shift++;
            uint[] v = Shifted(b, shift, b.Length), u = Shifted(a, shift, a.Length + 1);
            int n = v.Length, m = u.Length - n - 1;
            var q = new uint[m + 1];
            ulong top = v[n - 1], next = v[n - 2];
            for (int j = m; j >= 0; j--)
            {
                ulong two = (ulong)u[j + n] << 32 | u[j + n - 1], guess = two / top, left = two % top;
                while (guess > uint.MaxValue || guess * next > (left << 32 | u[j + n - 2]))
                {
                    guess--;
                    left += top;
                    if (left > uint.MaxValue) break;
                }
                ulong carry = 0;
                long borrow = 0;
                for (int i = 0; i < n; i++)
                {
                    carry += guess * v[i];
                    long t = (long)u[i + j] - (uint)carry - borrow;
                    carry >>= 32;
                    u[i + j] = (uint)t;
                    borrow = t < 0 ? 1 : 0;
                }
                long last = (long)u[j + n] - (long)carry - borrow;
                u[j + n] = (uint)last;
                if (last < 0)
                {
                    guess--;
                    ulong c = 0;
                    for (int i = 0; i < n; i++) { c += (ulong)u[i + j] + v[i]; u[i + j] = (uint)c; c >>= 32; }
                    u[j + n] += (uint)c;
                }
                q[j] = (uint)guess;
            }
            rest = new uint[n];
            for (int i = 0; i < n; i++) rest[i] = shift == 0 ? u[i] : u[i] >> shift | u[i + 1] << (32 - shift);
            return q;
        }

        static uint[] Shifted(uint[] a, int bits, int length)
        {
            var r = new uint[length];
            uint carry = 0;
            for (int i = 0; i < length; i++)
            {
                uint x = i < a.Length ? a[i] : 0;
                r[i] = bits == 0 ? x : x << bits | carry;
                carry = bits == 0 ? 0 : x >> (32 - bits);
            }
            return r;
        }

        // ---- arithmetic --------------------------------------------------------------

        public static BigInteger operator +(BigInteger left, BigInteger right)
        {
            if (left._sign == 0) return right;
            if (right._sign == 0) return left;
            if (left._sign == right._sign) return new BigInteger(left._sign, Add(left._digits, right._digits));
            int c = Compare(left._digits, right._digits);
            if (c == 0) return default;
            return c > 0 ? new BigInteger(left._sign, Subtract(left._digits, right._digits)) : new BigInteger(right._sign, Subtract(right._digits, left._digits));
        }

        public static BigInteger operator -(BigInteger value) => new BigInteger(-value._sign, value.D);
        public static BigInteger operator +(BigInteger value) => value;
        public static BigInteger operator -(BigInteger left, BigInteger right) => left + -right;
        public static BigInteger operator ++(BigInteger value) => value + One;
        public static BigInteger operator --(BigInteger value) => value - One;
        public static BigInteger operator *(BigInteger left, BigInteger right) => left._sign == 0 || right._sign == 0 ? default : new BigInteger(left._sign * right._sign, Multiply(left._digits, right._digits));

        public static BigInteger DivRem(BigInteger dividend, BigInteger divisor, out BigInteger remainder)
        {
            if (divisor._sign == 0) throw new DivideByZeroException();
            if (dividend._sign == 0) { remainder = default; return default; }
            var q = Divide(dividend._digits, divisor._digits, out uint[] rest);
            remainder = new BigInteger(dividend._sign, rest);
            return new BigInteger(dividend._sign * divisor._sign, q);
        }

        public static (BigInteger Quotient, BigInteger Remainder) DivRem(BigInteger left, BigInteger right) { var q = DivRem(left, right, out var r); return (q, r); }
        public static BigInteger operator /(BigInteger dividend, BigInteger divisor) => DivRem(dividend, divisor, out _);
        public static BigInteger operator %(BigInteger dividend, BigInteger divisor) { DivRem(dividend, divisor, out var r); return r; }
        public static BigInteger Add(BigInteger left, BigInteger right) => left + right;
        public static BigInteger Subtract(BigInteger left, BigInteger right) => left - right;
        public static BigInteger Multiply(BigInteger left, BigInteger right) => left * right;
        public static BigInteger Divide(BigInteger dividend, BigInteger divisor) => dividend / divisor;
        public static BigInteger Remainder(BigInteger dividend, BigInteger divisor) => dividend % divisor;
        public static BigInteger Negate(BigInteger value) => -value;
        public static BigInteger Abs(BigInteger value) => value._sign < 0 ? -value : value;
        public static BigInteger Max(BigInteger left, BigInteger right) => left.CompareTo(right) < 0 ? right : left;
        public static BigInteger Min(BigInteger left, BigInteger right) => left.CompareTo(right) <= 0 ? left : right;

        public static BigInteger Pow(BigInteger value, int exponent)
        {
            if (exponent < 0) throw new ArgumentOutOfRangeException(nameof(exponent), "The number must be greater than or equal to zero.");
            BigInteger r = One;
            for (; exponent != 0; exponent >>= 1, value = exponent != 0 ? value * value : value) if ((exponent & 1) != 0) r *= value;
            return r;
        }

        public static BigInteger ModPow(BigInteger value, BigInteger exponent, BigInteger modulus)
        {
            if (exponent._sign < 0) throw new ArgumentOutOfRangeException(nameof(exponent), "The number must be greater than or equal to zero.");
            BigInteger r = One % modulus;
            value %= modulus;
            foreach (uint digit in exponent.D)
                for (int bit = 0; bit < 32; bit++)
                {
                    if ((digit >> bit & 1) != 0) r = r * value % modulus;
                    value = value * value % modulus;
                }
            return r;
        }

        public static BigInteger GreatestCommonDivisor(BigInteger left, BigInteger right)
        {
            left = Abs(left);
            right = Abs(right);
            while (right._sign != 0) (left, right) = (right, left % right);
            return left;
        }

        public static double Log(BigInteger value) => Log(value, Math.E);
        public static double Log10(BigInteger value) => Log(value, 10);
        public static double Log(BigInteger value, double baseValue)
        {
            if (value._sign <= 0) return value._sign < 0 ? double.NaN : double.NegativeInfinity;
            int extra = Math.Max(0, (value._digits.Length - 2) * 32);
            return (Math.Log((double)(value >> extra)) + extra * Math.Log(2)) / (baseValue == Math.E ? 1 : Math.Log(baseValue));
        }

        // ---- bits: as if in endless two's complement -------------------------------------

        public long GetBitLength()
        {
            if (_sign == 0) return 0;
            uint top = _digits[_digits.Length - 1];
            int n = 0;
            while (top != 0) { n++; top >>= 1; }
            long all = (_digits.Length - 1) * 32L + n;
            return _sign < 0 && (-this).IsPowerOfTwo ? all - 1 : all;
        }

        uint[] Complement(int length)
        {
            var r = new uint[length];
            Array.Copy(D, r, D.Length);
            if (_sign < 0) Negate(r);
            return r;
        }

        static BigInteger FromComplement(uint[] d)
        {
            bool negative = d.Length > 0 && (d[d.Length - 1] & 0x80000000) != 0;
            if (negative) Negate(d);
            return new BigInteger(negative ? -1 : 1, d);
        }

        public static BigInteger operator &(BigInteger left, BigInteger right) => Bits(left, right, 0);
        public static BigInteger operator |(BigInteger left, BigInteger right) => Bits(left, right, 1);
        public static BigInteger operator ^(BigInteger left, BigInteger right) => Bits(left, right, 2);
        public static BigInteger operator ~(BigInteger value) => -(value + One);
        static BigInteger Bits(BigInteger left, BigInteger right, int how)
        {
            int n = Math.Max(left.D.Length, right.D.Length) + 1;
            uint[] a = left.Complement(n), b = right.Complement(n);
            for (int i = 0; i < n; i++) a[i] = how == 0 ? a[i] & b[i] : how == 1 ? a[i] | b[i] : a[i] ^ b[i];
            return FromComplement(a);
        }

        public static BigInteger operator <<(BigInteger value, int shift)
        {
            if (shift < 0) return value >> -shift;
            if (value._sign == 0) return value;
            int whole = shift >> 5;
            var moved = Shifted(value._digits, shift & 31, value._digits.Length + 1);
            var r = new uint[moved.Length + whole];
            Array.Copy(moved, 0, r, whole, moved.Length);
            return new BigInteger(value._sign, r);
        }

        public static BigInteger operator >>(BigInteger value, int shift)
        {
            if (shift < 0) return value << -shift;
            if (value._sign < 0) return ~(~value >> shift); // towards minus infinity
            int whole = shift >> 5, bits = shift & 31, n = value.D.Length - whole;
            if (n <= 0) return default;
            var r = new uint[n];
            for (int i = 0; i < n; i++) r[i] = bits == 0 ? value._digits[i + whole] : value._digits[i + whole] >> bits | (i + 1 < n ? value._digits[i + whole + 1] << (32 - bits) : 0);
            return new BigInteger(1, r);
        }

        public byte[] ToByteArray() => ToByteArray(false, false);
        public bool TryWriteBytes(Span<byte> destination, out int bytesWritten, bool isUnsigned = false, bool isBigEndian = false)
        {
            byte[] all = ToByteArray(isUnsigned, isBigEndian);
            bool fits = all.AsSpan().TryCopyTo(destination);
            bytesWritten = fits ? all.Length : 0;
            return fits;
        }
        public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format = default, IFormatProvider provider = null)
        {
            string all = ToString(format.ToString(), provider);
            bool fits = all.AsSpan().TryCopyTo(destination);
            charsWritten = fits ? all.Length : 0;
            return fits;
        }
        public byte[] ToByteArray(bool isUnsigned = false, bool isBigEndian = false)
        {
            if (isUnsigned && _sign < 0) throw new OverflowException("Negative values do not have an unsigned representation.");
            uint[] d = Complement(D.Length + 1);
            var all = new List<byte>();
            foreach (uint x in d) for (int s = 0; s < 32; s += 8) all.Add((byte)(x >> s));
            byte fill = _sign < 0 ? (byte)0xFF : (byte)0;
            int n = all.Count;
            while (n > 1 && all[n - 1] == fill && (isUnsigned || (all[n - 2] & 0x80) == (fill & 0x80))) n--;
            byte[] r = all.GetRange(0, n).ToArray();
            if (isBigEndian) Array.Reverse(r);
            return r;
        }

        // ---- comparing -------------------------------------------------------------------

        public int CompareTo(BigInteger other)
        {
            if (_sign != other._sign) return _sign < other._sign ? -1 : 1;
            int c = Compare(D, other.D);
            return _sign < 0 ? -c : c;
        }
        public int CompareTo(long other) => CompareTo(new BigInteger(other));
        public int CompareTo(ulong other) => CompareTo(new BigInteger(other));
        public bool Equals(ulong other) => CompareTo(other) == 0;
        public int CompareTo(object obj) => obj == null ? 1 : obj is BigInteger b ? CompareTo(b) : throw new ArgumentException("The parameter must be a BigInteger.", nameof(obj));
        public static int Compare(BigInteger left, BigInteger right) => left.CompareTo(right);
        public bool Equals(BigInteger other) => CompareTo(other) == 0;
        public bool Equals(long other) => CompareTo(other) == 0;
        public override bool Equals(object obj) => obj is BigInteger b && Equals(b);
        public override int GetHashCode()
        {
            int h = _sign;
            foreach (uint d in D) h = h * 31 + (int)d;
            return h;
        }

        public static bool operator ==(BigInteger left, BigInteger right) => left.CompareTo(right) == 0;
        public static bool operator !=(BigInteger left, BigInteger right) => left.CompareTo(right) != 0;
        public static bool operator <(BigInteger left, BigInteger right) => left.CompareTo(right) < 0;
        public static bool operator >(BigInteger left, BigInteger right) => left.CompareTo(right) > 0;
        public static bool operator <=(BigInteger left, BigInteger right) => left.CompareTo(right) <= 0;
        public static bool operator >=(BigInteger left, BigInteger right) => left.CompareTo(right) >= 0;
        public static bool operator ==(BigInteger left, long right) => left.CompareTo(right) == 0;
        public static bool operator !=(BigInteger left, long right) => left.CompareTo(right) != 0;
        public static bool operator <(BigInteger left, long right) => left.CompareTo(right) < 0;
        public static bool operator >(BigInteger left, long right) => left.CompareTo(right) > 0;
        public static bool operator <=(BigInteger left, long right) => left.CompareTo(right) <= 0;
        public static bool operator >=(BigInteger left, long right) => left.CompareTo(right) >= 0;
        public static bool operator ==(long left, BigInteger right) => right.CompareTo(left) == 0;
        public static bool operator !=(long left, BigInteger right) => right.CompareTo(left) != 0;
        public static bool operator <(long left, BigInteger right) => right.CompareTo(left) > 0;
        public static bool operator >(long left, BigInteger right) => right.CompareTo(left) < 0;
        public static bool operator <=(long left, BigInteger right) => right.CompareTo(left) >= 0;
        public static bool operator >=(long left, BigInteger right) => right.CompareTo(left) <= 0;

        // ---- conversions -----------------------------------------------------------------

        public static bool operator ==(BigInteger left, ulong right) => left.CompareTo(right) == 0;
        public static bool operator !=(BigInteger left, ulong right) => left.CompareTo(right) != 0;
        public static bool operator <(BigInteger left, ulong right) => left.CompareTo(right) < 0;
        public static bool operator >(BigInteger left, ulong right) => left.CompareTo(right) > 0;
        public static bool operator <=(BigInteger left, ulong right) => left.CompareTo(right) <= 0;
        public static bool operator >=(BigInteger left, ulong right) => left.CompareTo(right) >= 0;
        public static bool operator ==(ulong left, BigInteger right) => 0 == right.CompareTo(left);
        public static bool operator !=(ulong left, BigInteger right) => 0 != right.CompareTo(left);
        public static bool operator <(ulong left, BigInteger right) => 0 < right.CompareTo(left);
        public static bool operator >(ulong left, BigInteger right) => 0 > right.CompareTo(left);
        public static bool operator <=(ulong left, BigInteger right) => 0 <= right.CompareTo(left);
        public static bool operator >=(ulong left, BigInteger right) => 0 >= right.CompareTo(left);

        public static bool IsEvenInteger(BigInteger value) => value.IsEven;
        public static bool IsOddInteger(BigInteger value) => !value.IsEven;
        public static BigInteger Clamp(BigInteger value, BigInteger min, BigInteger max) => min > max ? throw new ArgumentException("'" + min + "' cannot be greater than " + max + ".") : value < min ? min : value > max ? max : value;
        public static BigInteger MaxMagnitude(BigInteger x, BigInteger y) { int c = Abs(x).CompareTo(Abs(y)); return c > 0 || c == 0 && x._sign > 0 ? x : y; }
        public static BigInteger MinMagnitude(BigInteger x, BigInteger y) { int c = Abs(x).CompareTo(Abs(y)); return c < 0 || c == 0 && x._sign < 0 ? x : y; }

        public static implicit operator BigInteger(char value) => new BigInteger((ulong)value);
        public static implicit operator BigInteger(nint value) => new BigInteger((long)value);
        public static implicit operator BigInteger(nuint value) => new BigInteger((ulong)value);
        public static explicit operator char(BigInteger value) => checked((char)(int)value);
        public static explicit operator nint(BigInteger value) => (nint)(long)value;
        public static explicit operator nuint(BigInteger value) => (nuint)(ulong)value;
        public static explicit operator BigInteger(Complex value) => value.Imaginary != 0 ? throw new OverflowException("Arithmetic operation resulted in an overflow.") : new BigInteger(value.Real);
        public static implicit operator BigInteger(byte value) => new BigInteger((long)value);
        public static implicit operator BigInteger(sbyte value) => new BigInteger((long)value);
        public static implicit operator BigInteger(short value) => new BigInteger((long)value);
        public static implicit operator BigInteger(ushort value) => new BigInteger((long)value);
        public static implicit operator BigInteger(int value) => new BigInteger((long)value);
        public static implicit operator BigInteger(uint value) => new BigInteger((ulong)value);
        public static implicit operator BigInteger(long value) => new BigInteger(value);
        public static implicit operator BigInteger(ulong value) => new BigInteger(value);
        public static explicit operator BigInteger(float value) => new BigInteger(value);
        public static explicit operator BigInteger(double value) => new BigInteger(value);
        public static explicit operator BigInteger(decimal value) => new BigInteger(value);

        ulong Low(string what, ulong most, ulong least)
        {
            var d = D;
            ulong v = d.Length == 0 ? 0 : d.Length == 1 ? d[0] : (ulong)d[1] << 32 | d[0];
            if (d.Length > 2 || v > (_sign < 0 ? least : most)) throw new OverflowException("Value was either too large or too small for " + what + ".");
            return v;
        }
        long Signed(string what, ulong most) { ulong v = Low(what, most, most + 1); return _sign < 0 ? -(long)(v - 1) - 1 : (long)v; }

        public static explicit operator sbyte(BigInteger value) => checked((sbyte)(int)value);
        public static explicit operator byte(BigInteger value) => checked((byte)(int)value);
        public static explicit operator short(BigInteger value) => checked((short)(int)value);
        public static explicit operator ushort(BigInteger value) => checked((ushort)(int)value);
        public static explicit operator int(BigInteger value) => value._sign == 0 ? 0 : (int)value.Signed("an Int32", int.MaxValue);
        public static explicit operator uint(BigInteger value) => (uint)value.Low("a UInt32", uint.MaxValue, 0);
        public static explicit operator long(BigInteger value) => value._sign == 0 ? 0 : value.Signed("an Int64", long.MaxValue);
        public static explicit operator ulong(BigInteger value) => value.Low("a UInt64", ulong.MaxValue, 0);
        public static explicit operator float(BigInteger value) => (float)(double)value;
        public static explicit operator double(BigInteger value) => value._sign == 0 ? 0 : value.D.Length <= 2 ? value._sign * (double)value.Low("", ulong.MaxValue, ulong.MaxValue) : double.Parse(value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture);
        public static explicit operator decimal(BigInteger value)
        {
            var d = value.D;
            if (d.Length > 3) throw new OverflowException("Value was either too large or too small for a Decimal.");
            return new decimal(d.Length > 0 ? (int)d[0] : 0, d.Length > 1 ? (int)d[1] : 0, d.Length > 2 ? (int)d[2] : 0, value._sign < 0, 0);
        }

        // ---- text ------------------------------------------------------------------------

        public static BigInteger Parse(string value) => Parse(value, NumberStyles.Integer, null);
        public static BigInteger Parse(string value, IFormatProvider provider) => Parse(value, NumberStyles.Integer, provider);
        public static BigInteger Parse(string value, NumberStyles style) => Parse(value, style, null);
        public static BigInteger Parse(string value, NumberStyles style, IFormatProvider provider)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            return TryParse(value, style, provider, out var r) ? r : throw new FormatException("The value could not be parsed.");
        }
        public static BigInteger Parse(ReadOnlySpan<char> value, NumberStyles style = NumberStyles.Integer, IFormatProvider provider = null) => Parse(value.ToString(), style, provider);
        public static bool TryParse(string value, out BigInteger result) => TryParse(value, NumberStyles.Integer, null, out result);
        public static bool TryParse(ReadOnlySpan<char> value, out BigInteger result) => TryParse(value.ToString(), NumberStyles.Integer, null, out result);
        public static bool TryParse(ReadOnlySpan<char> value, NumberStyles style, IFormatProvider provider, out BigInteger result) => TryParse(value.ToString(), style, provider, out result);
        public static bool TryParse(string value, IFormatProvider provider, out BigInteger result) => TryParse(value, NumberStyles.Integer, provider, out result);
        public static bool TryParse(ReadOnlySpan<char> value, IFormatProvider provider, out BigInteger result) => TryParse(value.ToString(), NumberStyles.Integer, provider, out result);
        public static BigInteger Parse(ReadOnlySpan<char> value, IFormatProvider provider) => Parse(value.ToString(), NumberStyles.Integer, provider);
        public static bool TryParse(string value, NumberStyles style, IFormatProvider provider, out BigInteger result)
        {
            result = default;
            if (value == null) return false;
            if ((style & (NumberStyles.AllowHexSpecifier | NumberStyles.AllowBinarySpecifier)) != 0)
            {
                string t = (style & NumberStyles.AllowLeadingWhite) != 0 ? value.TrimStart() : value;
                if ((style & NumberStyles.AllowTrailingWhite) != 0) t = t.TrimEnd();
                if (t.Length == 0) return false;
                int bits = (style & NumberStyles.AllowHexSpecifier) != 0 ? 4 : 1, size = t.Length * bits;
                var bytes = new byte[size / 8 + 1];
                bool minus = false;
                for (int i = 0; i < t.Length; i++)
                {
                    int x = Uri.IsHexDigit(t[i]) ? Uri.FromHex(t[i]) : 16, at = size - (i + 1) * bits;
                    if (x >= 1 << bits) return false;
                    if (i == 0) minus = x >> bits - 1 != 0; // the top digit has the sign
                    bytes[at >> 3] |= (byte)(x << (at & 7));
                }
                if (minus) for (int at = size; at < bytes.Length * 8; at++) bytes[at >> 3] |= (byte)(1 << (at & 7));
                result = new BigInteger(bytes);
                return true;
            }
            // Its sign, how many digits are before the point, and the digits.
            string s = Written(value, (int)style, provider);
            if (s == null) return false;
            bool negative = s[0] == '-';
            int gap = s.IndexOf(' '), whole = int.Parse(s.AsSpan(1, gap - 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            s = s.Substring(gap + 1);
            if (whole < s.Length) return false;
            if (s.Length == 0) return true;
            s = s.PadRight(whole, '0');
            var digits = new uint[s.Length / 9 + 2];
            int used = 0;
            for (int at = 0; at < s.Length;)
            {
                int n = Math.Min(9, s.Length - at);
                if (at == 0 && s.Length % 9 != 0) n = s.Length % 9;
                ulong carry = 0;
                uint scale = 1;
                for (int i = 0; i < n; i++)
                {
                    char c = s[at + i];
                    if (c < '0' || c > '9') return false;
                    carry = carry * 10 + (uint)(c - '0');
                    scale *= 10;
                }
                for (int i = 0; i < used; i++) { carry += (ulong)digits[i] * scale; digits[i] = (uint)carry; carry >>= 32; }
                if (carry != 0) digits[used++] = (uint)carry;
                at += n;
            }
            result = new BigInteger(negative ? -1 : 1, digits);
            return true;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.InternalCall)]
        static extern string Written(string text, int style, IFormatProvider provider);

        string Decimals()
        {
            if (_sign == 0) return "0";
            var d = (uint[])_digits.Clone();
            var parts = new List<uint>();
            int n = d.Length;
            while (n > 0)
            {
                ulong rest = 0;
                for (int i = n - 1; i >= 0; i--) { rest = rest << 32 | d[i]; d[i] = (uint)(rest / 1000000000); rest %= 1000000000; }
                parts.Add((uint)rest);
                while (n > 0 && d[n - 1] == 0) n--;
            }
            var sb = new StringBuilder();
            sb.Append(parts[parts.Count - 1].ToString(CultureInfo.InvariantCulture));
            for (int i = parts.Count - 2; i >= 0; i--) sb.Append(parts[i].ToString("D9", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        public override string ToString() => (_sign < 0 ? "-" : "") + Decimals();
        public string ToString(IFormatProvider provider) => ToString();
        public string ToString(string format) => ToString(format, null);
        public string ToString(string format, IFormatProvider provider)
        {
            char kind = string.IsNullOrEmpty(format) ? 'G' : char.ToUpperInvariant(format[0]);
            int digits = format != null && format.Length > 1 && int.TryParse(format.Substring(1), out int p) ? p : -1;
            string sign = _sign < 0 ? "-" : "";
            switch (kind)
            {
                case 'G': case 'R': return ToString();
                case 'D': return sign + Decimals().PadLeft(Math.Max(digits, 0), '0');
                case 'X':
                    var hex = new StringBuilder();
                    byte[] b = ToByteArray();
                    for (int i = b.Length - 1; i >= 0; i--) hex.Append(b[i].ToString(format[0] == 'x' ? "x2" : "X2"));
                    // one digit less when the sign still shows
                    string h = hex.ToString();
                    if (h.Length > 1 && (h[0] == '0' && h[1] < '8' || (h[0] == 'F' || h[0] == 'f') && h[1] >= '8')) h = h.Substring(1);
                    return h.PadLeft(Math.Max(digits, 0), _sign < 0 ? (format[0] == 'x' ? 'f' : 'F') : '0');
                case 'N':
                case 'F':
                    var info = NumberFormatInfo.GetInstance(provider);
                    string s = Decimals();
                    if (kind == 'N') for (int i = s.Length - 3; i > 0; i -= 3) s = s.Insert(i, info.NumberGroupSeparator);
                    int after = digits < 0 ? info.NumberDecimalDigits : digits;
                    return sign + s + (after > 0 ? info.NumberDecimalSeparator + new string('0', after) : "");
                default: throw new FormatException("Format specifier was invalid.");
            }
        }
    }

}
