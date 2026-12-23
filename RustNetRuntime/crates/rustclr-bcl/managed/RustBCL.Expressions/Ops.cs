// What compiled trees call back into.

using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;

namespace System.Linq.Expressions
{
    /// <summary>The first argument of every compiled lambda.</summary>
    sealed class Closure
    {
        /// <summary>What the code cannot spell as an instruction.</summary>
        public object[] Constants;
        /// <summary>Variables of the lambdas around this one, each in an array of one.</summary>
        public object[][] Outer;

        /// <summary>A lambda inside another, as the delegate it stands for.</summary>
        public static Delegate Nested(object method, object[] constants, Type type, object[][] outer) =>
            ((DynamicMethod)method).CreateDelegate(type, new Closure { Constants = constants, Outer = outer });
    }

    static class Ops
    {
        /// <summary>Conversions of <c>decimal</c> and the like, whose operators differ in their result alone.</summary>
        public static object Change(object value, Type to)
        {
            if (value is DateTime d && to == typeof(DateTimeOffset)) return new DateTimeOffset(d);
            if (to.IsEnum) return Enum.ToObject(to, Change(value, Enum.GetUnderlyingType(to)));
            if (value is decimal m && to != typeof(float) && to != typeof(double)) value = decimal.Truncate(m);
            return System.Convert.ChangeType(value, to, CultureInfo.InvariantCulture);
        }

        public static object Valued(object boxed) => boxed ?? throw new InvalidOperationException("Nullable object must have a value.");

        public static bool? And(bool? a, bool? b) => a == false || b == false ? false : a == null || b == null ? null : true;
        public static bool? Or(bool? a, bool? b) => a == true || b == true ? true : a == null || b == null ? null : false;
        public static bool? Not(bool? a) => a == null ? null : !a.Value;

        public static bool Same(object value, Type type) => value != null && value.GetType() == (Nullable.GetUnderlyingType(type) ?? type);

        public static object Call(MethodInfo method, object target, object[] arguments)
        {
            try { return method.Invoke(target, arguments); }
            catch (TargetInvocationException e) when (e.InnerException != null) { throw e.InnerException; }
        }

        internal static MethodInfo Named(string name) => typeof(Ops).GetMethod(name, BindingFlags.Static | BindingFlags.Public);
    }
}
