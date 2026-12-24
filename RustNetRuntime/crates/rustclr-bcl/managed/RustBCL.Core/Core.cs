// System.DateOnly, System.TimeOnly, System.Version and the typed half of
// custom attributes, in C# over what RustBCL has natively.

using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace System
{
    public sealed class Version : ICloneable, IComparable, IComparable<Version>, IEquatable<Version>
    {
        public Version()
        {
            Build = Revision = -1;
        }

        public Version(int major, int minor) : this(major, minor, -1, -1, 2)
        {
        }

        public Version(int major, int minor, int build) : this(major, minor, build, -1, 3)
        {
        }

        public Version(int major, int minor, int build, int revision) : this(major, minor, build, revision, 4)
        {
        }

        private Version(int major, int minor, int build, int revision, int given)
        {
            if (major < 0 || minor < 0 || (given > 2 && build < 0) || (given > 3 && revision < 0))
                throw new ArgumentOutOfRangeException(null, "Version's parameters must be greater than or equal to zero.");
            Major = major;
            Minor = minor;
            Build = build;
            Revision = revision;
        }

        public Version(string version)
        {
            var parsed = Parse(version);
            Major = parsed.Major;
            Minor = parsed.Minor;
            Build = parsed.Build;
            Revision = parsed.Revision;
        }

        public int Major { get; }
        public int Minor { get; }
        public int Build { get; }
        public int Revision { get; }

        public static Version Parse(string input)
        {
            if (input is null) throw new ArgumentNullException(nameof(input));
            return TryParse(input, out var result) ? result : throw new ArgumentException("Version string portion was too short or too long.", nameof(input));
        }

        public static bool TryParse(string input, out Version result)
        {
            result = null;
            if (input is null) return false;
            var parts = input.Split('.');
            if (parts.Length is < 2 or > 4) return false;
            var numbers = new int[parts.Length];
            for (var i = 0; i < parts.Length; i++)
                if (!int.TryParse(parts[i], out numbers[i]) || numbers[i] < 0) return false;
            result = new Version(numbers[0], numbers[1], parts.Length > 2 ? numbers[2] : -1, parts.Length > 3 ? numbers[3] : -1, 2);
            return true;
        }

        public object Clone() => new Version(Major, Minor, Build, Revision, 2);

        public int CompareTo(Version value)
        {
            if (value is null) return 1;
            if (Major != value.Major) return Major.CompareTo(value.Major);
            if (Minor != value.Minor) return Minor.CompareTo(value.Minor);
            return Build != value.Build ? Build.CompareTo(value.Build) : Revision.CompareTo(value.Revision);
        }

        public int CompareTo(object version) => version is null ? 1 : version is Version v ? CompareTo(v) : throw new ArgumentException("Object must be of type Version.");
        public bool Equals(Version obj) => obj is not null && CompareTo(obj) == 0;
        public override bool Equals(object obj) => obj is Version v && Equals(v);
        public override int GetHashCode() => ((Major & 15) << 28) | ((Minor & 255) << 20) | ((Build & 255) << 12) | (Revision & 4095);

        public override string ToString() => ToString(Build < 0 ? 2 : Revision < 0 ? 3 : 4);

        public string ToString(int fieldCount) => fieldCount switch
        {
            0 => "",
            1 => Major.ToString(),
            2 => Major + "." + Minor,
            3 => Major + "." + Minor + "." + Build,
            _ => Major + "." + Minor + "." + Build + "." + Revision,
        };

        public static bool operator ==(Version v1, Version v2) => v1 is null ? v2 is null : v1.Equals(v2);
        public static bool operator !=(Version v1, Version v2) => !(v1 == v2);
        public static bool operator <(Version v1, Version v2) => v1 is null ? v2 is not null : v1.CompareTo(v2) < 0;
        public static bool operator <=(Version v1, Version v2) => v1 is null || v1.CompareTo(v2) <= 0;
        public static bool operator >(Version v1, Version v2) => v2 < v1;
        public static bool operator >=(Version v1, Version v2) => v2 <= v1;
    }
}

