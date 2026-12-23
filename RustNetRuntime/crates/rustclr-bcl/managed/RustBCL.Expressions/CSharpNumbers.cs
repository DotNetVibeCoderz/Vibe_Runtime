// Arithmetic on boxed numbers, as C# does it on the numbers themselves.

using System;
using System.Linq.Expressions;

namespace Microsoft.CSharp.RuntimeBinder
{
    static class Numbers
    {
        /// <summary>What there are operators for, in the order they are tried.</summary>
        internal static readonly Type[] Kinds = { typeof(int), typeof(uint), typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal) };

        internal static bool IsInteger(Type t) => !t.IsEnum && Type.GetTypeCode(t) is >= TypeCode.SByte and <= TypeCode.UInt64;
        /// <summary>A number, a char or an enum.</summary>
        internal static bool IsNumber(Type t) => Type.GetTypeCode(t) is >= TypeCode.Char and <= TypeCode.Decimal;

        internal static bool Widens(Type from, Type to)
        {
            if (from.IsEnum || to.IsEnum) return false;
            TypeCode f = Type.GetTypeCode(from), t = Type.GetTypeCode(to);
            bool real = t is TypeCode.Single or TypeCode.Double or TypeCode.Decimal;
            return f switch
            {
                TypeCode.SByte => real || t is TypeCode.Int16 or TypeCode.Int32 or TypeCode.Int64,
                TypeCode.Byte => real || t is >= TypeCode.Int16 and <= TypeCode.UInt64,
                TypeCode.Int16 => real || t is TypeCode.Int32 or TypeCode.Int64,
                TypeCode.UInt16 => real || t is >= TypeCode.Int32 and <= TypeCode.UInt64,
                TypeCode.Char => real || t is >= TypeCode.UInt16 and <= TypeCode.UInt64,
                TypeCode.Int32 => real || t is TypeCode.Int64,
                TypeCode.UInt32 => real || t is TypeCode.Int64 or TypeCode.UInt64,
                TypeCode.Int64 or TypeCode.UInt64 => real,
                TypeCode.Single => t == TypeCode.Double,
                _ => false,
            };
        }

        /// <summary>Whether an int constant fits a type it does not convert to otherwise.</summary>
        internal static bool Holds(TypeCode t, int v) => t switch
        {
            TypeCode.SByte => v is >= sbyte.MinValue and <= sbyte.MaxValue, TypeCode.Byte => v is >= 0 and <= byte.MaxValue,
            TypeCode.Int16 => v is >= short.MinValue and <= short.MaxValue, TypeCode.UInt16 => v is >= 0 and <= ushort.MaxValue,
            TypeCode.UInt32 or TypeCode.UInt64 => v >= 0, _ => false,
        };

        internal static bool IsZero(object v) => v is ulong u ? u == 0 : Long(v) == 0;

        /// <summary>The type both operands are taken to; Empty where there is none.</summary>
        internal static TypeCode Promoted(in Arg x, in Arg y)
        {
            Type l = x.Bare ?? y.Bare, r = y.Bare ?? x.Bare;
            if (l.IsEnum || r.IsEnum || !IsNumber(l) || !IsNumber(r)) return TypeCode.Empty;
            TypeCode a = Type.GetTypeCode(l), b = Type.GetTypeCode(r);
            bool either(TypeCode c) => a == c || b == c;
            if (either(TypeCode.Decimal)) return either(TypeCode.Single) || either(TypeCode.Double) ? TypeCode.Empty : TypeCode.Decimal;
            if (either(TypeCode.Double)) return TypeCode.Double;
            if (either(TypeCode.Single)) return TypeCode.Single;
            bool signed(TypeCode c) => c is TypeCode.SByte or TypeCode.Int16 or TypeCode.Int32 or TypeCode.Int64;
            bool positive(in Arg v) => v.Constant && v.Value != null && Long(v.Value) >= 0;
            if (either(TypeCode.UInt64)) return signed(a) && !positive(x) || signed(b) && !positive(y) ? TypeCode.Empty : TypeCode.UInt64;
            if (either(TypeCode.Int64)) return TypeCode.Int64;
            if (either(TypeCode.UInt32)) return signed(a) && !positive(x) || signed(b) && !positive(y) ? TypeCode.Int64 : TypeCode.UInt32;
            return TypeCode.Int32;
        }

