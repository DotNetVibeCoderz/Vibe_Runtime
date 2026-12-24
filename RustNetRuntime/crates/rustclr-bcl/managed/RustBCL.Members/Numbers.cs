// Written by generate.py. The number types, one like the other.

using System;
using System.Globalization;
using System.Numerics;

namespace RustBCL.Members;

static class System_SByte
{
    public static sbyte Max(sbyte x, sbyte y) => x > y ? x : y;
    public static sbyte Min(sbyte x, sbyte y) => x < y ? x : y;
    public static sbyte Clamp(sbyte value, sbyte min, sbyte max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;
    public static int Sign(sbyte value) => value > 0 ? 1 : value < 0 ? -1 : 0;
    public static bool IsEvenInteger(sbyte value) => (value & 1) == 0;
    public static bool IsOddInteger(sbyte value) => (value & 1) != 0;
    public static bool IsPow2(sbyte value) => value > 0 && (value & (value - 1)) == 0;
    public static (sbyte Quotient, sbyte Remainder) DivRem(sbyte left, sbyte right) => ((sbyte)(left / right), (sbyte)(left % right));
    public static bool IsNegative(sbyte value) => value < 0;
    public static bool IsPositive(sbyte value) => value >= 0;
    public static sbyte Abs(sbyte value) { if (value >= 0) return value; sbyte v = unchecked((sbyte)(-value)); return v < 0 ? throw Wrong.Negated() : v; }
    public static sbyte CopySign(sbyte value, sbyte sign) { sbyte v = value < 0 ? unchecked((sbyte)(-value)) : value; return sign < 0 ? unchecked((sbyte)(-v)) : v < 0 ? throw Wrong.Negated() : v; }
    public static sbyte MaxMagnitude(sbyte x, sbyte y) { sbyte a = unchecked((sbyte)(x < 0 ? -x : x)), b = unchecked((sbyte)(y < 0 ? -y : y)); return a < 0 ? x : b < 0 ? y : a > b ? x : a == b ? (x < 0 ? y : x) : y; }
    public static sbyte MinMagnitude(sbyte x, sbyte y) { sbyte a = unchecked((sbyte)(x < 0 ? -x : x)), b = unchecked((sbyte)(y < 0 ? -y : y)); return a < 0 ? y : b < 0 ? x : a < b ? x : a == b ? (x < 0 ? x : y) : y; }
    public static sbyte PopCount(sbyte v) => (sbyte)BitOperations.PopCount((uint)(byte)v);
    public static sbyte LeadingZeroCount(sbyte v) => (sbyte)(BitOperations.LeadingZeroCount((uint)(byte)v) - 24);
    public static sbyte TrailingZeroCount(sbyte v) => (sbyte)BitOperations.TrailingZeroCount((uint)(byte)v | 1u << 8);
    public static sbyte Log2(sbyte v) => v < 0 ? throw Wrong.Negative() : (sbyte)BitOperations.Log2((uint)(byte)v);
    public static sbyte RotateLeft(sbyte v, int by) { int n = by & (8 - 1); return n == 0 ? v : unchecked((sbyte)((byte)v << n | (byte)v >> (8 - n))); }
    public static sbyte RotateRight(sbyte v, int by) { int n = by & (8 - 1); return n == 0 ? v : unchecked((sbyte)((byte)v >> n | (byte)v << (8 - n))); }
    public static sbyte CreateChecked<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((sbyte)Into.Signed<sbyte, TOther>(value, sbyte.MinValue, sbyte.MaxValue, 0));
    public static sbyte CreateSaturating<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((sbyte)Into.Signed<sbyte, TOther>(value, sbyte.MinValue, sbyte.MaxValue, 1));
    public static sbyte CreateTruncating<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((sbyte)Into.Signed<sbyte, TOther>(value, sbyte.MinValue, sbyte.MaxValue, 2));
    public static TypeCode GetTypeCode(sbyte v) => TypeCode.SByte;
    public static int CompareTo(sbyte v, object value) => value == null ? 1 : value is sbyte o ? v - o : throw Wrong.Type("SByte");
}

static class System_Byte
{
    public static byte Max(byte x, byte y) => x > y ? x : y;
    public static byte Min(byte x, byte y) => x < y ? x : y;
    public static byte Clamp(byte value, byte min, byte max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;
    public static int Sign(byte value) => value > 0 ? 1 : 0;
    public static bool IsEvenInteger(byte value) => (value & 1) == 0;
    public static bool IsOddInteger(byte value) => (value & 1) != 0;
    public static bool IsPow2(byte value) => value > 0 && (value & (value - 1)) == 0;
    public static (byte Quotient, byte Remainder) DivRem(byte left, byte right) => ((byte)(left / right), (byte)(left % right));
    public static byte PopCount(byte v) => (byte)BitOperations.PopCount((uint)v);
    public static byte LeadingZeroCount(byte v) => (byte)(BitOperations.LeadingZeroCount((uint)v) - 24);
    public static byte TrailingZeroCount(byte v) => (byte)BitOperations.TrailingZeroCount((uint)v | 1u << 8);
    public static byte Log2(byte v) => (byte)BitOperations.Log2((uint)v);
    public static byte RotateLeft(byte v, int by) { int n = by & (8 - 1); return n == 0 ? v : unchecked((byte)((byte)v << n | (byte)v >> (8 - n))); }
    public static byte RotateRight(byte v, int by) { int n = by & (8 - 1); return n == 0 ? v : unchecked((byte)((byte)v >> n | (byte)v << (8 - n))); }
    public static byte CreateChecked<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((byte)Into.Unsigned<byte, TOther>(value, byte.MaxValue, 0));
    public static byte CreateSaturating<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((byte)Into.Unsigned<byte, TOther>(value, byte.MaxValue, 1));
    public static byte CreateTruncating<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((byte)Into.Unsigned<byte, TOther>(value, byte.MaxValue, 2));
    public static TypeCode GetTypeCode(byte v) => TypeCode.Byte;
    public static int CompareTo(byte v, object value) => value == null ? 1 : value is byte o ? v - o : throw Wrong.Type("Byte");
}

static class System_Int16
{
    public static short Max(short x, short y) => x > y ? x : y;
    public static short Min(short x, short y) => x < y ? x : y;
    public static short Clamp(short value, short min, short max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;
    public static int Sign(short value) => value > 0 ? 1 : value < 0 ? -1 : 0;
    public static bool IsEvenInteger(short value) => (value & 1) == 0;
    public static bool IsOddInteger(short value) => (value & 1) != 0;
    public static bool IsPow2(short value) => value > 0 && (value & (value - 1)) == 0;
    public static (short Quotient, short Remainder) DivRem(short left, short right) => ((short)(left / right), (short)(left % right));
    public static bool IsNegative(short value) => value < 0;
    public static bool IsPositive(short value) => value >= 0;
    public static short Abs(short value) { if (value >= 0) return value; short v = unchecked((short)(-value)); return v < 0 ? throw Wrong.Negated() : v; }
    public static short CopySign(short value, short sign) { short v = value < 0 ? unchecked((short)(-value)) : value; return sign < 0 ? unchecked((short)(-v)) : v < 0 ? throw Wrong.Negated() : v; }
    public static short MaxMagnitude(short x, short y) { short a = unchecked((short)(x < 0 ? -x : x)), b = unchecked((short)(y < 0 ? -y : y)); return a < 0 ? x : b < 0 ? y : a > b ? x : a == b ? (x < 0 ? y : x) : y; }
    public static short MinMagnitude(short x, short y) { short a = unchecked((short)(x < 0 ? -x : x)), b = unchecked((short)(y < 0 ? -y : y)); return a < 0 ? y : b < 0 ? x : a < b ? x : a == b ? (x < 0 ? x : y) : y; }
    public static short PopCount(short v) => (short)BitOperations.PopCount((uint)(ushort)v);
    public static short LeadingZeroCount(short v) => (short)(BitOperations.LeadingZeroCount((uint)(ushort)v) - 16);
    public static short TrailingZeroCount(short v) => (short)BitOperations.TrailingZeroCount((uint)(ushort)v | 1u << 16);
    public static short Log2(short v) => v < 0 ? throw Wrong.Negative() : (short)BitOperations.Log2((uint)(ushort)v);
    public static short RotateLeft(short v, int by) { int n = by & (16 - 1); return n == 0 ? v : unchecked((short)((ushort)v << n | (ushort)v >> (16 - n))); }
    public static short RotateRight(short v, int by) { int n = by & (16 - 1); return n == 0 ? v : unchecked((short)((ushort)v >> n | (ushort)v << (16 - n))); }
    public static short CreateChecked<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((short)Into.Signed<short, TOther>(value, short.MinValue, short.MaxValue, 0));
    public static short CreateSaturating<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((short)Into.Signed<short, TOther>(value, short.MinValue, short.MaxValue, 1));
    public static short CreateTruncating<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((short)Into.Signed<short, TOther>(value, short.MinValue, short.MaxValue, 2));
    public static TypeCode GetTypeCode(short v) => TypeCode.Int16;
    public static int CompareTo(short v, object value) => value == null ? 1 : value is short o ? v - o : throw Wrong.Type("Int16");
}

static class System_UInt16
{
    public static ushort Max(ushort x, ushort y) => x > y ? x : y;
    public static ushort Min(ushort x, ushort y) => x < y ? x : y;
    public static ushort Clamp(ushort value, ushort min, ushort max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;
    public static int Sign(ushort value) => value > 0 ? 1 : 0;
    public static bool IsEvenInteger(ushort value) => (value & 1) == 0;
    public static bool IsOddInteger(ushort value) => (value & 1) != 0;
    public static bool IsPow2(ushort value) => value > 0 && (value & (value - 1)) == 0;
    public static (ushort Quotient, ushort Remainder) DivRem(ushort left, ushort right) => ((ushort)(left / right), (ushort)(left % right));
    public static ushort PopCount(ushort v) => (ushort)BitOperations.PopCount((uint)v);
    public static ushort LeadingZeroCount(ushort v) => (ushort)(BitOperations.LeadingZeroCount((uint)v) - 16);
    public static ushort TrailingZeroCount(ushort v) => (ushort)BitOperations.TrailingZeroCount((uint)v | 1u << 16);
    public static ushort Log2(ushort v) => (ushort)BitOperations.Log2((uint)v);
    public static ushort RotateLeft(ushort v, int by) { int n = by & (16 - 1); return n == 0 ? v : unchecked((ushort)((ushort)v << n | (ushort)v >> (16 - n))); }
    public static ushort RotateRight(ushort v, int by) { int n = by & (16 - 1); return n == 0 ? v : unchecked((ushort)((ushort)v >> n | (ushort)v << (16 - n))); }
    public static ushort CreateChecked<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((ushort)Into.Unsigned<ushort, TOther>(value, ushort.MaxValue, 0));
    public static ushort CreateSaturating<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((ushort)Into.Unsigned<ushort, TOther>(value, ushort.MaxValue, 1));
    public static ushort CreateTruncating<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((ushort)Into.Unsigned<ushort, TOther>(value, ushort.MaxValue, 2));
    public static TypeCode GetTypeCode(ushort v) => TypeCode.UInt16;
    public static int CompareTo(ushort v, object value) => value == null ? 1 : value is ushort o ? v - o : throw Wrong.Type("UInt16");
}

static class System_Int32
{
    public static int Max(int x, int y) => x > y ? x : y;
    public static int Min(int x, int y) => x < y ? x : y;
    public static int Clamp(int value, int min, int max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;
    public static int Sign(int value) => value > 0 ? 1 : value < 0 ? -1 : 0;
    public static bool IsEvenInteger(int value) => (value & 1) == 0;
    public static bool IsOddInteger(int value) => (value & 1) != 0;
    public static bool IsPow2(int value) => value > 0 && (value & (value - 1)) == 0;
    public static (int Quotient, int Remainder) DivRem(int left, int right) => ((int)(left / right), (int)(left % right));
    public static bool IsNegative(int value) => value < 0;
    public static bool IsPositive(int value) => value >= 0;
    public static int Abs(int value) { if (value >= 0) return value; int v = unchecked((int)(-value)); return v < 0 ? throw Wrong.Negated() : v; }
    public static int CopySign(int value, int sign) { int v = value < 0 ? unchecked((int)(-value)) : value; return sign < 0 ? unchecked((int)(-v)) : v < 0 ? throw Wrong.Negated() : v; }
    public static int MaxMagnitude(int x, int y) { int a = unchecked((int)(x < 0 ? -x : x)), b = unchecked((int)(y < 0 ? -y : y)); return a < 0 ? x : b < 0 ? y : a > b ? x : a == b ? (x < 0 ? y : x) : y; }
    public static int MinMagnitude(int x, int y) { int a = unchecked((int)(x < 0 ? -x : x)), b = unchecked((int)(y < 0 ? -y : y)); return a < 0 ? y : b < 0 ? x : a < b ? x : a == b ? (x < 0 ? x : y) : y; }
    public static int PopCount(int v) => (int)BitOperations.PopCount((uint)(uint)v);
    public static int LeadingZeroCount(int v) => (int)(BitOperations.LeadingZeroCount((uint)(uint)v));
    public static int TrailingZeroCount(int v) => (int)BitOperations.TrailingZeroCount((uint)(uint)v);
    public static int Log2(int v) => v < 0 ? throw Wrong.Negative() : (int)BitOperations.Log2((uint)(uint)v);
    public static int RotateLeft(int v, int by) { int n = by & (32 - 1); return n == 0 ? v : unchecked((int)((uint)v << n | (uint)v >> (32 - n))); }
    public static int RotateRight(int v, int by) { int n = by & (32 - 1); return n == 0 ? v : unchecked((int)((uint)v >> n | (uint)v << (32 - n))); }
    public static int CreateChecked<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((int)Into.Signed<int, TOther>(value, int.MinValue, int.MaxValue, 0));
    public static int CreateSaturating<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((int)Into.Signed<int, TOther>(value, int.MinValue, int.MaxValue, 1));
    public static int CreateTruncating<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((int)Into.Signed<int, TOther>(value, int.MinValue, int.MaxValue, 2));
    public static TypeCode GetTypeCode(int v) => TypeCode.Int32;
    public static int CompareTo(int v, object value) => value == null ? 1 : value is int o ? v < o ? -1 : v > o ? 1 : 0 : throw Wrong.Type("Int32");
    public static long BigMul(int left, int right) => (long)left * right;
}

static class System_UInt32
{
    public static uint Max(uint x, uint y) => x > y ? x : y;
    public static uint Min(uint x, uint y) => x < y ? x : y;
    public static uint Clamp(uint value, uint min, uint max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;
    public static int Sign(uint value) => value > 0 ? 1 : 0;
    public static bool IsEvenInteger(uint value) => (value & 1) == 0;
    public static bool IsOddInteger(uint value) => (value & 1) != 0;
    public static bool IsPow2(uint value) => value > 0 && (value & (value - 1)) == 0;
    public static (uint Quotient, uint Remainder) DivRem(uint left, uint right) => ((uint)(left / right), (uint)(left % right));
    public static uint PopCount(uint v) => (uint)BitOperations.PopCount((uint)v);
    public static uint LeadingZeroCount(uint v) => (uint)(BitOperations.LeadingZeroCount((uint)v));
    public static uint TrailingZeroCount(uint v) => (uint)BitOperations.TrailingZeroCount((uint)v);
    public static uint Log2(uint v) => (uint)BitOperations.Log2((uint)v);
    public static uint RotateLeft(uint v, int by) { int n = by & (32 - 1); return n == 0 ? v : unchecked((uint)((uint)v << n | (uint)v >> (32 - n))); }
    public static uint RotateRight(uint v, int by) { int n = by & (32 - 1); return n == 0 ? v : unchecked((uint)((uint)v >> n | (uint)v << (32 - n))); }
    public static uint CreateChecked<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((uint)Into.Unsigned<uint, TOther>(value, uint.MaxValue, 0));
    public static uint CreateSaturating<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((uint)Into.Unsigned<uint, TOther>(value, uint.MaxValue, 1));
    public static uint CreateTruncating<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((uint)Into.Unsigned<uint, TOther>(value, uint.MaxValue, 2));
    public static TypeCode GetTypeCode(uint v) => TypeCode.UInt32;
    public static int CompareTo(uint v, object value) => value == null ? 1 : value is uint o ? v < o ? -1 : v > o ? 1 : 0 : throw Wrong.Type("UInt32");
    public static ulong BigMul(uint left, uint right) => (ulong)left * right;
}

static class System_Int64
{
    public static long Max(long x, long y) => x > y ? x : y;
    public static long Min(long x, long y) => x < y ? x : y;
    public static long Clamp(long value, long min, long max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;
    public static int Sign(long value) => value > 0 ? 1 : value < 0 ? -1 : 0;
    public static bool IsEvenInteger(long value) => (value & 1) == 0;
    public static bool IsOddInteger(long value) => (value & 1) != 0;
    public static bool IsPow2(long value) => value > 0 && (value & (value - 1)) == 0;
    public static (long Quotient, long Remainder) DivRem(long left, long right) => ((long)(left / right), (long)(left % right));
    public static bool IsNegative(long value) => value < 0;
    public static bool IsPositive(long value) => value >= 0;
    public static long Abs(long value) { if (value >= 0) return value; long v = unchecked((long)(-value)); return v < 0 ? throw Wrong.Negated() : v; }
    public static long CopySign(long value, long sign) { long v = value < 0 ? unchecked((long)(-value)) : value; return sign < 0 ? unchecked((long)(-v)) : v < 0 ? throw Wrong.Negated() : v; }
    public static long MaxMagnitude(long x, long y) { long a = unchecked((long)(x < 0 ? -x : x)), b = unchecked((long)(y < 0 ? -y : y)); return a < 0 ? x : b < 0 ? y : a > b ? x : a == b ? (x < 0 ? y : x) : y; }
    public static long MinMagnitude(long x, long y) { long a = unchecked((long)(x < 0 ? -x : x)), b = unchecked((long)(y < 0 ? -y : y)); return a < 0 ? y : b < 0 ? x : a < b ? x : a == b ? (x < 0 ? x : y) : y; }
    public static long PopCount(long v) => (long)BitOperations.PopCount((ulong)(ulong)v);
    public static long LeadingZeroCount(long v) => (long)(BitOperations.LeadingZeroCount((ulong)(ulong)v));
    public static long TrailingZeroCount(long v) => (long)BitOperations.TrailingZeroCount((ulong)(ulong)v);
    public static long Log2(long v) => v < 0 ? throw Wrong.Negative() : (long)BitOperations.Log2((ulong)(ulong)v);
    public static long RotateLeft(long v, int by) { int n = by & (64 - 1); return n == 0 ? v : unchecked((long)((ulong)v << n | (ulong)v >> (64 - n))); }
    public static long RotateRight(long v, int by) { int n = by & (64 - 1); return n == 0 ? v : unchecked((long)((ulong)v >> n | (ulong)v << (64 - n))); }
    public static long CreateChecked<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((long)Into.Signed<long, TOther>(value, long.MinValue, long.MaxValue, 0));
    public static long CreateSaturating<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((long)Into.Signed<long, TOther>(value, long.MinValue, long.MaxValue, 1));
    public static long CreateTruncating<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((long)Into.Signed<long, TOther>(value, long.MinValue, long.MaxValue, 2));
    public static TypeCode GetTypeCode(long v) => TypeCode.Int64;
    public static int CompareTo(long v, object value) => value == null ? 1 : value is long o ? v < o ? -1 : v > o ? 1 : 0 : throw Wrong.Type("Int64");
}

static class System_UInt64
{
    public static ulong Max(ulong x, ulong y) => x > y ? x : y;
    public static ulong Min(ulong x, ulong y) => x < y ? x : y;
    public static ulong Clamp(ulong value, ulong min, ulong max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;
    public static int Sign(ulong value) => value > 0 ? 1 : 0;
    public static bool IsEvenInteger(ulong value) => (value & 1) == 0;
    public static bool IsOddInteger(ulong value) => (value & 1) != 0;
    public static bool IsPow2(ulong value) => value > 0 && (value & (value - 1)) == 0;
    public static (ulong Quotient, ulong Remainder) DivRem(ulong left, ulong right) => ((ulong)(left / right), (ulong)(left % right));
    public static ulong PopCount(ulong v) => (ulong)BitOperations.PopCount((ulong)v);
    public static ulong LeadingZeroCount(ulong v) => (ulong)(BitOperations.LeadingZeroCount((ulong)v));
    public static ulong TrailingZeroCount(ulong v) => (ulong)BitOperations.TrailingZeroCount((ulong)v);
    public static ulong Log2(ulong v) => (ulong)BitOperations.Log2((ulong)v);
    public static ulong RotateLeft(ulong v, int by) { int n = by & (64 - 1); return n == 0 ? v : unchecked((ulong)((ulong)v << n | (ulong)v >> (64 - n))); }
    public static ulong RotateRight(ulong v, int by) { int n = by & (64 - 1); return n == 0 ? v : unchecked((ulong)((ulong)v >> n | (ulong)v << (64 - n))); }
    public static ulong CreateChecked<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((ulong)Into.Unsigned<ulong, TOther>(value, ulong.MaxValue, 0));
    public static ulong CreateSaturating<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((ulong)Into.Unsigned<ulong, TOther>(value, ulong.MaxValue, 1));
    public static ulong CreateTruncating<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((ulong)Into.Unsigned<ulong, TOther>(value, ulong.MaxValue, 2));
    public static TypeCode GetTypeCode(ulong v) => TypeCode.UInt64;
    public static int CompareTo(ulong v, object value) => value == null ? 1 : value is ulong o ? v < o ? -1 : v > o ? 1 : 0 : throw Wrong.Type("UInt64");
}

static class System_IntPtr
{
    public static nint Max(nint x, nint y) => x > y ? x : y;
    public static nint Min(nint x, nint y) => x < y ? x : y;
    public static nint Clamp(nint value, nint min, nint max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;
    public static int Sign(nint value) => value > 0 ? 1 : value < 0 ? -1 : 0;
    public static bool IsEvenInteger(nint value) => (value & 1) == 0;
    public static bool IsOddInteger(nint value) => (value & 1) != 0;
    public static bool IsPow2(nint value) => value > 0 && (value & (value - 1)) == 0;
    public static (nint Quotient, nint Remainder) DivRem(nint left, nint right) => ((nint)(left / right), (nint)(left % right));
    public static bool IsNegative(nint value) => value < 0;
    public static bool IsPositive(nint value) => value >= 0;
    public static nint Abs(nint value) { if (value >= 0) return value; nint v = unchecked((nint)(-value)); return v < 0 ? throw Wrong.Negated() : v; }
    public static nint CopySign(nint value, nint sign) { nint v = value < 0 ? unchecked((nint)(-value)) : value; return sign < 0 ? unchecked((nint)(-v)) : v < 0 ? throw Wrong.Negated() : v; }
    public static nint MaxMagnitude(nint x, nint y) { nint a = unchecked((nint)(x < 0 ? -x : x)), b = unchecked((nint)(y < 0 ? -y : y)); return a < 0 ? x : b < 0 ? y : a > b ? x : a == b ? (x < 0 ? y : x) : y; }
    public static nint MinMagnitude(nint x, nint y) { nint a = unchecked((nint)(x < 0 ? -x : x)), b = unchecked((nint)(y < 0 ? -y : y)); return a < 0 ? y : b < 0 ? x : a < b ? x : a == b ? (x < 0 ? x : y) : y; }
    public static nint PopCount(nint v) => (nint)BitOperations.PopCount((ulong)(nuint)v);
    public static nint LeadingZeroCount(nint v) => (nint)(BitOperations.LeadingZeroCount((ulong)(nuint)v));
    public static nint TrailingZeroCount(nint v) => (nint)BitOperations.TrailingZeroCount((ulong)(nuint)v);
    public static nint Log2(nint v) => v < 0 ? throw Wrong.Negative() : (nint)BitOperations.Log2((ulong)(nuint)v);
    public static nint RotateLeft(nint v, int by) { int n = by & ((IntPtr.Size * 8) - 1); return n == 0 ? v : unchecked((nint)((nuint)v << n | (nuint)v >> ((IntPtr.Size * 8) - n))); }
    public static nint RotateRight(nint v, int by) { int n = by & ((IntPtr.Size * 8) - 1); return n == 0 ? v : unchecked((nint)((nuint)v >> n | (nuint)v << ((IntPtr.Size * 8) - n))); }
    public static nint CreateChecked<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((nint)Into.Signed<nint, TOther>(value, nint.MinValue, nint.MaxValue, 0));
    public static nint CreateSaturating<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((nint)Into.Signed<nint, TOther>(value, nint.MinValue, nint.MaxValue, 1));
    public static nint CreateTruncating<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((nint)Into.Signed<nint, TOther>(value, nint.MinValue, nint.MaxValue, 2));
    public static TypeCode GetTypeCode(nint v) => TypeCode.Object;
    public static int CompareTo(nint v, object value) => value == null ? 1 : value is nint o ? v < o ? -1 : v > o ? 1 : 0 : throw Wrong.Type("IntPtr");
    public static bool Equals(nint v, object value) => value is nint o && v == o;
    public static bool Equals(nint v, nint other) => v == other;
    public static int GetHashCode(nint v) => ((long)v).GetHashCode();
    public static int CompareTo(nint v, nint o) => v < o ? -1 : v > o ? 1 : 0;
    public static nint Add(nint v, int offset) => v + (nint)offset;
    public static nint Subtract(nint v, int offset) => v - (nint)offset;
    public static nint get_MaxValue() => unchecked((nint)long.MaxValue);
    public static nint get_MinValue() => unchecked((nint)long.MinValue);
    public static int get_Size() => 8;
    public static string ToString(nint v) => ((long)v).ToString();
    public static string ToString(nint v, string format) => ((long)v).ToString(format);
    public static string ToString(nint v, IFormatProvider provider) => ((long)v).ToString(provider);
    public static string ToString(nint v, string format, IFormatProvider provider) => ((long)v).ToString(format, provider);
    public static nint Parse(string s) => (nint)long.Parse(s);
    public static nint Parse(string s, NumberStyles style) => (nint)long.Parse(s, style);
    public static nint Parse(string s, IFormatProvider provider) => (nint)long.Parse(s, provider);
    public static nint Parse(string s, NumberStyles style, IFormatProvider provider) => (nint)long.Parse(s, style, provider);
    public static bool TryParse(string s, out nint result) { bool ok = long.TryParse(s, out long r); result = (nint)r; return ok; }
    public static bool TryParse(string s, IFormatProvider provider, out nint result) { bool ok = long.TryParse(s, provider, out long r); result = (nint)r; return ok; }
    public static bool TryParse(string s, NumberStyles style, IFormatProvider provider, out nint result) { bool ok = long.TryParse(s, style, provider, out long r); result = (nint)r; return ok; }
}

static class System_UIntPtr
{
    public static nuint Max(nuint x, nuint y) => x > y ? x : y;
    public static nuint Min(nuint x, nuint y) => x < y ? x : y;
    public static nuint Clamp(nuint value, nuint min, nuint max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;
    public static int Sign(nuint value) => value > 0 ? 1 : 0;
    public static bool IsEvenInteger(nuint value) => (value & 1) == 0;
    public static bool IsOddInteger(nuint value) => (value & 1) != 0;
    public static bool IsPow2(nuint value) => value > 0 && (value & (value - 1)) == 0;
    public static (nuint Quotient, nuint Remainder) DivRem(nuint left, nuint right) => ((nuint)(left / right), (nuint)(left % right));
    public static nuint PopCount(nuint v) => (nuint)BitOperations.PopCount((ulong)v);
    public static nuint LeadingZeroCount(nuint v) => (nuint)(BitOperations.LeadingZeroCount((ulong)v));
    public static nuint TrailingZeroCount(nuint v) => (nuint)BitOperations.TrailingZeroCount((ulong)v);
    public static nuint Log2(nuint v) => (nuint)BitOperations.Log2((ulong)v);
    public static nuint RotateLeft(nuint v, int by) { int n = by & ((IntPtr.Size * 8) - 1); return n == 0 ? v : unchecked((nuint)((nuint)v << n | (nuint)v >> ((IntPtr.Size * 8) - n))); }
    public static nuint RotateRight(nuint v, int by) { int n = by & ((IntPtr.Size * 8) - 1); return n == 0 ? v : unchecked((nuint)((nuint)v >> n | (nuint)v << ((IntPtr.Size * 8) - n))); }
    public static nuint CreateChecked<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((nuint)Into.Unsigned<nuint, TOther>(value, nuint.MaxValue, 0));
    public static nuint CreateSaturating<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((nuint)Into.Unsigned<nuint, TOther>(value, nuint.MaxValue, 1));
    public static nuint CreateTruncating<TOther>(TOther value) where TOther : INumberBase<TOther> => unchecked((nuint)Into.Unsigned<nuint, TOther>(value, nuint.MaxValue, 2));
    public static TypeCode GetTypeCode(nuint v) => TypeCode.Object;
    public static int CompareTo(nuint v, object value) => value == null ? 1 : value is nuint o ? v < o ? -1 : v > o ? 1 : 0 : throw Wrong.Type("UIntPtr");
    public static bool Equals(nuint v, object value) => value is nuint o && v == o;
    public static bool Equals(nuint v, nuint other) => v == other;
    public static int GetHashCode(nuint v) => ((ulong)v).GetHashCode();
    public static int CompareTo(nuint v, nuint o) => v < o ? -1 : v > o ? 1 : 0;
    public static nuint Add(nuint v, int offset) => v + (nuint)offset;
    public static nuint Subtract(nuint v, int offset) => v - (nuint)offset;
    public static nuint get_MaxValue() => unchecked((nuint)ulong.MaxValue);
    public static nuint get_MinValue() => unchecked((nuint)ulong.MinValue);
    public static int get_Size() => 8;
    public static string ToString(nuint v) => ((ulong)v).ToString();
    public static string ToString(nuint v, string format) => ((ulong)v).ToString(format);
    public static string ToString(nuint v, IFormatProvider provider) => ((ulong)v).ToString(provider);
    public static string ToString(nuint v, string format, IFormatProvider provider) => ((ulong)v).ToString(format, provider);
    public static nuint Parse(string s) => (nuint)ulong.Parse(s);
    public static nuint Parse(string s, NumberStyles style) => (nuint)ulong.Parse(s, style);
    public static nuint Parse(string s, IFormatProvider provider) => (nuint)ulong.Parse(s, provider);
    public static nuint Parse(string s, NumberStyles style, IFormatProvider provider) => (nuint)ulong.Parse(s, style, provider);
    public static bool TryParse(string s, out nuint result) { bool ok = ulong.TryParse(s, out ulong r); result = (nuint)r; return ok; }
    public static bool TryParse(string s, IFormatProvider provider, out nuint result) { bool ok = ulong.TryParse(s, provider, out ulong r); result = (nuint)r; return ok; }
    public static bool TryParse(string s, NumberStyles style, IFormatProvider provider, out nuint result) { bool ok = ulong.TryParse(s, style, provider, out ulong r); result = (nuint)r; return ok; }
}

static class System_Double
{
    public static bool IsNegative(double v) => BitConverter.DoubleToInt64Bits(v) < 0;
    public static bool IsPositive(double v) => BitConverter.DoubleToInt64Bits(v) >= 0;
    public static bool IsNormal(double v) { int e = (int)(BitConverter.DoubleToInt64Bits(v) >> 52) & 2047; return e != 0 && e != 2047; }
    public static bool IsSubnormal(double v) => v != 0 && ((int)(BitConverter.DoubleToInt64Bits(v) >> 52) & 2047) == 0;
    public static bool IsInteger(double v) => double.IsFinite(v) && v == Math.Truncate(v);
    public static bool IsEvenInteger(double v) => IsInteger(v) && Math.Abs(v % 2) == 0;
    public static bool IsOddInteger(double v) => IsInteger(v) && Math.Abs(v % 2) == 1;
    public static bool IsRealNumber(double v) => v == v;
    public static bool IsPow2(double v) { if (!(v > 0) || double.IsInfinity(v)) return false; long f = BitConverter.DoubleToInt64Bits(v) & ((long)1 << 52) - 1; return IsNormal(v) ? f == 0 : (f & f - 1) == 0; }
    public static bool op_Equality(double left, double right) => left == right;
    public static bool op_Inequality(double left, double right) => left != right;
    public static bool op_LessThan(double left, double right) => left < right;
    public static bool op_GreaterThan(double left, double right) => left > right;
    public static bool op_LessThanOrEqual(double left, double right) => left <= right;
    public static bool op_GreaterThanOrEqual(double left, double right) => left >= right;
    public static TypeCode GetTypeCode(double v) => TypeCode.Double;
    public static int CompareTo(double v, object value) => value == null ? 1 : value is double o ? v.CompareTo(o) : throw Wrong.Type("Double");
    public static double Log2(double x) => Math.Log2(x);
    public static double Exp(double x) => Math.Exp(x);
    public static double Ceiling(double x) => Math.Ceiling(x);
    public static double Floor(double x) => Math.Floor(x);
    public static double Round(double x) => Math.Round(x);
    public static double Truncate(double x) => Math.Truncate(x);
    public static double Acosh(double x) => Math.Acosh(x);
    public static double Asinh(double x) => Math.Asinh(x);
    public static double Atanh(double x) => Math.Atanh(x);
    public static double Cosh(double x) => Math.Cosh(x);
    public static double Sinh(double x) => Math.Sinh(x);
    public static double Tanh(double x) => Math.Tanh(x);
    public static double Log(double x) => Math.Log(x);
    public static double Log10(double x) => Math.Log10(x);
    public static double Abs(double x) => Math.Abs(x);
    public static double Cbrt(double x) => Math.Cbrt(x);
    public static double Sqrt(double x) => Math.Sqrt(x);
    public static double Acos(double x) => Math.Acos(x);
    public static double Asin(double x) => Math.Asin(x);
    public static double Atan(double x) => Math.Atan(x);
    public static double Cos(double x) => Math.Cos(x);
    public static double Sin(double x) => Math.Sin(x);
    public static double Tan(double x) => Math.Tan(x);
    public static double BitDecrement(double x) => Math.BitDecrement(x);
    public static double BitIncrement(double x) => Math.BitIncrement(x);
    public static double Atan2(double x, double y) => Math.Atan2(x, y);
    public static double Log(double x, double y) => Math.Log(x, y);
    public static double CopySign(double x, double y) => Math.CopySign(x, y);
    public static double Max(double x, double y) => Math.Max(x, y);
    public static double Min(double x, double y) => Math.Min(x, y);
    public static double MaxMagnitude(double x, double y) => Math.MaxMagnitude(x, y);
    public static double MinMagnitude(double x, double y) => Math.MinMagnitude(x, y);
    public static double Pow(double x, double y) => Math.Pow(x, y);
    public static double Ieee754Remainder(double x, double y) => Math.IEEERemainder(x, y);
    public static double Round(double x, int digits) => Math.Round(x, digits);
    public static double Round(double x, MidpointRounding mode) => Math.Round(x, mode);
    public static double Round(double x, int digits, MidpointRounding mode) => Math.Round(x, digits, mode);
    public static double FusedMultiplyAdd(double x, double y, double z) => Math.FusedMultiplyAdd(x, y, z);
    public static double MultiplyAddEstimate(double x, double y, double z) => Math.FusedMultiplyAdd(x, y, z);
    public static int ILogB(double x) => Math.ILogB(x);
    public static double ScaleB(double x, int n) => Math.ScaleB(x, n);
    public static int Sign(double x) => Math.Sign(x);
    public static (double Sin, double Cos) SinCos(double x) => (Math.Sin(x), Math.Cos(x));
    public static double ExpM1(double x) => Math.Exp(x) - 1;
    public static double Exp2(double x) => Math.Pow(2, x);
    public static double Exp2M1(double x) => Math.Pow(2, x) - 1;
    public static double Exp10(double x) => Math.Pow(10, x);
    public static double Exp10M1(double x) => Math.Pow(10, x) - 1;
    public static double LogP1(double x) => Math.Log(x + 1);
    public static double Log2P1(double x) => Math.Log2(x + 1);
    public static double Log10P1(double x) => Math.Log10(x + 1);
    public static double Atan2Pi(double y, double x) => Math.Atan2(y, x) / Math.PI;
    public static double AcosPi(double x) => Math.Acos(x) / Math.PI;
    public static double AsinPi(double x) => Math.Asin(x) / Math.PI;
    public static double AtanPi(double x) => Math.Atan(x) / Math.PI;
    public static double DegreesToRadians(double degrees) => degrees * Math.PI / 180;
    public static double RadiansToDegrees(double radians) => radians * 180 / Math.PI;
    public static double Lerp(double from, double to, double amount) => from * (1 - amount) + to * amount;
    public static double ReciprocalEstimate(double x) => 1 / x;
    public static double ReciprocalSqrtEstimate(double x) => 1 / Math.Sqrt(x);
    public static double MaxNative(double x, double y) => x > y ? x : y;
    public static double MinNative(double x, double y) => x < y ? x : y;
    public static double MaxNumber(double x, double y) => x != y ? double.IsNaN(y) ? x : y < x ? x : y : IsNegative(y) ? x : y;
    public static double MinNumber(double x, double y) => x != y ? double.IsNaN(y) ? x : x < y ? x : y : IsNegative(x) ? x : y;
    public static double MaxMagnitudeNumber(double x, double y) { double a = Math.Abs(x), b = Math.Abs(y); return a > b || double.IsNaN(b) ? x : a == b ? IsNegative(x) ? y : x : y; }
    public static double MinMagnitudeNumber(double x, double y) { double a = Math.Abs(x), b = Math.Abs(y); return a < b || double.IsNaN(b) ? x : a == b ? IsNegative(x) ? x : y : y; }
    public static double Clamp(double value, double min, double max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;
    public static double ClampNative(double value, double min, double max) => min > max ? throw Wrong.Order(min, max) : MinNative(MaxNative(value, min), max);
    public static double Hypot(double x, double y) => Reals.Hypot(x, y);
    public static double RootN(double x, int n) => n == 2 ? x != 0 ? Math.Sqrt(x) : 0 : n == 3 ? Math.Cbrt(x) : (double)Reals.Root(x, n);
    public static double CosPi(double x) => (double)Reals.CosPi(x);
    public static double SinPi(double x) => (double)Reals.SinPi(x);
    public static double TanPi(double x) => (double)(Reals.SinPi(x) / Reals.CosPi(x));
    public static (double SinPi, double CosPi) SinCosPi(double x) => ((double)Reals.SinPi(x), (double)Reals.CosPi(x));
    public static double CreateChecked<TOther>(TOther value) where TOther : INumberBase<TOther> => (double)Into.Real<double, TOther>(value, 0);
    public static double CreateSaturating<TOther>(TOther value) where TOther : INumberBase<TOther> => (double)Into.Real<double, TOther>(value, 1);
    public static double CreateTruncating<TOther>(TOther value) where TOther : INumberBase<TOther> => (double)Into.Real<double, TOther>(value, 2);
    public static TInteger ConvertToInteger<TInteger>(double value) where TInteger : IBinaryInteger<TInteger> => TInteger.CreateSaturating(value);
    public static TInteger ConvertToIntegerNative<TInteger>(double value) where TInteger : IBinaryInteger<TInteger> => TInteger.CreateSaturating(value);
}

static class System_Single
{
    public static bool IsNegative(float v) => BitConverter.SingleToInt32Bits(v) < 0;
    public static bool IsPositive(float v) => BitConverter.SingleToInt32Bits(v) >= 0;
    public static bool IsNormal(float v) { int e = (int)(BitConverter.SingleToInt32Bits(v) >> 23) & 255; return e != 0 && e != 255; }
    public static bool IsSubnormal(float v) => v != 0 && ((int)(BitConverter.SingleToInt32Bits(v) >> 23) & 255) == 0;
    public static bool IsInteger(float v) => float.IsFinite(v) && v == MathF.Truncate(v);
    public static bool IsEvenInteger(float v) => IsInteger(v) && MathF.Abs(v % 2) == 0;
    public static bool IsOddInteger(float v) => IsInteger(v) && MathF.Abs(v % 2) == 1;
    public static bool IsRealNumber(float v) => v == v;
    public static bool IsPow2(float v) { if (!(v > 0) || float.IsInfinity(v)) return false; int f = BitConverter.SingleToInt32Bits(v) & ((int)1 << 23) - 1; return IsNormal(v) ? f == 0 : (f & f - 1) == 0; }
    public static bool op_Equality(float left, float right) => left == right;
    public static bool op_Inequality(float left, float right) => left != right;
    public static bool op_LessThan(float left, float right) => left < right;
    public static bool op_GreaterThan(float left, float right) => left > right;
    public static bool op_LessThanOrEqual(float left, float right) => left <= right;
    public static bool op_GreaterThanOrEqual(float left, float right) => left >= right;
    public static TypeCode GetTypeCode(float v) => TypeCode.Single;
    public static int CompareTo(float v, object value) => value == null ? 1 : value is float o ? v.CompareTo(o) : throw Wrong.Type("Single");
    public static float Log2(float x) => MathF.Log2(x);
    public static float Exp(float x) => MathF.Exp(x);
    public static float Ceiling(float x) => MathF.Ceiling(x);
    public static float Floor(float x) => MathF.Floor(x);
    public static float Round(float x) => MathF.Round(x);
    public static float Truncate(float x) => MathF.Truncate(x);
    public static float Acosh(float x) => MathF.Acosh(x);
    public static float Asinh(float x) => MathF.Asinh(x);
    public static float Atanh(float x) => MathF.Atanh(x);
    public static float Cosh(float x) => MathF.Cosh(x);
    public static float Sinh(float x) => MathF.Sinh(x);
    public static float Tanh(float x) => MathF.Tanh(x);
    public static float Log(float x) => MathF.Log(x);
    public static float Log10(float x) => MathF.Log10(x);
    public static float Abs(float x) => MathF.Abs(x);
    public static float Cbrt(float x) => MathF.Cbrt(x);
    public static float Sqrt(float x) => MathF.Sqrt(x);
    public static float Acos(float x) => MathF.Acos(x);
    public static float Asin(float x) => MathF.Asin(x);
    public static float Atan(float x) => MathF.Atan(x);
    public static float Cos(float x) => MathF.Cos(x);
    public static float Sin(float x) => MathF.Sin(x);
    public static float Tan(float x) => MathF.Tan(x);
    public static float BitDecrement(float x) => MathF.BitDecrement(x);
    public static float BitIncrement(float x) => MathF.BitIncrement(x);
    public static float Atan2(float x, float y) => MathF.Atan2(x, y);
    public static float Log(float x, float y) => MathF.Log(x, y);
    public static float CopySign(float x, float y) => MathF.CopySign(x, y);
    public static float Max(float x, float y) => MathF.Max(x, y);
    public static float Min(float x, float y) => MathF.Min(x, y);
    public static float MaxMagnitude(float x, float y) => MathF.MaxMagnitude(x, y);
    public static float MinMagnitude(float x, float y) => MathF.MinMagnitude(x, y);
    public static float Pow(float x, float y) => MathF.Pow(x, y);
    public static float Ieee754Remainder(float x, float y) => MathF.IEEERemainder(x, y);
    public static float Round(float x, int digits) => MathF.Round(x, digits);
    public static float Round(float x, MidpointRounding mode) => MathF.Round(x, mode);
    public static float Round(float x, int digits, MidpointRounding mode) => MathF.Round(x, digits, mode);
    public static float FusedMultiplyAdd(float x, float y, float z) => MathF.FusedMultiplyAdd(x, y, z);
    public static float MultiplyAddEstimate(float x, float y, float z) => MathF.FusedMultiplyAdd(x, y, z);
    public static int ILogB(float x) => MathF.ILogB(x);
    public static float ScaleB(float x, int n) => MathF.ScaleB(x, n);
    public static int Sign(float x) => MathF.Sign(x);
    public static (float Sin, float Cos) SinCos(float x) => (MathF.Sin(x), MathF.Cos(x));
    public static float ExpM1(float x) => MathF.Exp(x) - 1;
    public static float Exp2(float x) => MathF.Pow(2, x);
    public static float Exp2M1(float x) => MathF.Pow(2, x) - 1;
    public static float Exp10(float x) => MathF.Pow(10, x);
    public static float Exp10M1(float x) => MathF.Pow(10, x) - 1;
    public static float LogP1(float x) => MathF.Log(x + 1);
    public static float Log2P1(float x) => MathF.Log2(x + 1);
    public static float Log10P1(float x) => MathF.Log10(x + 1);
    public static float Atan2Pi(float y, float x) => MathF.Atan2(y, x) / MathF.PI;
    public static float AcosPi(float x) => MathF.Acos(x) / MathF.PI;
    public static float AsinPi(float x) => MathF.Asin(x) / MathF.PI;
    public static float AtanPi(float x) => MathF.Atan(x) / MathF.PI;
    public static float DegreesToRadians(float degrees) => degrees * MathF.PI / 180;
    public static float RadiansToDegrees(float radians) => radians * 180 / MathF.PI;
    public static float Lerp(float from, float to, float amount) => from * (1 - amount) + to * amount;
    public static float ReciprocalEstimate(float x) => 1 / x;
    public static float ReciprocalSqrtEstimate(float x) => 1 / MathF.Sqrt(x);
    public static float MaxNative(float x, float y) => x > y ? x : y;
    public static float MinNative(float x, float y) => x < y ? x : y;
    public static float MaxNumber(float x, float y) => x != y ? float.IsNaN(y) ? x : y < x ? x : y : IsNegative(y) ? x : y;
    public static float MinNumber(float x, float y) => x != y ? float.IsNaN(y) ? x : x < y ? x : y : IsNegative(x) ? x : y;
    public static float MaxMagnitudeNumber(float x, float y) { float a = MathF.Abs(x), b = MathF.Abs(y); return a > b || float.IsNaN(b) ? x : a == b ? IsNegative(x) ? y : x : y; }
    public static float MinMagnitudeNumber(float x, float y) { float a = MathF.Abs(x), b = MathF.Abs(y); return a < b || float.IsNaN(b) ? x : a == b ? IsNegative(x) ? x : y : y; }
    public static float Clamp(float value, float min, float max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;
    public static float ClampNative(float value, float min, float max) => min > max ? throw Wrong.Order(min, max) : MinNative(MaxNative(value, min), max);
    public static float Hypot(float x, float y) => float.IsInfinity(x) || float.IsInfinity(y) ? float.PositiveInfinity : (float)Math.Sqrt((double)x * x + (double)y * y);
    public static float RootN(float x, int n) => n == 2 ? x != 0 ? MathF.Sqrt(x) : 0 : n == 3 ? MathF.Cbrt(x) : (float)Reals.Root(x, n);
    public static float CosPi(float x) => (float)Reals.CosPi(x);
    public static float SinPi(float x) => (float)Reals.SinPi(x);
    public static float TanPi(float x) => (float)(Reals.SinPi(x) / Reals.CosPi(x));
    public static (float SinPi, float CosPi) SinCosPi(float x) => ((float)Reals.SinPi(x), (float)Reals.CosPi(x));
    public static float CreateChecked<TOther>(TOther value) where TOther : INumberBase<TOther> => (float)Into.Real<float, TOther>(value, 0);
    public static float CreateSaturating<TOther>(TOther value) where TOther : INumberBase<TOther> => (float)Into.Real<float, TOther>(value, 1);
    public static float CreateTruncating<TOther>(TOther value) where TOther : INumberBase<TOther> => (float)Into.Real<float, TOther>(value, 2);
    public static TInteger ConvertToInteger<TInteger>(float value) where TInteger : IBinaryInteger<TInteger> => TInteger.CreateSaturating(value);
    public static TInteger ConvertToIntegerNative<TInteger>(float value) where TInteger : IBinaryInteger<TInteger> => TInteger.CreateSaturating(value);
}

static partial class System_Math
{
    public static (sbyte Quotient, sbyte Remainder) DivRem(sbyte left, sbyte right) => ((sbyte)(left / right), (sbyte)(left % right));
    public static sbyte Clamp(sbyte value, sbyte min, sbyte max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;
    public static (byte Quotient, byte Remainder) DivRem(byte left, byte right) => ((byte)(left / right), (byte)(left % right));
    public static byte Clamp(byte value, byte min, byte max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;
    public static (short Quotient, short Remainder) DivRem(short left, short right) => ((short)(left / right), (short)(left % right));
    public static short Clamp(short value, short min, short max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;
    public static (ushort Quotient, ushort Remainder) DivRem(ushort left, ushort right) => ((ushort)(left / right), (ushort)(left % right));
    public static ushort Clamp(ushort value, ushort min, ushort max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;
    public static (int Quotient, int Remainder) DivRem(int left, int right) => ((int)(left / right), (int)(left % right));
    public static int Clamp(int value, int min, int max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;
    public static (uint Quotient, uint Remainder) DivRem(uint left, uint right) => ((uint)(left / right), (uint)(left % right));
    public static uint Clamp(uint value, uint min, uint max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;
    public static (long Quotient, long Remainder) DivRem(long left, long right) => ((long)(left / right), (long)(left % right));
    public static long Clamp(long value, long min, long max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;
    public static (ulong Quotient, ulong Remainder) DivRem(ulong left, ulong right) => ((ulong)(left / right), (ulong)(left % right));
    public static ulong Clamp(ulong value, ulong min, ulong max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;
    public static (nint Quotient, nint Remainder) DivRem(nint left, nint right) => ((nint)(left / right), (nint)(left % right));
    public static nint Clamp(nint value, nint min, nint max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;
    public static (nuint Quotient, nuint Remainder) DivRem(nuint left, nuint right) => ((nuint)(left / right), (nuint)(left % right));
    public static nuint Clamp(nuint value, nuint min, nuint max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;
}