namespace System.Reflection
{
    public static class CustomAttributeExtensions
    {
        private static object[] Find(MemberInfo element, Type type, bool inherit)
        {
            var found = element.GetCustomAttributes(type, inherit);
            // Asked themselves, a property and an event know nothing of what
            // they override: only these methods look there.
            if (!inherit || !(element is PropertyInfo || element is EventInfo)) return found;
            List<object> all = null;
            foreach (MemberInfo above in Overridden(element))
                foreach (object one in above.GetCustomAttributes(type, false))
                {
                    var usage = one.GetType().GetCustomAttributes(typeof(AttributeUsageAttribute), true);
                    if (usage.Length > 0 && !((AttributeUsageAttribute)usage[0]).Inherited) continue;
                    bool several = usage.Length > 0 && ((AttributeUsageAttribute)usage[0]).AllowMultiple, there = false;
                    if (all == null) all = new List<object>(found);
                    foreach (object other in all) there |= other.GetType() == one.GetType();
                    if (several || !there) all.Add(one);
                }
            return all == null ? found : all.ToArray();
        }

        private static MethodInfo Accessor(MemberInfo element) => element is PropertyInfo p
            ? p.GetGetMethod(true) ?? p.GetSetMethod(true)
            : ((EventInfo)element).GetAddMethod(true);

        private static IEnumerable<MemberInfo> Overridden(MemberInfo element)
        {
            const BindingFlags Own = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            MethodInfo accessor = Accessor(element);
            if (accessor == null || !accessor.IsVirtual) yield break;
            MethodInfo first = accessor.GetBaseDefinition();
            if (first.DeclaringType == accessor.DeclaringType) yield break;
            for (Type t = element.DeclaringType.BaseType; t != null && t != typeof(object); t = t.BaseType)
            {
                MemberInfo[] those = element is PropertyInfo ? t.GetProperties(Own) : t.GetEvents(Own);
                foreach (MemberInfo one in those)
                    if (one.Name == element.Name && Accessor(one)?.GetParameters().Length == accessor.GetParameters().Length) yield return one;
                if (t == first.DeclaringType) yield break;
            }
        }

        private static Attribute One(object[] found) => found.Length switch
        {
            0 => null,
            1 => (Attribute)found[0],
            _ => throw new AmbiguousMatchException("Multiple custom attributes of the same type found."),
        };

        public static Attribute GetCustomAttribute(this MemberInfo element, Type attributeType) => One(Find(element, attributeType, true));
        public static Attribute GetCustomAttribute(this MemberInfo element, Type attributeType, bool inherit) => One(Find(element, attributeType, inherit));
        public static T GetCustomAttribute<T>(this MemberInfo element) where T : Attribute => (T)One(Find(element, typeof(T), true));
        public static T GetCustomAttribute<T>(this MemberInfo element, bool inherit) where T : Attribute => (T)One(Find(element, typeof(T), inherit));

        public static IEnumerable<T> GetCustomAttributes<T>(this MemberInfo element) where T : Attribute => Typed<T>(element, true);

        public static IEnumerable<T> GetCustomAttributes<T>(this MemberInfo element, bool inherit) where T : Attribute => Typed<T>(element, inherit);

        private static T[] Typed<T>(MemberInfo element, bool inherit)
        {
            var typed = new List<T>();
            foreach (var one in Find(element, typeof(T), inherit)) typed.Add((T)one);
            return typed.ToArray();
        }

        public static IEnumerable<Attribute> GetCustomAttributes(this MemberInfo element) => Typed<Attribute>(element, true);

        public static IEnumerable<Attribute> GetCustomAttributes(this MemberInfo element, bool inherit) => Typed<Attribute>(element, inherit);

        public static IEnumerable<Attribute> GetCustomAttributes(this MemberInfo element, Type attributeType) => GetCustomAttributes(element, attributeType, true);

        public static IEnumerable<Attribute> GetCustomAttributes(this MemberInfo element, Type attributeType, bool inherit)
        {
            var typed = new List<Attribute>();
            foreach (var one in Find(element, attributeType, inherit)) typed.Add((Attribute)one);
            return typed.ToArray();
        }

        public static bool IsDefined(this MemberInfo element, Type attributeType) => Find(element, attributeType, true).Length > 0;
        public static bool IsDefined(this MemberInfo element, Type attributeType, bool inherit) => Find(element, attributeType, inherit).Length > 0;