        internal static long Long(object v) => v switch
        {
            int i => i, long l => l, uint u => u, ulong u => unchecked((long)u), short s => s, ushort s => s, byte b => b, sbyte b => b, char c => c,
            Enum e => Long(System.Convert.ChangeType(e, Enum.GetUnderlyingType(e.GetType()))), _ => throw new InvalidCastException(),
        };

        static double Real(object v) => v switch { double d => d, float f => f, ulong u => u, _ => Long(v) };
        static float Single(object v) => v switch { float f => f, double d => (float)d, ulong u => u, _ => Long(v) };
        static decimal Decimal(object v) => v switch { decimal m => m, double d => (decimal)d, float f => (decimal)f, ulong u => u, _ => Long(v) };

        internal static object Change(object v, TypeCode to, bool ck)
        {
            switch (to)
            {
                case TypeCode.Double: return v is decimal m ? (double)m : Real(v);
                case TypeCode.Single: return v is decimal n ? (float)n : Single(v);
                case TypeCode.Decimal: return Decimal(v);
            }
            if (v is decimal exact)
                return to switch
                {
                    TypeCode.Int32 => (int)exact, TypeCode.Int64 => (long)exact, TypeCode.UInt32 => (uint)exact, TypeCode.UInt64 => (ulong)exact, TypeCode.Int16 => (short)exact,
                    TypeCode.UInt16 => (ushort)exact, TypeCode.Byte => (byte)exact, TypeCode.SByte => (sbyte)exact, TypeCode.Char => (char)exact, _ => throw new InvalidCastException(),
                };
            if (v is double or float)
            {
                double d = Real(v);
                if (ck)
                    checked
                    {
                        return to switch
                        {
                            TypeCode.Int32 => (int)d, TypeCode.Int64 => (long)d, TypeCode.UInt32 => (uint)d, TypeCode.UInt64 => (ulong)d, TypeCode.Int16 => (short)d,
                            TypeCode.UInt16 => (ushort)d, TypeCode.Byte => (byte)d, TypeCode.SByte => (sbyte)d, TypeCode.Char => (char)d, _ => throw new InvalidCastException(),
                        };
                    }
                return to switch
                {
                    TypeCode.Int32 => (int)d, TypeCode.Int64 => (long)d, TypeCode.UInt32 => (uint)d, TypeCode.UInt64 => (ulong)d, TypeCode.Int16 => (short)d,
                    TypeCode.UInt16 => (ushort)d, TypeCode.Byte => (byte)d, TypeCode.SByte => (sbyte)d, TypeCode.Char => (char)d, _ => throw new InvalidCastException(),
                };
            }
            long i = Long(v);
            if (!ck)
                unchecked
                {
                    return to switch
                    {
                        TypeCode.Int32 => (int)i, TypeCode.Int64 => i, TypeCode.UInt32 => (uint)i, TypeCode.UInt64 => (ulong)i, TypeCode.Int16 => (short)i,
                        TypeCode.UInt16 => (ushort)i, TypeCode.Byte => (byte)i, TypeCode.SByte => (sbyte)i, TypeCode.Char => (char)i, _ => throw new InvalidCastException(),
                    };
                }
            if (v is ulong big && big > long.MaxValue) return to == TypeCode.UInt64 ? big : throw new OverflowException();
            checked
            {
                return to switch
                {
                    TypeCode.Int32 => (int)i, TypeCode.Int64 => i, TypeCode.UInt32 => (uint)i, TypeCode.UInt64 => (ulong)i, TypeCode.Int16 => (short)i,
                    TypeCode.UInt16 => (ushort)i, TypeCode.Byte => (byte)i, TypeCode.SByte => (sbyte)i, TypeCode.Char => (char)i, _ => throw new InvalidCastException(),
                };
            }
        }

