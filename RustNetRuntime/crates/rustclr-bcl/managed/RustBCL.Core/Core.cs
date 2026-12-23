// System.DateOnly, System.TimeOnly, System.Version and the typed half of
// custom attributes, in C# over what RustBCL has natively.

using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace System
{
    public readonly struct DateOnly : IComparable, IComparable<DateOnly>, IEquatable<DateOnly>, IFormattable
    {
        private readonly int _day;

        private DateOnly(int day) => _day = day;

        public DateOnly(int year, int month, int day) => _day = (int)(new DateTime(year, month, day).Ticks / TimeSpan.TicksPerDay);

        public static DateOnly MinValue => new DateOnly(0);
        public static DateOnly MaxValue => new DateOnly(3652058);

        public static DateOnly FromDayNumber(int dayNumber)
        {
            if (dayNumber < 0 || dayNumber > 3652058) throw new ArgumentOutOfRangeException(nameof(dayNumber));
            return new DateOnly(dayNumber);
        }

        public static DateOnly FromDateTime(DateTime dateTime) => new DateOnly((int)(dateTime.Ticks / TimeSpan.TicksPerDay));

        private DateTime Start => new DateTime(_day * TimeSpan.TicksPerDay);

        public int Year => Start.Year;
        public int Month => Start.Month;
        public int Day => Start.Day;
        public DayOfWeek DayOfWeek => (DayOfWeek)((_day + 1) % 7);
        public int DayOfYear => Start.DayOfYear;
        public int DayNumber => _day;

        public DateOnly AddDays(int value) => FromDayNumber(_day + value);
        public DateOnly AddMonths(int value) => FromDateTime(Start.AddMonths(value));
        public DateOnly AddYears(int value) => FromDateTime(Start.AddYears(value));

        public DateTime ToDateTime(TimeOnly time) => new DateTime(_day * TimeSpan.TicksPerDay + time.Ticks);
        public DateTime ToDateTime(TimeOnly time, DateTimeKind kind) => new DateTime(_day * TimeSpan.TicksPerDay + time.Ticks, kind);

        public void Deconstruct(out int year, out int month, out int day)
        {
            year = Year;
            month = Month;
            day = Day;
        }

        public int CompareTo(DateOnly value) => _day.CompareTo(value._day);

        public int CompareTo(object value) => value switch
        {
            null => 1,
            DateOnly other => CompareTo(other),
            _ => throw new ArgumentException("Object must be of type DateOnly."),
        };

        public bool Equals(DateOnly value) => _day == value._day;
        public override bool Equals(object value) => value is DateOnly other && _day == other._day;
        public override int GetHashCode() => _day;

        public static bool operator ==(DateOnly left, DateOnly right) => left._day == right._day;
        public static bool operator !=(DateOnly left, DateOnly right) => left._day != right._day;
        public static bool operator <(DateOnly left, DateOnly right) => left._day < right._day;
        public static bool operator <=(DateOnly left, DateOnly right) => left._day <= right._day;
        public static bool operator >(DateOnly left, DateOnly right) => left._day > right._day;
        public static bool operator >=(DateOnly left, DateOnly right) => left._day >= right._day;

        public override string ToString() => ToString("d", null);
        public string ToString(string format) => ToString(format, null);
        public string ToString(IFormatProvider provider) => ToString("d", provider);
        public string ToLongDateString() => ToString("D", null);
        public string ToShortDateString() => ToString("d", null);

        public string ToString(string format, IFormatProvider provider)
        {
            if (string.IsNullOrEmpty(format)) format = "d";
            if (format == "o" || format == "O") return Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (format.Length == 1 && "dDmMrRyY".IndexOf(format[0]) < 0) throw new FormatException("Input string was not in a correct format.");
            return Start.ToString(format, provider);
        }

        public static bool TryParse(string s, out DateOnly result) => TryParse(s, null, DateTimeStyles.None, out result);
        public static bool TryParse(string s, IFormatProvider provider, out DateOnly result) => TryParse(s, provider, DateTimeStyles.None, out result);

        public static bool TryParse(string s, IFormatProvider provider, DateTimeStyles style, out DateOnly result)
        {
            result = default;
            // A date has no time; "2026-01-02T03:00" is not one.
            if (string.IsNullOrWhiteSpace(s) || s.IndexOf(':') >= 0) return false;
            if (!DateTime.TryParse(s, provider, DateTimeStyles.None, out var parsed)) return false;
            result = FromDateTime(parsed);
            return true;
        }

        public static bool TryParse(ReadOnlySpan<char> s, out DateOnly result) => TryParse(s.ToString(), out result);

        public static DateOnly Parse(string s) => Parse(s, null);

        public static DateOnly Parse(string s, IFormatProvider provider, DateTimeStyles style = DateTimeStyles.None)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            return TryParse(s, provider, style, out var result) ? result : throw new FormatException($"String '{s}' was not recognized as a valid DateOnly.");
        }

        public static DateOnly Parse(string s, IFormatProvider provider) => Parse(s, provider, DateTimeStyles.None);

        public static bool TryParseExact(string s, string format, out DateOnly result) => TryParseExact(s, format, null, DateTimeStyles.None, out result);

        public static bool TryParseExact(string s, string format, IFormatProvider provider, DateTimeStyles style, out DateOnly result)
        {
            var ok = DateTime.TryParseExact(s, format is "o" or "O" ? "yyyy-MM-dd" : format, provider, DateTimeStyles.None, out var parsed);
            result = ok ? FromDateTime(parsed) : default;
            return ok;
        }

        public static bool TryParseExact(string s, string[] formats, IFormatProvider provider, DateTimeStyles style, out DateOnly result)
        {
            foreach (string format in formats) if (TryParseExact(s, format, provider, style, out result)) return true;
            result = default;
            return false;
        }
        public static DateOnly ParseExact(string s, string[] formats) => ParseExact(s, formats, null, DateTimeStyles.None);
        public static DateOnly ParseExact(string s, string[] formats, IFormatProvider provider, DateTimeStyles style = DateTimeStyles.None) =>
            TryParseExact(s, formats, provider, style, out var result) ? result : throw new FormatException($"String '{s}' was not recognized as a valid DateOnly.");
        public static DateOnly ParseExact(string s, string format) => ParseExact(s, format, null, DateTimeStyles.None);

        public static DateOnly ParseExact(string s, string format, IFormatProvider provider, DateTimeStyles style = DateTimeStyles.None) =>
            TryParseExact(s, format, provider, style, out var result) ? result : throw new FormatException($"String '{s}' was not recognized as a valid DateOnly.");
    }

    public readonly struct TimeOnly : IComparable, IComparable<TimeOnly>, IEquatable<TimeOnly>, IFormattable
    {
        private readonly long _ticks;

        public TimeOnly(long ticks)
        {
            if (ticks < 0 || ticks >= TimeSpan.TicksPerDay) throw new ArgumentOutOfRangeException(nameof(ticks), "Ticks must be between 0 and and TimeOnly.MaxValue.Ticks.");
            _ticks = ticks;
        }

        public TimeOnly(int hour, int minute) : this(hour, minute, 0, 0)
        {
        }

        public TimeOnly(int hour, int minute, int second) : this(hour, minute, second, 0)
        {
        }

        public TimeOnly(int hour, int minute, int second, int millisecond)
        {
            if (hour is < 0 or > 23 || minute is < 0 or > 59 || second is < 0 or > 59 || millisecond is < 0 or > 999)
                throw new ArgumentOutOfRangeException(null, "Hour, Minute, and Second parameters describe an un-representable DateTime.");
            _ticks = ((hour * 60L + minute) * 60 + second) * TimeSpan.TicksPerSecond + millisecond * TimeSpan.TicksPerMillisecond;
        }

        public static TimeOnly MinValue => new TimeOnly(0);
        public static TimeOnly MaxValue => new TimeOnly(TimeSpan.TicksPerDay - 1);

        public static TimeOnly FromTimeSpan(TimeSpan timeSpan) => new TimeOnly(timeSpan.Ticks);
        public static TimeOnly FromDateTime(DateTime dateTime) => new TimeOnly(dateTime.Ticks % TimeSpan.TicksPerDay);
        public TimeSpan ToTimeSpan() => new TimeSpan(_ticks);

        public int Hour => (int)(_ticks / TimeSpan.TicksPerHour);
        public int Minute => (int)(_ticks / TimeSpan.TicksPerMinute % 60);
        public int Second => (int)(_ticks / TimeSpan.TicksPerSecond % 60);
        public int Millisecond => (int)(_ticks / TimeSpan.TicksPerMillisecond % 1000);
        public long Ticks => _ticks;

        // A clock goes round.
        public TimeOnly Add(TimeSpan value)
        {
            var ticks = (_ticks + value.Ticks % TimeSpan.TicksPerDay) % TimeSpan.TicksPerDay;
            return new TimeOnly(ticks < 0 ? ticks + TimeSpan.TicksPerDay : ticks);
        }

        public TimeOnly Add(TimeSpan value, out int wrappedDays)
        {
            var total = _ticks + value.Ticks;
            wrappedDays = (int)(total / TimeSpan.TicksPerDay);
            if (total % TimeSpan.TicksPerDay < 0) wrappedDays--;
            return Add(value);
        }

        public TimeOnly AddHours(double value) => Add(TimeSpan.FromHours(value));
        public TimeOnly AddMinutes(double value) => Add(TimeSpan.FromMinutes(value));

        public bool IsBetween(TimeOnly start, TimeOnly end) =>
            start._ticks <= end._ticks ? _ticks >= start._ticks && _ticks < end._ticks : _ticks >= start._ticks || _ticks < end._ticks;

        public int CompareTo(TimeOnly value) => _ticks.CompareTo(value._ticks);

        public int CompareTo(object value) => value switch
        {
            null => 1,
            TimeOnly other => CompareTo(other),
            _ => throw new ArgumentException("Object must be of type TimeOnly."),
        };

        public bool Equals(TimeOnly value) => _ticks == value._ticks;
        public override bool Equals(object value) => value is TimeOnly other && _ticks == other._ticks;
        public override int GetHashCode() => _ticks.GetHashCode();

        public static bool operator ==(TimeOnly left, TimeOnly right) => left._ticks == right._ticks;
        public static bool operator !=(TimeOnly left, TimeOnly right) => left._ticks != right._ticks;
        public static bool operator <(TimeOnly left, TimeOnly right) => left._ticks < right._ticks;
        public static bool operator <=(TimeOnly left, TimeOnly right) => left._ticks <= right._ticks;
        public static bool operator >(TimeOnly left, TimeOnly right) => left._ticks > right._ticks;
        public static bool operator >=(TimeOnly left, TimeOnly right) => left._ticks >= right._ticks;

        public static TimeSpan operator -(TimeOnly t1, TimeOnly t2)
        {
            var ticks = t1._ticks - t2._ticks;
            return new TimeSpan(ticks < 0 ? ticks + TimeSpan.TicksPerDay : ticks);
        }

        public override string ToString() => ToString("t", null);
        public string ToString(string format) => ToString(format, null);
        public string ToString(IFormatProvider provider) => ToString("t", provider);
        public string ToLongTimeString() => ToString("T", null);
        public string ToShortTimeString() => ToString("t", null);

        public string ToString(string format, IFormatProvider provider)
        {
            if (string.IsNullOrEmpty(format)) format = "t";
            if (format == "o" || format == "O") format = "HH:mm:ss.fffffff";
            if (format == "r" || format == "R") format = "HH:mm:ss";
            if (format.Length == 1 && format != "t" && format != "T") throw new FormatException("Input string was not in a correct format.");
            return new DateTime(_ticks).ToString(format, provider);
        }

        public static bool TryParse(string s, out TimeOnly result) => TryParse(s, null, DateTimeStyles.None, out result);
        public static bool TryParse(string s, IFormatProvider provider, out TimeOnly result) => TryParse(s, provider, DateTimeStyles.None, out result);

        public static bool TryParse(string s, IFormatProvider provider, DateTimeStyles style, out TimeOnly result)
        {
            result = default;
            if (string.IsNullOrWhiteSpace(s) || s.IndexOf(':') < 0) return false;
            if (!DateTime.TryParse("2000-01-01 " + s.Trim(), provider, DateTimeStyles.None, out var parsed)) return false;
            result = FromDateTime(parsed);
            return true;
        }

        public static TimeOnly Parse(string s) => Parse(s, null, DateTimeStyles.None);
        public static TimeOnly Parse(string s, IFormatProvider provider) => Parse(s, provider, DateTimeStyles.None);

        public static TimeOnly Parse(string s, IFormatProvider provider, DateTimeStyles style)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            return TryParse(s, provider, style, out var result) ? result : throw new FormatException($"String '{s}' was not recognized as a valid TimeOnly.");
        }

        public static bool TryParseExact(string s, string format, out TimeOnly result) => TryParseExact(s, format, null, DateTimeStyles.None, out result);

        public static bool TryParseExact(string s, string format, IFormatProvider provider, DateTimeStyles style, out TimeOnly result)
        {
            var ok = DateTime.TryParseExact(s, format, provider, DateTimeStyles.None, out var parsed);
            result = ok ? FromDateTime(parsed) : default;
            return ok;
        }

        public static bool TryParseExact(string s, string[] formats, IFormatProvider provider, DateTimeStyles style, out TimeOnly result)
        {
            foreach (string format in formats) if (TryParseExact(s, format, provider, style, out result)) return true;
            result = default;
            return false;
        }
        public static TimeOnly ParseExact(string s, string[] formats) => ParseExact(s, formats, null, DateTimeStyles.None);
        public static TimeOnly ParseExact(string s, string[] formats, IFormatProvider provider, DateTimeStyles style = DateTimeStyles.None) =>
            TryParseExact(s, formats, provider, style, out var result) ? result : throw new FormatException($"String '{s}' was not recognized as a valid TimeOnly.");
        public static TimeOnly ParseExact(string s, string format, IFormatProvider provider, DateTimeStyles style = DateTimeStyles.None) =>
            TryParseExact(s, format, provider, style, out var result) ? result : throw new FormatException($"String '{s}' was not recognized as a valid TimeOnly.");
        public static TimeOnly ParseExact(string s, string format) =>
            TryParseExact(s, format, out var result) ? result : throw new FormatException($"String '{s}' was not recognized as a valid TimeOnly.");
    }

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
            // A class inherits its base's attributes where it has none of the kind.
            if (inherit && found.Length == 0 && element is Type t && t.BaseType is { } parent && parent != typeof(object)) return Find(parent, type, true);
            return found;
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

        public static IEnumerable<Attribute> GetCustomAttributes(this MemberInfo element, Type attributeType)
        {
            var typed = new List<Attribute>();
            foreach (var one in Find(element, attributeType, true)) typed.Add((Attribute)one);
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

    /// <summary>AssemblyName.Version of a loaded assembly.</summary>
    public static class AssemblyVersions
    {
        public static Version Of(string text) => Version.TryParse(text, out var v) ? v : null;
    }

    public sealed class AmbiguousMatchException : SystemException
    {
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

    // What a program may ask of the runtime it is on. RustCLR interprets and
    // compiles ahead of a call; it never emits code at run time.
    public static class RuntimeFeature
    {
        public const string PortablePdb = nameof(PortablePdb);
        public const string DefaultImplementationsOfInterfaces = nameof(DefaultImplementationsOfInterfaces);

        public static bool IsDynamicCodeSupported => false;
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