        public static Attribute GetCustomAttribute(this Assembly element, Type attributeType) => One(element.GetCustomAttributes(attributeType, true));
        public static T GetCustomAttribute<T>(this Assembly element) where T : Attribute => (T)One(element.GetCustomAttributes(typeof(T), true));
        public static IEnumerable<Attribute> GetCustomAttributes(this Assembly element) => Cast<Attribute>(element.GetCustomAttributes(typeof(Attribute), true));
        public static IEnumerable<Attribute> GetCustomAttributes(this Assembly element, Type attributeType) => Cast<Attribute>(element.GetCustomAttributes(attributeType, true));
        public static IEnumerable<T> GetCustomAttributes<T>(this Assembly element) where T : Attribute => Cast<T>(element.GetCustomAttributes(typeof(T), true));
        public static bool IsDefined(this Assembly element, Type attributeType) => element.GetCustomAttributes(attributeType, true).Length > 0;

        public static Attribute GetCustomAttribute(this Module element, Type attributeType) => One(element.GetCustomAttributes(attributeType, true));
        public static T GetCustomAttribute<T>(this Module element) where T : Attribute => (T)One(element.GetCustomAttributes(typeof(T), true));
        public static IEnumerable<Attribute> GetCustomAttributes(this Module element) => Cast<Attribute>(element.GetCustomAttributes(typeof(Attribute), true));
        public static IEnumerable<Attribute> GetCustomAttributes(this Module element, Type attributeType) => Cast<Attribute>(element.GetCustomAttributes(attributeType, true));
        public static IEnumerable<T> GetCustomAttributes<T>(this Module element) where T : Attribute => Cast<T>(element.GetCustomAttributes(typeof(T), true));
        public static bool IsDefined(this Module element, Type attributeType) => element.GetCustomAttributes(attributeType, true).Length > 0;

        public static Attribute GetCustomAttribute(this ParameterInfo element, Type attributeType) => One(element.GetCustomAttributes(attributeType, true));
        public static T GetCustomAttribute<T>(this ParameterInfo element) where T : Attribute => (T)One(element.GetCustomAttributes(typeof(T), true));
        public static IEnumerable<Attribute> GetCustomAttributes(this ParameterInfo element) => Cast<Attribute>(element.GetCustomAttributes(typeof(Attribute), true));
        public static IEnumerable<Attribute> GetCustomAttributes(this ParameterInfo element, Type attributeType) => Cast<Attribute>(element.GetCustomAttributes(attributeType, true));
        public static IEnumerable<T> GetCustomAttributes<T>(this ParameterInfo element) where T : Attribute => Cast<T>(element.GetCustomAttributes(typeof(T), true));
        public static bool IsDefined(this ParameterInfo element, Type attributeType) => element.GetCustomAttributes(attributeType, true).Length > 0;

        public static Attribute GetCustomAttribute(this ParameterInfo element, Type attributeType, bool inherit) => GetCustomAttribute(element, attributeType);
        public static T GetCustomAttribute<T>(this ParameterInfo element, bool inherit) where T : Attribute => GetCustomAttribute<T>(element);
        public static IEnumerable<Attribute> GetCustomAttributes(this ParameterInfo element, bool inherit) => GetCustomAttributes(element);
        public static IEnumerable<Attribute> GetCustomAttributes(this ParameterInfo element, Type attributeType, bool inherit) => GetCustomAttributes(element, attributeType);
        public static IEnumerable<T> GetCustomAttributes<T>(this ParameterInfo element, bool inherit) where T : Attribute => GetCustomAttributes<T>(element);
        public static bool IsDefined(this ParameterInfo element, Type attributeType, bool inherit) => IsDefined(element, attributeType);

        private static T[] Cast<T>(object[] found) where T : Attribute
        {
            var typed = new T[found.Length];
            for (int i = 0; i < found.Length; i++) typed[i] = (T)found[i];
            return typed;
        }
    }

    public sealed class AmbiguousMatchException : SystemException
    {
        public AmbiguousMatchException() : base("Ambiguous match found.")
        {
        }

        public AmbiguousMatchException(string message, Exception inner) : base(message, inner)
        {
        }

        public AmbiguousMatchException(string message) : base(message)
        {
        }
    }
}

namespace System.Runtime.CompilerServices
{
    // What the compiler marks a `required` member with, for code that asks.
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
    public sealed class RequiredMemberAttribute : Attribute
    {
    }

    // What a program may ask of the runtime it is on. Reflection.Emit makes
    // methods and types that run, as IL: interpreted first, and compiled later
    // if the runtime has a compiler, which is what "supported" and not
    // "compiled" says on .NET's own interpreter.
    public static class RuntimeFeature
    {
        public const string PortablePdb = nameof(PortablePdb);
        public const string DefaultImplementationsOfInterfaces = nameof(DefaultImplementationsOfInterfaces);