        internal static object Shift(object v, int by, bool left) => v switch
        {
            int i => left ? i << by : i >> by, uint u => left ? u << by : u >> by, long l => left ? l << by : l >> by, ulong u => left ? u << by : u >> by, _ => throw new InvalidCastException(),
        };

        /// <summary>An operator on two numbers of these types; null where the type it is done in has none.</summary>
        internal static Func<object, object, object> Operator(ExpressionType op, TypeCode code, Type l, Type r, bool ck)
        {
            switch (code)
            {
                case TypeCode.Int32:
                    Func<object, object, object> f = Int(op, ck);
                    if (l == typeof(int) && r == typeof(int)) return f;
                    return f == null ? null : (a, b) => f((int)Long(a), (int)Long(b));
                case TypeCode.Double:
                    Func<object, object, object> g = Double(op);
                    if (l == typeof(double) && r == typeof(double)) return g;
                    return g == null ? null : (a, b) => g(Real(a), Real(b));
                case TypeCode.Int64: return Int64(op, 1, 1, ck) == null ? null : (a, b) => Int64(op, Long(a), Long(b), ck);
                case TypeCode.UInt32: return UInt32(op, 1, 1, ck) == null ? null : (a, b) => UInt32(op, (uint)Long(a), (uint)Long(b), ck);
                case TypeCode.UInt64: return UInt64(op, 1, 1, ck) == null ? null : (a, b) => UInt64(op, (ulong)Long(a), (ulong)Long(b), ck);
                case TypeCode.Single: return Single(op, 1, 1) == null ? null : (a, b) => Single(op, Single(a), Single(b));
                case TypeCode.Decimal: return Decimal(op, 1, 1) == null ? null : (a, b) => Decimal(op, Decimal(a), Decimal(b));
                default: return null;
            }
        }

        /// <summary>The operators of loops, in one step; null for the others.</summary>
        internal static Func<object[], object> Direct(ExpressionType op, Type l, Type r, bool ck)
        {
            if (l != r) return null;
            if (l == typeof(int) && !ck)
                return op switch
                {
                    ExpressionType.Add => a => (int)a[0] + (int)a[1], ExpressionType.Subtract => a => (int)a[0] - (int)a[1], ExpressionType.Multiply => a => (int)a[0] * (int)a[1],
                    ExpressionType.Equal => a => (int)a[0] == (int)a[1], ExpressionType.NotEqual => a => (int)a[0] != (int)a[1],
                    ExpressionType.LessThan => a => (int)a[0] < (int)a[1], ExpressionType.LessThanOrEqual => a => (int)a[0] <= (int)a[1],
                    ExpressionType.GreaterThan => a => (int)a[0] > (int)a[1], ExpressionType.GreaterThanOrEqual => a => (int)a[0] >= (int)a[1], _ => null,
                };
            if (l == typeof(double))
                return op switch
                {
                    ExpressionType.Add => a => (double)a[0] + (double)a[1], ExpressionType.Subtract => a => (double)a[0] - (double)a[1],
                    ExpressionType.Multiply => a => (double)a[0] * (double)a[1], ExpressionType.Divide => a => (double)a[0] / (double)a[1],
                    ExpressionType.LessThan => a => (double)a[0] < (double)a[1], ExpressionType.GreaterThan => a => (double)a[0] > (double)a[1], _ => null,
                };
            return null;
        }

