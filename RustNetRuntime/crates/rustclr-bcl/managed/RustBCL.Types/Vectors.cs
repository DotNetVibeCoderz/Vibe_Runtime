// System.Numerics.Vector: sixteen bytes seen as numbers. IsHardwareAccelerated
// stays false, but plenty of code uses Vector<T> without asking, so here the
// operations are the real ones. The common ones are done eight bytes at a time
// by the runtime (src/vectors.rs), the others one lane at a time.

using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace System.Numerics
{
    /// <summary>What the runtime does itself, with the lanes in eight bytes.</summary>
    static class Halves
    {
        internal const int Add = 0, Subtract = 1, Multiply = 2, Divide = 3, Max = 4, Min = 5, Same = 6, Less = 7, LessOrSame = 8, Sum = 9;

        [MethodImpl((short)MethodImplOptions.InternalCall)]
        static extern ulong Do(int what, ulong x, ulong y);

        internal static Vector<T> Both<T>(int what, Vector<T> x, Vector<T> y)
        {
            what |= Kind<T>.Of;
            if (what < 0) Vector.Known<T>();
            return new(Do(what, x._0, y._0), Do(what, x._1, y._1));
        }

        internal static T Total<T>(Vector<T> x)
        {
            ulong sum = Do(Kind<T>.Of | Sum, x._0, x._1);
            return Unsafe.As<ulong, T>(ref sum);
        }
    }

    static class Kind<T>
    {
        /// <summary>Sixteen times the number of T in vectors.rs, or less than nothing.</summary>
        internal static readonly int Of =
            typeof(T) == typeof(float) ? 0 : typeof(T) == typeof(double) ? 16 : typeof(T) == typeof(sbyte) ? 32 : typeof(T) == typeof(byte) ? 48
            : typeof(T) == typeof(short) ? 64 : typeof(T) == typeof(ushort) ? 80 : typeof(T) == typeof(int) ? 96 : typeof(T) == typeof(uint) ? 112
            : typeof(T) == typeof(long) ? 128 : typeof(T) == typeof(ulong) ? 144 : typeof(T) == typeof(nint) ? Unsafe.SizeOf<nint>() == 8 ? 128 : 96
            : typeof(T) == typeof(nuint) ? Unsafe.SizeOf<nuint>() == 8 ? 144 : 112 : int.MinValue;
        internal static readonly bool Real = Of is 0 or 16;
        internal static readonly int Lanes = Of < 0 ? 0 : 16 / Unsafe.SizeOf<T>();
    }

    /// <summary>What a lane of type T can do. T of Vector&lt;T&gt; has no constraint, so the
    /// arithmetic is found by the type once and kept.</summary>
    abstract class Lane<T>
    {
        static Lane<T> _of;
        public static Lane<T> Of => _of ??= Choose() ?? throw new NotSupportedException("Specified type is not supported");

        static Lane<T> Choose()
        {
            object lane = null;
            if (typeof(T) == typeof(float)) lane = new RealLane<float>();
            else if (typeof(T) == typeof(double)) lane = new RealLane<double>();
            else if (typeof(T) == typeof(int)) lane = new WholeLane<int>();
            else if (typeof(T) == typeof(uint)) lane = new WholeLane<uint>();
            else if (typeof(T) == typeof(long)) lane = new WholeLane<long>();
            else if (typeof(T) == typeof(ulong)) lane = new WholeLane<ulong>();
            else if (typeof(T) == typeof(short)) lane = new WholeLane<short>();
            else if (typeof(T) == typeof(ushort)) lane = new WholeLane<ushort>();
            else if (typeof(T) == typeof(sbyte)) lane = new WholeLane<sbyte>();
            else if (typeof(T) == typeof(byte)) lane = new WholeLane<byte>();
            else if (typeof(T) == typeof(nint)) lane = new WholeLane<nint>();
            else if (typeof(T) == typeof(nuint)) lane = new WholeLane<nuint>();
            return (Lane<T>)lane;
        }

        public abstract T One { get; }
        public abstract T From(int value);
        public abstract T Add(T x, T y);
        public abstract T Subtract(T x, T y);
        public abstract T Multiply(T x, T y);
        public abstract T Divide(T x, T y);
        public abstract T Negate(T x);
        public abstract T Abs(T x);
        public abstract T Max(T x, T y);
        public abstract T Min(T x, T y);
        public abstract T MaxNumber(T x, T y);
        public abstract T MinNumber(T x, T y);
        public abstract T MaxMagnitude(T x, T y);
        public abstract T MinMagnitude(T x, T y);
        public abstract T CopySign(T x, T sign);
        public abstract T Root(T x);
        public abstract bool Same(T x, T y);
        public abstract bool Less(T x, T y);
        public abstract bool LessOrSame(T x, T y);
        public abstract bool NaN(T x);
        public abstract bool Infinite(T x);
        public abstract bool Negative(T x);
        public abstract bool Integer(T x);
        public abstract bool Odd(T x);
        public abstract bool Subnormal(T x);
        public abstract T ShiftLeft(T x, int by);
        public abstract T ShiftRight(T x, int by);
        public abstract T ShiftRightUnsigned(T x, int by);
        public abstract T AddSaturate(T x, T y);
        public abstract T SubtractSaturate(T x, T y);
        public abstract string Text(T x, string format, IFormatProvider provider);
    }

    abstract class NumberLane<T> : Lane<T> where T : INumber<T>, IMinMaxValue<T>
    {
        public override T One => T.One;
        public override T From(int value) => T.CreateTruncating(value);
        public override T Add(T x, T y) => unchecked(x + y);
        public override T Subtract(T x, T y) => unchecked(x - y);
        public override T Multiply(T x, T y) => unchecked(x * y);
        public override T Divide(T x, T y) => unchecked(x / y);
        public override T Negate(T x) => unchecked(T.Zero - x);
        public override T Max(T x, T y) => T.Max(x, y);
        public override T Min(T x, T y) => T.Min(x, y);
        public override T MaxNumber(T x, T y) => T.MaxNumber(x, y);
        public override T MinNumber(T x, T y) => T.MinNumber(x, y);
        public override T MaxMagnitude(T x, T y) => T.MaxMagnitude(x, y);
        public override T MinMagnitude(T x, T y) => T.MinMagnitude(x, y);
        public override bool Same(T x, T y) => x == y;
        public override bool Less(T x, T y) => x < y;
        public override bool LessOrSame(T x, T y) => x <= y;
        public override string Text(T x, string format, IFormatProvider provider) => x.ToString(format, provider);
    }

    sealed class WholeLane<T> : NumberLane<T> where T : unmanaged, IBinaryInteger<T>, IMinMaxValue<T>
    {
        static readonly bool Signed = T.MinValue != T.Zero;

        // The least number has no other side: it stays what it is, as in a vector register.
        public override T Abs(T x) => x < T.Zero ? unchecked(T.Zero - x) : x;
        public override T CopySign(T x, T sign) => Signed && x < T.Zero != sign < T.Zero ? unchecked(T.Zero - x) : x;
        public override T Root(T x) => T.CreateTruncating(Math.Sqrt(double.CreateTruncating(x)));
        public override bool NaN(T x) => false;
        public override bool Infinite(T x) => false;
        public override bool Negative(T x) => x < T.Zero;
        public override bool Integer(T x) => true;
        public override bool Odd(T x) => (x & T.One) != T.Zero;
        public override bool Subnormal(T x) => false;
        static int Within(int by) => by & Unsafe.SizeOf<T>() * 8 - 1;
        public override T ShiftLeft(T x, int by) => x << Within(by);
        public override T ShiftRight(T x, int by) => x >> Within(by);
        public override T ShiftRightUnsigned(T x, int by) => x >>> Within(by);

        public override T AddSaturate(T x, T y)
        {
            T sum = unchecked(x + y);
            if (!Signed) return sum < x ? T.MaxValue : sum;
            return x < T.Zero == y < T.Zero && sum < T.Zero != x < T.Zero ? x < T.Zero ? T.MinValue : T.MaxValue : sum;
        }

        public override T SubtractSaturate(T x, T y)
        {
            T rest = unchecked(x - y);
            if (!Signed) return y > x ? T.Zero : rest;
            return x < T.Zero != y < T.Zero && rest < T.Zero != x < T.Zero ? x < T.Zero ? T.MinValue : T.MaxValue : rest;
        }
    }

    sealed class RealLane<T> : NumberLane<T> where T : unmanaged, IBinaryFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        public override T Negate(T x) => -x;
        public override T Abs(T x) => T.Abs(x);
        public override T CopySign(T x, T sign) => T.CopySign(x, sign);
        public override T Root(T x) => T.Sqrt(x);
        public override bool NaN(T x) => T.IsNaN(x);
        public override bool Infinite(T x) => T.IsInfinity(x);
        public override bool Negative(T x) => T.IsNegative(x);
        public override bool Integer(T x) => T.IsInteger(x);
        public override bool Odd(T x) => T.IsOddInteger(x);
        public override bool Subnormal(T x) => T.IsSubnormal(x);
        public override T AddSaturate(T x, T y) => x + y;
        public override T SubtractSaturate(T x, T y) => x - y;

        // On the bits, as a register does it.
        public override T ShiftLeft(T x, int by) => typeof(T) == typeof(float)
            ? Unsafe.BitCast<int, T>(Unsafe.BitCast<T, int>(x) << by) : Unsafe.BitCast<long, T>(Unsafe.BitCast<T, long>(x) << by);
        public override T ShiftRight(T x, int by) => typeof(T) == typeof(float)
            ? Unsafe.BitCast<int, T>(Unsafe.BitCast<T, int>(x) >> by) : Unsafe.BitCast<long, T>(Unsafe.BitCast<T, long>(x) >> by);
        public override T ShiftRightUnsigned(T x, int by) => typeof(T) == typeof(float)
            ? Unsafe.BitCast<int, T>(Unsafe.BitCast<T, int>(x) >>> by) : Unsafe.BitCast<long, T>(Unsafe.BitCast<T, long>(x) >>> by);
    }

    /// <summary>Sixteen bytes on every machine, so a T of four bytes has four lanes.</summary>
    public readonly struct Vector<T> : IEquatable<Vector<T>>, IFormattable
    {
        internal readonly ulong _0, _1;

        internal Vector(ulong low, ulong high) { _0 = low; _1 = high; }

        public Vector(T value)
        {
            Vector.Known<T>();
            ulong all = 0;
            Unsafe.As<ulong, T>(ref all) = value;
            _0 = _1 = Unsafe.SizeOf<T>() switch { 1 => all * 0x0101010101010101, 2 => all * 0x0001000100010001, 4 => all | all << 32, _ => all };
        }
        public Vector(T[] values) : this(values, 0) { }
        public Vector(T[] values, int index)
        {
            if (values == null) throw new NullReferenceException();
            if (index < 0 || values.Length - index < Count) throw new ArgumentOutOfRangeException(nameof(index), "Index was out of range. Must be non-negative and less than the size of the collection.");
            ref byte at = ref Unsafe.As<T, byte>(ref values[index]);
            _0 = Unsafe.ReadUnaligned<ulong>(ref at);
            _1 = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref at, 8));
        }
        public Vector(ReadOnlySpan<T> values)
        {
            if (values.Length < Count) throw new ArgumentOutOfRangeException(nameof(values));
            ref byte at = ref Unsafe.As<T, byte>(ref Runtime.InteropServices.MemoryMarshal.GetReference(values));
            _0 = Unsafe.ReadUnaligned<ulong>(ref at);
            _1 = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref at, 8));
        }
        public Vector(Span<T> values) : this((ReadOnlySpan<T>)values) { }
        public Vector(ReadOnlySpan<byte> values)
        {
            Vector.Known<T>();
            if (values.Length < 16) throw new ArgumentOutOfRangeException(nameof(values));
            _0 = Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(values);
            _1 = Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(values.Slice(8));
        }

        internal static ref T At(ref Vector<T> v, int lane) => ref Unsafe.Add(ref Unsafe.As<Vector<T>, T>(ref v), lane);

        public static bool IsSupported => Kind<T>.Of >= 0;
        public static int Count
        {
            get
            {
                int lanes = Kind<T>.Lanes;
                if (lanes == 0) Vector.Known<T>();
                return lanes;
            }
        }
        public static Vector<T> Zero
        {
            get
            {
                Vector.Known<T>();
                return default;
            }
        }
        public static Vector<T> One => new(Lane<T>.Of.One);
        public static Vector<T> AllBitsSet
        {
            get
            {
                Vector.Known<T>();
                return new(ulong.MaxValue, ulong.MaxValue);
            }
        }
        public static Vector<T> Indices
        {
            get
            {
                Vector<T> v = default;
                for (int i = 0; i < Count; i++) At(ref v, i) = Lane<T>.Of.From(i);
                return v;
            }
        }

        public T this[int index]
        {
            get
            {
                if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
                int at = index * Unsafe.SizeOf<T>();
                ulong half = (at < 8 ? _0 : _1) >> (at & 7) * 8;
                return Unsafe.As<ulong, T>(ref half);
            }
        }

        public static Vector<T> operator +(Vector<T> left, Vector<T> right) => Halves.Both(Halves.Add, left, right);
        public static Vector<T> operator -(Vector<T> left, Vector<T> right) => Halves.Both(Halves.Subtract, left, right);
        public static Vector<T> operator *(Vector<T> left, Vector<T> right) => Halves.Both(Halves.Multiply, left, right);
        public static Vector<T> operator /(Vector<T> left, Vector<T> right)
        {
            if (Kind<T>.Real) return Halves.Both(Halves.Divide, left, right);
            var lane = Lane<T>.Of; // which refuses to divide by zero
            for (int i = 0; i < Count; i++) At(ref left, i) = lane.Divide(At(ref left, i), At(ref right, i));
            return left;
        }
        public static Vector<T> operator *(Vector<T> value, T factor) => value * new Vector<T>(factor);
        public static Vector<T> operator *(T factor, Vector<T> value) => value * new Vector<T>(factor);
        public static Vector<T> operator /(Vector<T> left, T right) => left / new Vector<T>(right);
        public static Vector<T> operator +(Vector<T> value) => value;
        public static Vector<T> operator -(Vector<T> value) => Vector.Each(value, static x => Lane<T>.Of.Negate(x));
        public static Vector<T> operator <<(Vector<T> value, int shiftCount)
        {
            for (int i = 0; i < Count; i++) At(ref value, i) = Lane<T>.Of.ShiftLeft(At(ref value, i), shiftCount);
            return value;
        }
        public static Vector<T> operator >>(Vector<T> value, int shiftCount)
        {
            for (int i = 0; i < Count; i++) At(ref value, i) = Lane<T>.Of.ShiftRight(At(ref value, i), shiftCount);
            return value;
        }
        public static Vector<T> operator >>>(Vector<T> value, int shiftCount)
        {
            for (int i = 0; i < Count; i++) At(ref value, i) = Lane<T>.Of.ShiftRightUnsigned(At(ref value, i), shiftCount);
            return value;
        }
        public static Vector<T> operator &(Vector<T> left, Vector<T> right) => new(left._0 & right._0, left._1 & right._1);
        public static Vector<T> operator |(Vector<T> left, Vector<T> right) => new(left._0 | right._0, left._1 | right._1);
        public static Vector<T> operator ^(Vector<T> left, Vector<T> right) => new(left._0 ^ right._0, left._1 ^ right._1);
        public static Vector<T> operator ~(Vector<T> value) => new(~value._0, ~value._1);
        public static bool operator ==(Vector<T> left, Vector<T> right) => Vector.EqualsAll(left, right);
        public static bool operator !=(Vector<T> left, Vector<T> right) => !Vector.EqualsAll(left, right);

        public static explicit operator Vector<byte>(Vector<T> value) => new(value._0, value._1);
        public static explicit operator Vector<sbyte>(Vector<T> value) => new(value._0, value._1);
        public static explicit operator Vector<short>(Vector<T> value) => new(value._0, value._1);
        public static explicit operator Vector<ushort>(Vector<T> value) => new(value._0, value._1);
        public static explicit operator Vector<int>(Vector<T> value) => new(value._0, value._1);
        public static explicit operator Vector<uint>(Vector<T> value) => new(value._0, value._1);
        public static explicit operator Vector<long>(Vector<T> value) => new(value._0, value._1);
        public static explicit operator Vector<ulong>(Vector<T> value) => new(value._0, value._1);
        public static explicit operator Vector<nint>(Vector<T> value) => new(value._0, value._1);
        public static explicit operator Vector<nuint>(Vector<T> value) => new(value._0, value._1);
        public static explicit operator Vector<float>(Vector<T> value) => new(value._0, value._1);
        public static explicit operator Vector<double>(Vector<T> value) => new(value._0, value._1);

        public void CopyTo(T[] destination) => CopyTo(destination, 0);
        public void CopyTo(T[] destination, int startIndex)
        {
            if (destination == null) throw new NullReferenceException();
            if ((uint)startIndex >= (uint)destination.Length) throw new ArgumentOutOfRangeException(nameof(startIndex), "Index was out of range. Must be non-negative and less than the size of the collection.");
            if (destination.Length - startIndex < Count) throw new ArgumentException("Destination is too short.", nameof(destination));
            Vector<T> v = this;
            for (int i = 0; i < Count; i++) destination[startIndex + i] = At(ref v, i);
        }
        public void CopyTo(Span<T> destination)
        {
            if (!TryCopyTo(destination)) throw new ArgumentException("Destination is too short.", nameof(destination));
        }
        public void CopyTo(Span<byte> destination)
        {
            if (!TryCopyTo(destination)) throw new ArgumentException("Destination is too short.", nameof(destination));
        }
        public bool TryCopyTo(Span<T> destination)
        {
            if (destination.Length < Count) return false;
            Vector<T> v = this;
            for (int i = 0; i < Count; i++) destination[i] = At(ref v, i);
            return true;
        }
        public bool TryCopyTo(Span<byte> destination)
        {
            Vector.Known<T>();
            if (destination.Length < 16) return false;
            Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(destination, _0);
            Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(destination.Slice(8), _1);
            return true;
        }

        public override bool Equals(object obj) => obj is Vector<T> other && Equals(other);
        public bool Equals(Vector<T> other)
        {
            Vector<T> v = this;
            for (int i = 0; i < Count; i++) if (!EqualityComparer<T>.Default.Equals(At(ref v, i), At(ref other, i))) return false;
            return true;
        }
        public override int GetHashCode()
        {
            var hash = new HashCode();
            Vector<T> v = this;
            for (int i = 0; i < Count; i++) hash.Add(At(ref v, i));
            return hash.ToHashCode();
        }
        public override string ToString() => ToString("G", CultureInfo.CurrentCulture);
        public string ToString(string format) => ToString(format, CultureInfo.CurrentCulture);
        public string ToString(string format, IFormatProvider formatProvider)
        {
            string between = NumberFormatInfo.GetInstance(formatProvider).NumberGroupSeparator + " ";
            var text = new StringBuilder("<");
            Vector<T> v = this;
            for (int i = 0; i < Count; i++) text.Append(i == 0 ? "" : between).Append(Lane<T>.Of.Text(At(ref v, i), format, formatProvider));
            return text.Append('>').ToString();
        }
    }

    public static unsafe class Vector
    {
        public static bool IsHardwareAccelerated => false;

        internal static void Known<T>()
        {
            if (Kind<T>.Of < 0) throw new NotSupportedException("Specified type is not supported");
        }

        // ---- one lane at a time

        internal static Vector<T> Each<T>(Vector<T> v, Func<T, T> does)
        {
            for (int i = 0; i < Vector<T>.Count; i++) Vector<T>.At(ref v, i) = does(Vector<T>.At(ref v, i));
            return v;
        }
        static Vector<T> Each<T>(Vector<T> v, Vector<T> w, Func<T, T, T> does)
        {
            for (int i = 0; i < Vector<T>.Count; i++) Vector<T>.At(ref v, i) = does(Vector<T>.At(ref v, i), Vector<T>.At(ref w, i));
            return v;
        }
        static Vector<T> Each<T>(Vector<T> v, Vector<T> w, Vector<T> x, Func<T, T, T, T> does)
        {
            for (int i = 0; i < Vector<T>.Count; i++) Vector<T>.At(ref v, i) = does(Vector<T>.At(ref v, i), Vector<T>.At(ref w, i), Vector<T>.At(ref x, i));
            return v;
        }
        static Vector<TTo> Into<TFrom, TTo>(Vector<TFrom> v, Func<TFrom, TTo> does)
        {
            Vector<TTo> r = default;
            for (int i = 0; i < Vector<TTo>.Count; i++) Vector<TTo>.At(ref r, i) = does(Vector<TFrom>.At(ref v, i));
            return r;
        }
        /// <summary>All bits of a lane set where it is so.</summary>
        static Vector<T> Where<T>(Vector<T> v, Func<T, bool> so)
        {
            Vector<T> r = default, all = Vector<T>.AllBitsSet;
            for (int i = 0; i < Vector<T>.Count; i++) if (so(Vector<T>.At(ref v, i))) Vector<T>.At(ref r, i) = Vector<T>.At(ref all, i);
            return r;
        }
        static int HowMany<T>(Vector<T> v, Vector<T> w, Func<T, T, bool> so)
        {
            int n = 0;
            for (int i = 0; i < Vector<T>.Count; i++) if (so(Vector<T>.At(ref v, i), Vector<T>.At(ref w, i))) n++;
            return n;
        }

        // ---- made and taken apart

        public static Vector<T> Create<T>(T value) => new(value);
        public static Vector<T> Create<T>(ReadOnlySpan<T> values) => new(values);
        public static Vector<T> CreateScalar<T>(T value) => WithElement(Vector<T>.Zero, 0, value);
        public static Vector<T> CreateScalarUnsafe<T>(T value) => WithElement(Vector<T>.Zero, 0, value);
        public static Vector<T> CreateSequence<T>(T start, T step) => Vector<T>.Indices * step + new Vector<T>(start);
        public static T GetElement<T>(this Vector<T> vector, int index)
        {
            if ((uint)index >= (uint)Vector<T>.Count) throw new ArgumentOutOfRangeException(nameof(index));
            return Vector<T>.At(ref vector, index);
        }
        public static Vector<T> WithElement<T>(this Vector<T> vector, int index, T value)
        {
            if ((uint)index >= (uint)Vector<T>.Count) throw new ArgumentOutOfRangeException(nameof(index));
            Vector<T>.At(ref vector, index) = value;
            return vector;
        }
        public static T ToScalar<T>(this Vector<T> vector) => GetElement(vector, 0);

        public static Vector<T> Load<T>(T* source)
        {
            Vector<T> v = default;
            for (int i = 0; i < Vector<T>.Count; i++) Vector<T>.At(ref v, i) = source[i];
            return v;
        }
        public static Vector<T> LoadAligned<T>(T* source) => Load(source);
        public static Vector<T> LoadAlignedNonTemporal<T>(T* source) => Load(source);
        public static Vector<T> LoadUnsafe<T>(ref readonly T source)
        {
            Vector<T> v = default;
            for (int i = 0; i < Vector<T>.Count; i++) Vector<T>.At(ref v, i) = Unsafe.Add(ref Unsafe.AsRef(in source), i);
            return v;
        }
        public static Vector<T> LoadUnsafe<T>(ref readonly T source, nuint elementOffset) => LoadUnsafe(ref Unsafe.Add(ref Unsafe.AsRef(in source), (int)elementOffset));
        public static void Store<T>(this Vector<T> source, T* destination)
        {
            for (int i = 0; i < Vector<T>.Count; i++) destination[i] = Vector<T>.At(ref source, i);
        }
        public static void StoreAligned<T>(this Vector<T> source, T* destination) => Store(source, destination);
        public static void StoreAlignedNonTemporal<T>(this Vector<T> source, T* destination) => Store(source, destination);
        public static void StoreUnsafe<T>(this Vector<T> source, ref T destination)
        {
            for (int i = 0; i < Vector<T>.Count; i++) Unsafe.Add(ref destination, i) = Vector<T>.At(ref source, i);
        }
        public static void StoreUnsafe<T>(this Vector<T> source, ref T destination, nuint elementOffset) => StoreUnsafe(source, ref Unsafe.Add(ref destination, (int)elementOffset));

        // ---- the same bits as another type

        public static Vector<TTo> As<TFrom, TTo>(this Vector<TFrom> vector)
        {
            Known<TFrom>();
            Known<TTo>();
            return new(vector._0, vector._1);
        }
        public static Vector<byte> AsVectorByte<T>(Vector<T> value) => As<T, byte>(value);
        public static Vector<sbyte> AsVectorSByte<T>(Vector<T> value) => As<T, sbyte>(value);
        public static Vector<short> AsVectorInt16<T>(Vector<T> value) => As<T, short>(value);
        public static Vector<ushort> AsVectorUInt16<T>(Vector<T> value) => As<T, ushort>(value);
        public static Vector<int> AsVectorInt32<T>(Vector<T> value) => As<T, int>(value);
        public static Vector<uint> AsVectorUInt32<T>(Vector<T> value) => As<T, uint>(value);
        public static Vector<long> AsVectorInt64<T>(Vector<T> value) => As<T, long>(value);
        public static Vector<ulong> AsVectorUInt64<T>(Vector<T> value) => As<T, ulong>(value);
        public static Vector<nint> AsVectorNInt<T>(Vector<T> value) => As<T, nint>(value);
        public static Vector<nuint> AsVectorNUInt<T>(Vector<T> value) => As<T, nuint>(value);
        public static Vector<float> AsVectorSingle<T>(Vector<T> value) => As<T, float>(value);
        public static Vector<double> AsVectorDouble<T>(Vector<T> value) => As<T, double>(value);

        // ---- arithmetic

        public static Vector<T> Add<T>(Vector<T> left, Vector<T> right) => left + right;
        public static Vector<T> Subtract<T>(Vector<T> left, Vector<T> right) => left - right;
        public static Vector<T> Multiply<T>(Vector<T> left, Vector<T> right) => left * right;
        public static Vector<T> Multiply<T>(Vector<T> left, T right) => left * right;
        public static Vector<T> Multiply<T>(T left, Vector<T> right) => left * right;
        public static Vector<T> Divide<T>(Vector<T> left, Vector<T> right) => left / right;
        public static Vector<T> Divide<T>(Vector<T> left, T right) => left / right;
        public static Vector<T> Negate<T>(Vector<T> value) => -value;
        public static Vector<T> AddSaturate<T>(Vector<T> left, Vector<T> right) => Each(left, right, static (x, y) => Lane<T>.Of.AddSaturate(x, y));
        public static Vector<T> SubtractSaturate<T>(Vector<T> left, Vector<T> right) => Each(left, right, static (x, y) => Lane<T>.Of.SubtractSaturate(x, y));
        public static Vector<T> Abs<T>(Vector<T> value) => Each(value, static x => Lane<T>.Of.Abs(x));
        public static Vector<T> SquareRoot<T>(Vector<T> value) => Each(value, static x => Lane<T>.Of.Root(x));
        public static Vector<T> CopySign<T>(Vector<T> value, Vector<T> sign) => Each(value, sign, static (x, y) => Lane<T>.Of.CopySign(x, y));
        public static Vector<T> Max<T>(Vector<T> left, Vector<T> right) => Halves.Both(Halves.Max, left, right);
        public static Vector<T> Min<T>(Vector<T> left, Vector<T> right) => Halves.Both(Halves.Min, left, right);
        public static Vector<T> MaxNative<T>(Vector<T> left, Vector<T> right) => Each(left, right, static (x, y) => Lane<T>.Of.Less(y, x) ? x : y);
        public static Vector<T> MinNative<T>(Vector<T> left, Vector<T> right) => Each(left, right, static (x, y) => Lane<T>.Of.Less(x, y) ? x : y);
        public static Vector<T> MaxNumber<T>(Vector<T> left, Vector<T> right) => Each(left, right, static (x, y) => Lane<T>.Of.MaxNumber(x, y));
        public static Vector<T> MinNumber<T>(Vector<T> left, Vector<T> right) => Each(left, right, static (x, y) => Lane<T>.Of.MinNumber(x, y));
        public static Vector<T> MaxMagnitude<T>(Vector<T> left, Vector<T> right) => Each(left, right, static (x, y) => Lane<T>.Of.MaxMagnitude(x, y));
        public static Vector<T> MinMagnitude<T>(Vector<T> left, Vector<T> right) => Each(left, right, static (x, y) => Lane<T>.Of.MinMagnitude(x, y));
        public static Vector<T> MaxMagnitudeNumber<T>(Vector<T> left, Vector<T> right) => Each(left, right, static (x, y) => Lane<T>.Of.NaN(x) ? y : Lane<T>.Of.NaN(y) ? x : Lane<T>.Of.MaxMagnitude(x, y));
        public static Vector<T> MinMagnitudeNumber<T>(Vector<T> left, Vector<T> right) => Each(left, right, static (x, y) => Lane<T>.Of.NaN(x) ? y : Lane<T>.Of.NaN(y) ? x : Lane<T>.Of.MinMagnitude(x, y));
        public static Vector<T> Clamp<T>(Vector<T> value, Vector<T> min, Vector<T> max) => Min(Max(value, min), max);
        public static Vector<T> ClampNative<T>(Vector<T> value, Vector<T> min, Vector<T> max) => MinNative(MaxNative(value, min), max);

        public static T Sum<T>(Vector<T> value)
        {
            Known<T>();
            return Halves.Total(value);
        }
        public static T Dot<T>(Vector<T> left, Vector<T> right) => Sum(left * right);

        // ---- bits

        public static Vector<T> BitwiseAnd<T>(Vector<T> left, Vector<T> right) => left & right;
        public static Vector<T> BitwiseOr<T>(Vector<T> left, Vector<T> right) => left | right;
        public static Vector<T> Xor<T>(Vector<T> left, Vector<T> right) => left ^ right;
        public static Vector<T> AndNot<T>(Vector<T> left, Vector<T> right) => left & ~right;
        public static Vector<T> OnesComplement<T>(Vector<T> value) => ~value;
        public static Vector<T> ConditionalSelect<T>(Vector<T> condition, Vector<T> left, Vector<T> right) => left & condition | right & ~condition;
        public static Vector<float> ConditionalSelect(Vector<int> condition, Vector<float> left, Vector<float> right) => ConditionalSelect((Vector<float>)condition, left, right);
        public static Vector<double> ConditionalSelect(Vector<long> condition, Vector<double> left, Vector<double> right) => ConditionalSelect((Vector<double>)condition, left, right);

        public static Vector<byte> ShiftLeft(Vector<byte> value, int shiftCount) => value << shiftCount;
        public static Vector<sbyte> ShiftLeft(Vector<sbyte> value, int shiftCount) => value << shiftCount;
        public static Vector<short> ShiftLeft(Vector<short> value, int shiftCount) => value << shiftCount;
        public static Vector<ushort> ShiftLeft(Vector<ushort> value, int shiftCount) => value << shiftCount;
        public static Vector<int> ShiftLeft(Vector<int> value, int shiftCount) => value << shiftCount;
        public static Vector<uint> ShiftLeft(Vector<uint> value, int shiftCount) => value << shiftCount;
        public static Vector<long> ShiftLeft(Vector<long> value, int shiftCount) => value << shiftCount;
        public static Vector<ulong> ShiftLeft(Vector<ulong> value, int shiftCount) => value << shiftCount;
        public static Vector<nint> ShiftLeft(Vector<nint> value, int shiftCount) => value << shiftCount;
        public static Vector<nuint> ShiftLeft(Vector<nuint> value, int shiftCount) => value << shiftCount;
        public static Vector<sbyte> ShiftRightArithmetic(Vector<sbyte> value, int shiftCount) => value >> shiftCount;
        public static Vector<short> ShiftRightArithmetic(Vector<short> value, int shiftCount) => value >> shiftCount;
        public static Vector<int> ShiftRightArithmetic(Vector<int> value, int shiftCount) => value >> shiftCount;
        public static Vector<long> ShiftRightArithmetic(Vector<long> value, int shiftCount) => value >> shiftCount;
        public static Vector<nint> ShiftRightArithmetic(Vector<nint> value, int shiftCount) => value >> shiftCount;
        public static Vector<byte> ShiftRightLogical(Vector<byte> value, int shiftCount) => value >>> shiftCount;
        public static Vector<sbyte> ShiftRightLogical(Vector<sbyte> value, int shiftCount) => value >>> shiftCount;
        public static Vector<short> ShiftRightLogical(Vector<short> value, int shiftCount) => value >>> shiftCount;
        public static Vector<ushort> ShiftRightLogical(Vector<ushort> value, int shiftCount) => value >>> shiftCount;
        public static Vector<int> ShiftRightLogical(Vector<int> value, int shiftCount) => value >>> shiftCount;
        public static Vector<uint> ShiftRightLogical(Vector<uint> value, int shiftCount) => value >>> shiftCount;
        public static Vector<long> ShiftRightLogical(Vector<long> value, int shiftCount) => value >>> shiftCount;
        public static Vector<ulong> ShiftRightLogical(Vector<ulong> value, int shiftCount) => value >>> shiftCount;
        public static Vector<nint> ShiftRightLogical(Vector<nint> value, int shiftCount) => value >>> shiftCount;
        public static Vector<nuint> ShiftRightLogical(Vector<nuint> value, int shiftCount) => value >>> shiftCount;

        // ---- compared

        public static Vector<T> Equals<T>(Vector<T> left, Vector<T> right) => Halves.Both(Halves.Same, left, right);
        public static Vector<T> LessThan<T>(Vector<T> left, Vector<T> right) => Halves.Both(Halves.Less, left, right);
        public static Vector<T> LessThanOrEqual<T>(Vector<T> left, Vector<T> right) => Halves.Both(Halves.LessOrSame, left, right);
        public static Vector<T> GreaterThan<T>(Vector<T> left, Vector<T> right) => LessThan(right, left);
        public static Vector<T> GreaterThanOrEqual<T>(Vector<T> left, Vector<T> right) => LessThanOrEqual(right, left);

        public static Vector<int> Equals(Vector<int> left, Vector<int> right) => Equals<int>(left, right);
        public static Vector<int> Equals(Vector<float> left, Vector<float> right) => (Vector<int>)Equals<float>(left, right);
        public static Vector<long> Equals(Vector<long> left, Vector<long> right) => Equals<long>(left, right);
        public static Vector<long> Equals(Vector<double> left, Vector<double> right) => (Vector<long>)Equals<double>(left, right);
        public static Vector<int> LessThan(Vector<int> left, Vector<int> right) => LessThan<int>(left, right);
        public static Vector<int> LessThan(Vector<float> left, Vector<float> right) => (Vector<int>)LessThan<float>(left, right);
        public static Vector<long> LessThan(Vector<long> left, Vector<long> right) => LessThan<long>(left, right);
        public static Vector<long> LessThan(Vector<double> left, Vector<double> right) => (Vector<long>)LessThan<double>(left, right);
        public static Vector<int> LessThanOrEqual(Vector<int> left, Vector<int> right) => LessThanOrEqual<int>(left, right);
        public static Vector<int> LessThanOrEqual(Vector<float> left, Vector<float> right) => (Vector<int>)LessThanOrEqual<float>(left, right);
        public static Vector<long> LessThanOrEqual(Vector<long> left, Vector<long> right) => LessThanOrEqual<long>(left, right);
        public static Vector<long> LessThanOrEqual(Vector<double> left, Vector<double> right) => (Vector<long>)LessThanOrEqual<double>(left, right);
        public static Vector<int> GreaterThan(Vector<int> left, Vector<int> right) => LessThan<int>(right, left);
        public static Vector<int> GreaterThan(Vector<float> left, Vector<float> right) => (Vector<int>)LessThan<float>(right, left);
        public static Vector<long> GreaterThan(Vector<long> left, Vector<long> right) => LessThan<long>(right, left);
        public static Vector<long> GreaterThan(Vector<double> left, Vector<double> right) => (Vector<long>)LessThan<double>(right, left);
        public static Vector<int> GreaterThanOrEqual(Vector<int> left, Vector<int> right) => LessThanOrEqual<int>(right, left);
        public static Vector<int> GreaterThanOrEqual(Vector<float> left, Vector<float> right) => (Vector<int>)LessThanOrEqual<float>(right, left);
        public static Vector<long> GreaterThanOrEqual(Vector<long> left, Vector<long> right) => LessThanOrEqual<long>(right, left);
        public static Vector<long> GreaterThanOrEqual(Vector<double> left, Vector<double> right) => (Vector<long>)LessThanOrEqual<double>(right, left);

        public static bool EqualsAll<T>(Vector<T> left, Vector<T> right) => Equals<T>(left, right) is var so && (so._0 & so._1) == ulong.MaxValue;
        public static bool EqualsAny<T>(Vector<T> left, Vector<T> right) => Equals<T>(left, right) is var so && (so._0 | so._1) != 0;
        public static bool LessThanAll<T>(Vector<T> left, Vector<T> right) => LessThan<T>(left, right) is var so && (so._0 & so._1) == ulong.MaxValue;
        public static bool LessThanAny<T>(Vector<T> left, Vector<T> right) => LessThan<T>(left, right) is var so && (so._0 | so._1) != 0;
        public static bool LessThanOrEqualAll<T>(Vector<T> left, Vector<T> right) => LessThanOrEqual<T>(left, right) is var so && (so._0 & so._1) == ulong.MaxValue;
        public static bool LessThanOrEqualAny<T>(Vector<T> left, Vector<T> right) => LessThanOrEqual<T>(left, right) is var so && (so._0 | so._1) != 0;
        public static bool GreaterThanAll<T>(Vector<T> left, Vector<T> right) => LessThanAll(right, left);
        public static bool GreaterThanAny<T>(Vector<T> left, Vector<T> right) => LessThanAny(right, left);
        public static bool GreaterThanOrEqualAll<T>(Vector<T> left, Vector<T> right) => LessThanOrEqualAll(right, left);
        public static bool GreaterThanOrEqualAny<T>(Vector<T> left, Vector<T> right) => LessThanOrEqualAny(right, left);

        public static int Count<T>(Vector<T> vector, T value) => HowMany(vector, new Vector<T>(value), static (x, y) => Lane<T>.Of.Same(x, y));
        public static bool All<T>(Vector<T> vector, T value) => Count(vector, value) == Vector<T>.Count;
        public static bool Any<T>(Vector<T> vector, T value) => Count(vector, value) > 0;
        public static bool None<T>(Vector<T> vector, T value) => Count(vector, value) == 0;
        public static int IndexOf<T>(Vector<T> vector, T value)
        {
            for (int i = 0; i < Vector<T>.Count; i++) if (Lane<T>.Of.Same(Vector<T>.At(ref vector, i), value)) return i;
            return -1;
        }
        public static int LastIndexOf<T>(Vector<T> vector, T value)
        {
            for (int i = Vector<T>.Count - 1; i >= 0; i--) if (Lane<T>.Of.Same(Vector<T>.At(ref vector, i), value)) return i;
            return -1;
        }
        /// <summary>One bit for each lane that has all of its own.</summary>
        static int Full<T>(Vector<T> vector)
        {
            var bytes = (Vector<byte>)vector;
            int size = Unsafe.SizeOf<T>(), found = 0;
            for (int i = 0; i < Vector<T>.Count; i++)
            {
                int k = 0;
                while (k < size && Vector<byte>.At(ref bytes, i * size + k) == 0xFF) k++;
                if (k == size) found |= 1 << i;
            }
            return found;
        }
        public static int CountWhereAllBitsSet<T>(Vector<T> vector) => BitOperations.PopCount((uint)Full(vector));
        public static bool AllWhereAllBitsSet<T>(Vector<T> vector) => CountWhereAllBitsSet(vector) == Vector<T>.Count;
        public static bool AnyWhereAllBitsSet<T>(Vector<T> vector) => Full(vector) != 0;
        public static bool NoneWhereAllBitsSet<T>(Vector<T> vector) => Full(vector) == 0;
        public static int IndexOfWhereAllBitsSet<T>(Vector<T> vector) => Full(vector) is var f && f == 0 ? -1 : BitOperations.TrailingZeroCount(f);
        public static int LastIndexOfWhereAllBitsSet<T>(Vector<T> vector) => Full(vector) is var f && f == 0 ? -1 : BitOperations.Log2((uint)f);

        public static Vector<T> IsNaN<T>(Vector<T> vector) => Where(vector, static x => Lane<T>.Of.NaN(x));
        public static Vector<T> IsFinite<T>(Vector<T> vector) => Where(vector, static x => !Lane<T>.Of.NaN(x) && !Lane<T>.Of.Infinite(x));
        public static Vector<T> IsInfinity<T>(Vector<T> vector) => Where(vector, static x => Lane<T>.Of.Infinite(x));
        public static Vector<T> IsPositiveInfinity<T>(Vector<T> vector) => Where(vector, static x => Lane<T>.Of.Infinite(x) && !Lane<T>.Of.Negative(x));
        public static Vector<T> IsNegativeInfinity<T>(Vector<T> vector) => Where(vector, static x => Lane<T>.Of.Infinite(x) && Lane<T>.Of.Negative(x));
        public static Vector<T> IsNegative<T>(Vector<T> vector) => Where(vector, static x => Lane<T>.Of.Negative(x));
        public static Vector<T> IsPositive<T>(Vector<T> vector) => Where(vector, static x => !Lane<T>.Of.Negative(x));
        public static Vector<T> IsZero<T>(Vector<T> vector) => Where(vector, static x => Lane<T>.Of.Same(x, default));
        public static Vector<T> IsInteger<T>(Vector<T> vector) => Where(vector, static x => Lane<T>.Of.Integer(x));
        public static Vector<T> IsOddInteger<T>(Vector<T> vector) => Where(vector, static x => Lane<T>.Of.Odd(x));
        public static Vector<T> IsEvenInteger<T>(Vector<T> vector) => Where(vector, static x => Lane<T>.Of.Integer(x) && !Lane<T>.Of.Odd(x));
        public static Vector<T> IsSubnormal<T>(Vector<T> vector) => Where(vector, static x => Lane<T>.Of.Subnormal(x));
        public static Vector<T> IsNormal<T>(Vector<T> vector) => Where(vector, static x => !Lane<T>.Of.NaN(x) && !Lane<T>.Of.Infinite(x) && !Lane<T>.Of.Subnormal(x) && !Lane<T>.Of.Same(x, default));

        // ---- the functions of real numbers

        public static Vector<float> Floor(Vector<float> value) => Each(value, static x => MathF.Floor(x));
        public static Vector<double> Floor(Vector<double> value) => Each(value, static x => Math.Floor(x));
        public static Vector<float> Ceiling(Vector<float> value) => Each(value, static x => MathF.Ceiling(x));
        public static Vector<double> Ceiling(Vector<double> value) => Each(value, static x => Math.Ceiling(x));
        public static Vector<float> Truncate(Vector<float> vector) => Each(vector, static x => MathF.Truncate(x));
        public static Vector<double> Truncate(Vector<double> vector) => Each(vector, static x => Math.Truncate(x));
        public static Vector<float> Round(Vector<float> vector) => Each(vector, static x => MathF.Round(x));
        public static Vector<double> Round(Vector<double> vector) => Each(vector, static x => Math.Round(x));
        public static Vector<float> Round(Vector<float> vector, MidpointRounding mode) => Each(vector, x => MathF.Round(x, mode));
        public static Vector<double> Round(Vector<double> vector, MidpointRounding mode) => Each(vector, x => Math.Round(x, mode));
        public static Vector<float> Exp(Vector<float> vector) => Each(vector, static x => MathF.Exp(x));
        public static Vector<double> Exp(Vector<double> vector) => Each(vector, static x => Math.Exp(x));
        public static Vector<float> Log(Vector<float> vector) => Each(vector, static x => MathF.Log(x));
        public static Vector<double> Log(Vector<double> vector) => Each(vector, static x => Math.Log(x));
        public static Vector<float> Log2(Vector<float> vector) => Each(vector, static x => MathF.Log2(x));
        public static Vector<double> Log2(Vector<double> vector) => Each(vector, static x => Math.Log2(x));
        public static Vector<float> Sin(Vector<float> vector) => Each(vector, static x => MathF.Sin(x));
        public static Vector<double> Sin(Vector<double> vector) => Each(vector, static x => Math.Sin(x));
        public static Vector<float> Cos(Vector<float> vector) => Each(vector, static x => MathF.Cos(x));
        public static Vector<double> Cos(Vector<double> vector) => Each(vector, static x => Math.Cos(x));
        public static (Vector<float> Sin, Vector<float> Cos) SinCos(Vector<float> vector) => (Sin(vector), Cos(vector));
        public static (Vector<double> Sin, Vector<double> Cos) SinCos(Vector<double> vector) => (Sin(vector), Cos(vector));
        public static Vector<float> DegreesToRadians(Vector<float> degrees) => Each(degrees, static x => float.DegreesToRadians(x));
        public static Vector<double> DegreesToRadians(Vector<double> degrees) => Each(degrees, static x => double.DegreesToRadians(x));
        public static Vector<float> RadiansToDegrees(Vector<float> radians) => Each(radians, static x => float.RadiansToDegrees(x));
        public static Vector<double> RadiansToDegrees(Vector<double> radians) => Each(radians, static x => double.RadiansToDegrees(x));
        public static Vector<float> Hypot(Vector<float> x, Vector<float> y) => Each(x, y, static (a, b) => float.Hypot(a, b));
        public static Vector<double> Hypot(Vector<double> x, Vector<double> y) => Each(x, y, static (a, b) => double.Hypot(a, b));
        public static Vector<float> Lerp(Vector<float> x, Vector<float> y, Vector<float> amount) => Each(x, y, amount, static (a, b, t) => float.Lerp(a, b, t));
        public static Vector<double> Lerp(Vector<double> x, Vector<double> y, Vector<double> amount) => Each(x, y, amount, static (a, b, t) => double.Lerp(a, b, t));
        public static Vector<float> FusedMultiplyAdd(Vector<float> left, Vector<float> right, Vector<float> addend) => Each(left, right, addend, static (a, b, c) => MathF.FusedMultiplyAdd(a, b, c));
        public static Vector<double> FusedMultiplyAdd(Vector<double> left, Vector<double> right, Vector<double> addend) => Each(left, right, addend, static (a, b, c) => Math.FusedMultiplyAdd(a, b, c));
        public static Vector<float> MultiplyAddEstimate(Vector<float> left, Vector<float> right, Vector<float> addend) => FusedMultiplyAdd(left, right, addend);
        public static Vector<double> MultiplyAddEstimate(Vector<double> left, Vector<double> right, Vector<double> addend) => FusedMultiplyAdd(left, right, addend);

        // ---- from one type into another

        public static Vector<float> ConvertToSingle(Vector<int> value) => Into(value, static x => (float)x);
        public static Vector<float> ConvertToSingle(Vector<uint> value) => Into(value, static x => (float)x);
        public static Vector<double> ConvertToDouble(Vector<long> value) => Into(value, static x => (double)x);
        public static Vector<double> ConvertToDouble(Vector<ulong> value) => Into(value, static x => (double)x);
        public static Vector<int> ConvertToInt32(Vector<float> value) => Into(value, static x => int.CreateSaturating(x));
        public static Vector<uint> ConvertToUInt32(Vector<float> value) => Into(value, static x => uint.CreateSaturating(x));
        public static Vector<long> ConvertToInt64(Vector<double> value) => Into(value, static x => long.CreateSaturating(x));
        public static Vector<ulong> ConvertToUInt64(Vector<double> value) => Into(value, static x => ulong.CreateSaturating(x));
        public static Vector<int> ConvertToInt32Native(Vector<float> value) => ConvertToInt32(value);
        public static Vector<uint> ConvertToUInt32Native(Vector<float> value) => ConvertToUInt32(value);
        public static Vector<long> ConvertToInt64Native(Vector<double> value) => ConvertToInt64(value);
        public static Vector<ulong> ConvertToUInt64Native(Vector<double> value) => ConvertToUInt64(value);

        static Vector<TTo> Half<TFrom, TTo>(Vector<TFrom> v, int from, Func<TFrom, TTo> does)
        {
            Vector<TTo> r = default;
            for (int i = 0; i < Vector<TTo>.Count; i++) Vector<TTo>.At(ref r, i) = does(Vector<TFrom>.At(ref v, from + i));
            return r;
        }
        static Vector<TTo> Both<TFrom, TTo>(Vector<TFrom> low, Vector<TFrom> high, Func<TFrom, TTo> does)
        {
            Vector<TTo> r = default;
            int n = Vector<TFrom>.Count;
            for (int i = 0; i < n; i++)
            {
                Vector<TTo>.At(ref r, i) = does(Vector<TFrom>.At(ref low, i));
                Vector<TTo>.At(ref r, n + i) = does(Vector<TFrom>.At(ref high, i));
            }
            return r;
        }

        public static Vector<ushort> WidenLower(Vector<byte> source) => Half(source, 0, static x => (ushort)x);
        public static Vector<ushort> WidenUpper(Vector<byte> source) => Half(source, 8, static x => (ushort)x);
        public static Vector<short> WidenLower(Vector<sbyte> source) => Half(source, 0, static x => (short)x);
        public static Vector<short> WidenUpper(Vector<sbyte> source) => Half(source, 8, static x => (short)x);
        public static Vector<int> WidenLower(Vector<short> source) => Half(source, 0, static x => (int)x);
        public static Vector<int> WidenUpper(Vector<short> source) => Half(source, 4, static x => (int)x);
        public static Vector<uint> WidenLower(Vector<ushort> source) => Half(source, 0, static x => (uint)x);
        public static Vector<uint> WidenUpper(Vector<ushort> source) => Half(source, 4, static x => (uint)x);
        public static Vector<long> WidenLower(Vector<int> source) => Half(source, 0, static x => (long)x);
        public static Vector<long> WidenUpper(Vector<int> source) => Half(source, 2, static x => (long)x);
        public static Vector<ulong> WidenLower(Vector<uint> source) => Half(source, 0, static x => (ulong)x);
        public static Vector<ulong> WidenUpper(Vector<uint> source) => Half(source, 2, static x => (ulong)x);
        public static Vector<double> WidenLower(Vector<float> source) => Half(source, 0, static x => (double)x);
        public static Vector<double> WidenUpper(Vector<float> source) => Half(source, 2, static x => (double)x);
        public static void Widen(Vector<byte> source, out Vector<ushort> low, out Vector<ushort> high) { low = WidenLower(source); high = WidenUpper(source); }
        public static void Widen(Vector<sbyte> source, out Vector<short> low, out Vector<short> high) { low = WidenLower(source); high = WidenUpper(source); }
        public static void Widen(Vector<short> source, out Vector<int> low, out Vector<int> high) { low = WidenLower(source); high = WidenUpper(source); }
        public static void Widen(Vector<ushort> source, out Vector<uint> low, out Vector<uint> high) { low = WidenLower(source); high = WidenUpper(source); }
        public static void Widen(Vector<int> source, out Vector<long> low, out Vector<long> high) { low = WidenLower(source); high = WidenUpper(source); }
        public static void Widen(Vector<uint> source, out Vector<ulong> low, out Vector<ulong> high) { low = WidenLower(source); high = WidenUpper(source); }
        public static void Widen(Vector<float> source, out Vector<double> low, out Vector<double> high) { low = WidenLower(source); high = WidenUpper(source); }

        public static Vector<byte> Narrow(Vector<ushort> low, Vector<ushort> high) => Both(low, high, static x => unchecked((byte)x));
        public static Vector<sbyte> Narrow(Vector<short> low, Vector<short> high) => Both(low, high, static x => unchecked((sbyte)x));
        public static Vector<ushort> Narrow(Vector<uint> low, Vector<uint> high) => Both(low, high, static x => unchecked((ushort)x));
        public static Vector<short> Narrow(Vector<int> low, Vector<int> high) => Both(low, high, static x => unchecked((short)x));
        public static Vector<uint> Narrow(Vector<ulong> low, Vector<ulong> high) => Both(low, high, static x => unchecked((uint)x));
        public static Vector<int> Narrow(Vector<long> low, Vector<long> high) => Both(low, high, static x => unchecked((int)x));
        public static Vector<float> Narrow(Vector<double> low, Vector<double> high) => Both(low, high, static x => (float)x);
        public static Vector<byte> NarrowWithSaturation(Vector<ushort> low, Vector<ushort> high) => Both(low, high, static x => byte.CreateSaturating(x));
        public static Vector<sbyte> NarrowWithSaturation(Vector<short> low, Vector<short> high) => Both(low, high, static x => sbyte.CreateSaturating(x));
        public static Vector<ushort> NarrowWithSaturation(Vector<uint> low, Vector<uint> high) => Both(low, high, static x => ushort.CreateSaturating(x));
        public static Vector<short> NarrowWithSaturation(Vector<int> low, Vector<int> high) => Both(low, high, static x => short.CreateSaturating(x));
        public static Vector<uint> NarrowWithSaturation(Vector<ulong> low, Vector<ulong> high) => Both(low, high, static x => uint.CreateSaturating(x));
        public static Vector<int> NarrowWithSaturation(Vector<long> low, Vector<long> high) => Both(low, high, static x => int.CreateSaturating(x));
        public static Vector<float> NarrowWithSaturation(Vector<double> low, Vector<double> high) => Narrow(low, high);

        // ---- Vector2, Vector3 and Vector4

        public static Vector2 AsVector2(this Vector3 value) => new(value.X, value.Y);
        public static Vector2 AsVector2(this Vector4 value) => new(value.X, value.Y);
        public static Vector3 AsVector3(this Vector2 value) => new(value.X, value.Y, 0);
        public static Vector3 AsVector3(this Vector4 value) => new(value.X, value.Y, value.Z);
        public static Vector3 AsVector3Unsafe(this Vector2 value) => new(value.X, value.Y, 0);
        public static Vector4 AsVector4(this Vector2 value) => new(value.X, value.Y, 0, 0);
        public static Vector4 AsVector4(this Vector3 value) => new(value.X, value.Y, value.Z, 0);
        public static Vector4 AsVector4(this Plane value) => new(value.Normal.X, value.Normal.Y, value.Normal.Z, value.D);
        public static Vector4 AsVector4(this Quaternion value) => new(value.X, value.Y, value.Z, value.W);
        public static Vector4 AsVector4Unsafe(this Vector2 value) => new(value.X, value.Y, 0, 0);
        public static Vector4 AsVector4Unsafe(this Vector3 value) => new(value.X, value.Y, value.Z, 0);
        public static Plane AsPlane(this Vector4 value) => new(value.X, value.Y, value.Z, value.W);
        public static Quaternion AsQuaternion(this Vector4 value) => new(value.X, value.Y, value.Z, value.W);
        public static float GetElement(this Vector2 vector, int index) => vector[index];
        public static float GetElement(this Vector3 vector, int index) => vector[index];
        public static float GetElement(this Vector4 vector, int index) => vector[index];
        public static float ToScalar(this Vector2 vector) => vector.X;
        public static float ToScalar(this Vector3 vector) => vector.X;
        public static float ToScalar(this Vector4 vector) => vector.X;
    }
}