        public static bool IsDynamicCodeSupported => true;
        public static bool IsDynamicCodeCompiled => false;

        // .NET 11. False on a board, whose build has no threads.
        public static extern bool IsMultithreadingSupported
        {
            [MethodImpl(MethodImplOptions.InternalCall)]
            get;
        }
    }

    // C# 15 unions (.NET 11). `public union Pet(Cat, Dog);` compiles to a
    // struct marked [Union] that implements IUnion, with one constructor per
    // case and a `Value` the patterns test; nothing else is needed from the
    // runtime, but these must exist under their real names for a program that
    // asks — `x is IUnion u` or a reflection walk over its attributes.
    public interface IUnion
    {
        object Value { get; }
    }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
    public sealed class UnionAttribute : Attribute
    {
    }

    // C# 15 `closed` classes: the compiler records the permitted subclasses.
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class IsClosedTypeAttribute : Attribute
    {
        public Type[] DerivedTypes { get; set; }
    }

    // What a switch expression throws when no arm matches — including a
    // union whose Value is null (`default(Pet)`).
    public sealed class SwitchExpressionException : InvalidOperationException
    {
        private const string Base = "Non-exhaustive switch expression failed to match its input.";

        public SwitchExpressionException() : base(Base) { }
        public SwitchExpressionException(Exception innerException) : base(Base, innerException) { }
        public SwitchExpressionException(object unmatchedValue) : base(Describe(unmatchedValue)) { UnmatchedValue = unmatchedValue; }
        public SwitchExpressionException(string message) : base(message) { }
        public SwitchExpressionException(string message, Exception innerException) : base(message, innerException) { }

        public object UnmatchedValue { get; }

        private static string Describe(object value) =>
            value == null ? Base : Base + Environment.NewLine + "Unmatched value was " + value + ".";
    }
}

namespace System.Threading
{
    public static class Timeout
    {
        public const int Infinite = -1;
        public static readonly TimeSpan InfiniteTimeSpan = new TimeSpan(0, 0, 0, 0, -1);
    }
}

namespace System
{
    /// <summary>An interpolated string before it is written, so that its reader can choose the culture.</summary>
    public abstract class FormattableString : IFormattable
    {
        public abstract string Format { get; }
        public abstract int ArgumentCount { get; }
        public abstract object[] GetArguments();
        public abstract object GetArgument(int index);
        public abstract string ToString(IFormatProvider formatProvider);
        public override string ToString() => ToString(CultureInfo.CurrentCulture);
        string IFormattable.ToString(string ignored, IFormatProvider formatProvider) => ToString(formatProvider);

        public static string Invariant(FormattableString formattable)
        {
            if (formattable is null) throw new ArgumentNullException(nameof(formattable));
            return formattable.ToString(CultureInfo.InvariantCulture);
        }

        public static string CurrentCulture(FormattableString formattable)
        {
            if (formattable is null) throw new ArgumentNullException(nameof(formattable));
            return formattable.ToString(CultureInfo.CurrentCulture);
        }
    }
}

namespace System.Runtime.CompilerServices
{
    public static class FormattableStringFactory
    {
        public static FormattableString Create(string format, params object[] arguments)
        {
            if (format is null) throw new ArgumentNullException(nameof(format));
            if (arguments is null) throw new ArgumentNullException(nameof(arguments));
            return new Composite(format, arguments);
        }

        private sealed class Composite : FormattableString
        {
            private readonly object[] _arguments;

            internal Composite(string format, object[] arguments)
            {
                Format = format;
                _arguments = arguments;
            }

            public override string Format { get; }
            public override int ArgumentCount => _arguments.Length;
            public override object[] GetArguments() => _arguments;
            public override object GetArgument(int index) => _arguments[index];
            public override string ToString(IFormatProvider formatProvider) => string.Format(formatProvider, Format, _arguments);
        }
    }
}

namespace System.Numerics
{
    // .NET 11: how IBinaryInteger<T>.Divide, Remainder and DivRem round.
    // RustBCL computes those natively; this is the enum a program names, so
    // that `rounding.ToString()` and `Enum.GetValues` answer as on .NET.
    public enum DivisionRounding
    {
        Truncate = 0,
        Floor = 1,
        Ceiling = 2,
        AwayFromZero = 3,
        Euclidean = 4,
    }
}