        static Func<object, object, object> Int(ExpressionType op, bool ck) => op switch
        {
            ExpressionType.Add => ck ? (a, b) => checked((int)a + (int)b) : (a, b) => (int)a + (int)b,
            ExpressionType.Subtract => ck ? (a, b) => checked((int)a - (int)b) : (a, b) => (int)a - (int)b,
            ExpressionType.Multiply => ck ? (a, b) => checked((int)a * (int)b) : (a, b) => (int)a * (int)b,
            ExpressionType.Divide => (a, b) => (int)a / (int)b,
            ExpressionType.Modulo => (a, b) => (int)a % (int)b,
            ExpressionType.And => (a, b) => (int)a & (int)b,
            ExpressionType.Or => (a, b) => (int)a | (int)b,
            ExpressionType.ExclusiveOr => (a, b) => (int)a ^ (int)b,
            ExpressionType.Equal => (a, b) => (int)a == (int)b,
            ExpressionType.NotEqual => (a, b) => (int)a != (int)b,
            ExpressionType.LessThan => (a, b) => (int)a < (int)b,
            ExpressionType.LessThanOrEqual => (a, b) => (int)a <= (int)b,
            ExpressionType.GreaterThan => (a, b) => (int)a > (int)b,
            ExpressionType.GreaterThanOrEqual => (a, b) => (int)a >= (int)b,
            _ => null,
        };

        static Func<object, object, object> Double(ExpressionType op) => op switch
        {
            ExpressionType.Add => (a, b) => (double)a + (double)b,
            ExpressionType.Subtract => (a, b) => (double)a - (double)b,
            ExpressionType.Multiply => (a, b) => (double)a * (double)b,
            ExpressionType.Divide => (a, b) => (double)a / (double)b,
            ExpressionType.Modulo => (a, b) => (double)a % (double)b,
            ExpressionType.Equal => (a, b) => (double)a == (double)b,
            ExpressionType.NotEqual => (a, b) => (double)a != (double)b,
            ExpressionType.LessThan => (a, b) => (double)a < (double)b,
            ExpressionType.LessThanOrEqual => (a, b) => (double)a <= (double)b,
            ExpressionType.GreaterThan => (a, b) => (double)a > (double)b,
            ExpressionType.GreaterThanOrEqual => (a, b) => (double)a >= (double)b,
            _ => null,
        };

        static object Int64(ExpressionType op, long a, long b, bool ck) => op switch
        {
            ExpressionType.Add => ck ? checked(a + b) : a + b, ExpressionType.Subtract => ck ? checked(a - b) : a - b, ExpressionType.Multiply => ck ? checked(a * b) : a * b,
            ExpressionType.Divide => a / b, ExpressionType.Modulo => a % b, ExpressionType.And => a & b, ExpressionType.Or => a | b, ExpressionType.ExclusiveOr => a ^ b,
            ExpressionType.Equal => a == b, ExpressionType.NotEqual => a != b, ExpressionType.LessThan => a < b, ExpressionType.LessThanOrEqual => a <= b,
            ExpressionType.GreaterThan => a > b, ExpressionType.GreaterThanOrEqual => a >= b, _ => null,
        };

        static object UInt32(ExpressionType op, uint a, uint b, bool ck) => op switch
        {
            ExpressionType.Add => ck ? checked(a + b) : a + b, ExpressionType.Subtract => ck ? checked(a - b) : a - b, ExpressionType.Multiply => ck ? checked(a * b) : a * b,
            ExpressionType.Divide => a / b, ExpressionType.Modulo => a % b, ExpressionType.And => a & b, ExpressionType.Or => a | b, ExpressionType.ExclusiveOr => a ^ b,
            ExpressionType.Equal => a == b, ExpressionType.NotEqual => a != b, ExpressionType.LessThan => a < b, ExpressionType.LessThanOrEqual => a <= b,
            ExpressionType.GreaterThan => a > b, ExpressionType.GreaterThanOrEqual => a >= b, _ => null,
        };

        static object UInt64(ExpressionType op, ulong a, ulong b, bool ck) => op switch
        {
            ExpressionType.Add => ck ? checked(a + b) : a + b, ExpressionType.Subtract => ck ? checked(a - b) : a - b, ExpressionType.Multiply => ck ? checked(a * b) : a * b,
            ExpressionType.Divide => a / b, ExpressionType.Modulo => a % b, ExpressionType.And => a & b, ExpressionType.Or => a | b, ExpressionType.ExclusiveOr => a ^ b,
            ExpressionType.Equal => a == b, ExpressionType.NotEqual => a != b, ExpressionType.LessThan => a < b, ExpressionType.LessThanOrEqual => a <= b,
            ExpressionType.GreaterThan => a > b, ExpressionType.GreaterThanOrEqual => a >= b, _ => null,
        };

        static object Single(ExpressionType op, float a, float b) => op switch
        {
            ExpressionType.Add => a + b, ExpressionType.Subtract => a - b, ExpressionType.Multiply => a * b, ExpressionType.Divide => a / b, ExpressionType.Modulo => a % b,
            ExpressionType.Equal => a == b, ExpressionType.NotEqual => a != b, ExpressionType.LessThan => a < b, ExpressionType.LessThanOrEqual => a <= b,
            ExpressionType.GreaterThan => a > b, ExpressionType.GreaterThanOrEqual => a >= b, _ => null,
        };

        static object Decimal(ExpressionType op, decimal a, decimal b) => op switch
        {
            ExpressionType.Add => a + b, ExpressionType.Subtract => a - b, ExpressionType.Multiply => a * b, ExpressionType.Divide => a / b, ExpressionType.Modulo => a % b,
            ExpressionType.Equal => a == b, ExpressionType.NotEqual => a != b, ExpressionType.LessThan => a < b, ExpressionType.LessThanOrEqual => a <= b,
            ExpressionType.GreaterThan => a > b, ExpressionType.GreaterThanOrEqual => a >= b, _ => null,
        };

        internal static Func<object, object> Unary(ExpressionType op, Type t, bool ck)
        {
            TypeCode code = Type.GetTypeCode(t);
            if (op is ExpressionType.Increment or ExpressionType.Decrement)
            {
                int by = op == ExpressionType.Increment ? 1 : -1;
                switch (code)
                {
                    case TypeCode.Double: return v => (double)v + by;
                    case TypeCode.Single: return v => (float)v + by;
                    case TypeCode.Decimal: return v => (decimal)v + by;
                    case TypeCode.UInt64: return v => ck ? by > 0 ? checked((ulong)v + 1) : checked((ulong)v - 1) : unchecked((ulong)((long)(ulong)v + by));
                    case TypeCode.Int64: return v => ck ? checked((long)v + by) : (long)v + by;
                    case TypeCode.Int32 when !ck: return v => (int)v + by;
                    default: return v => Change(Long(v) + by, code, ck);
                }
            }
            switch (code)
            {
                case TypeCode.Double: return op == ExpressionType.Negate ? v => -(double)v : op == ExpressionType.UnaryPlus ? v => v : null;
                case TypeCode.Single: return op == ExpressionType.Negate ? v => -(float)v : op == ExpressionType.UnaryPlus ? v => v : null;
                case TypeCode.Decimal: return op == ExpressionType.Negate ? v => -(decimal)v : op == ExpressionType.UnaryPlus ? v => v : null;
                case TypeCode.UInt64: return op == ExpressionType.OnesComplement ? v => ~(ulong)v : op == ExpressionType.UnaryPlus ? v => v : null;
                case TypeCode.Int64: return op switch { ExpressionType.Negate => v => ck ? checked(-(long)v) : -(long)v, ExpressionType.UnaryPlus => v => v, ExpressionType.OnesComplement => v => ~(long)v, _ => null };
                case TypeCode.UInt32: return op switch { ExpressionType.Negate => v => -(long)(uint)v, ExpressionType.UnaryPlus => v => v, ExpressionType.OnesComplement => v => ~(uint)v, _ => null };
                default: return op switch { ExpressionType.Negate => v => ck ? checked(-(int)Long(v)) : -(int)Long(v), ExpressionType.UnaryPlus => v => (int)Long(v), ExpressionType.OnesComplement => v => ~(int)Long(v), _ => null };
            }
        }
    }
}
