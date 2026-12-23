using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace System
{
    /// <summary>A database's null.</summary>
    public sealed class DBNull : IConvertible
    {
        DBNull() { }
        public static readonly DBNull Value = new DBNull();
        public override string ToString() => string.Empty;
        public string ToString(IFormatProvider provider) => string.Empty;
        public TypeCode GetTypeCode() => TypeCode.DBNull;
        static Exception No() => new InvalidCastException("Object cannot be cast from DBNull to other types.");
        bool IConvertible.ToBoolean(IFormatProvider provider) => throw No();
        char IConvertible.ToChar(IFormatProvider provider) => throw No();
        sbyte IConvertible.ToSByte(IFormatProvider provider) => throw No();
        byte IConvertible.ToByte(IFormatProvider provider) => throw No();
        short IConvertible.ToInt16(IFormatProvider provider) => throw No();
        ushort IConvertible.ToUInt16(IFormatProvider provider) => throw No();
        int IConvertible.ToInt32(IFormatProvider provider) => throw No();
        uint IConvertible.ToUInt32(IFormatProvider provider) => throw No();
        long IConvertible.ToInt64(IFormatProvider provider) => throw No();
        ulong IConvertible.ToUInt64(IFormatProvider provider) => throw No();
        float IConvertible.ToSingle(IFormatProvider provider) => throw No();
        double IConvertible.ToDouble(IFormatProvider provider) => throw No();
        decimal IConvertible.ToDecimal(IFormatProvider provider) => throw No();
        DateTime IConvertible.ToDateTime(IFormatProvider provider) => throw No();
        object IConvertible.ToType(Type type, IFormatProvider provider) => throw No();
    }

    /// <summary>System.Convert from an object whose type is only known now, and
    /// ChangeType. RustBCL's native Convert forwards here.</summary>
    public static class ConvertObjects
    {
        public static TypeCode Code(Type type)
        {
            if (type == null) return TypeCode.Empty;
            if (type.IsEnum) type = Enum.GetUnderlyingType(type);
            if (type == typeof(bool)) return TypeCode.Boolean;
            if (type == typeof(char)) return TypeCode.Char;
            if (type == typeof(sbyte)) return TypeCode.SByte;
            if (type == typeof(byte)) return TypeCode.Byte;
            if (type == typeof(short)) return TypeCode.Int16;
            if (type == typeof(ushort)) return TypeCode.UInt16;
            if (type == typeof(int)) return TypeCode.Int32;
            if (type == typeof(uint)) return TypeCode.UInt32;
            if (type == typeof(long)) return TypeCode.Int64;
            if (type == typeof(ulong)) return TypeCode.UInt64;
            if (type == typeof(float)) return TypeCode.Single;
            if (type == typeof(double)) return TypeCode.Double;
            if (type == typeof(decimal)) return TypeCode.Decimal;
            if (type == typeof(DateTime)) return TypeCode.DateTime;
            if (type == typeof(string)) return TypeCode.String;
            if (type.FullName == "System.DBNull") return TypeCode.DBNull;
            return TypeCode.Object;
        }

        static string[] s_names = { null, "Object", "DBNull", "Boolean", "Char", "SByte", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64", "Single", "Double", "Decimal", "DateTime", null, "String" };

        static Exception NoCast(object value, TypeCode to) => new InvalidCastException(value is IConvertible || Code(value.GetType()) > TypeCode.DBNull
            ? "Invalid cast from '" + value.GetType().Name + "' to '" + s_names[(int)to] + "'." : "Unable to cast object of type '" + value.GetType().FullName + "' to type 'System.IConvertible'.");

        static Exception Over(string what) => new OverflowException("Value was either too large or too small for " + what + ".");

        /// <summary>An integer from anything Convert takes, inside a range.</summary>
        static long Whole(object value, IFormatProvider provider, long low, long high, string what, TypeCode to)
        {
            long n;
            switch (value)
            {
                case null: return 0;
                case int i: n = i; break;
                case long l: n = l; break;
                case bool b: return b ? 1 : 0;
                case char c: n = c; break;
                case sbyte sb: n = sb; break;
                case byte by: n = by; break;
                case short sh: n = sh; break;
                case ushort us: n = us; break;
                case uint ui: n = ui; break;
                case ulong ul: if (ul > long.MaxValue) throw Over(what); n = (long)ul; break;
                case float f: n = Rounded(f, what); break;
                case double d: n = Rounded(d, what); break;
                case decimal m: m = Math.Round(m, MidpointRounding.ToEven); if (m < long.MinValue || m > long.MaxValue) throw Over(what); n = (long)m; break;
                case string s: n = long.Parse(s, NumberStyles.Integer, provider); break;
                default:
                    if (value is Enum e) { if (!long.TryParse(e.ToString("D"), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) throw Over(what); break; }
                    throw NoCast(value, to);
            }
            return n >= low && n <= high ? n : throw Over(what);
        }

        static long Rounded(double d, string what)
        {
            d = Math.Round(d, MidpointRounding.ToEven);
            return d >= -9223372036854775808.0 && d < 9223372036854775808.0 ? (long)d : throw Over(what);
        }

        public static sbyte ToSByte(object value, IFormatProvider p) => (sbyte)Whole(value, p, sbyte.MinValue, sbyte.MaxValue, "a signed byte", TypeCode.SByte);
        public static byte ToByte(object value, IFormatProvider p) => (byte)Whole(value, p, 0, byte.MaxValue, "an unsigned byte", TypeCode.Byte);
        public static short ToInt16(object value, IFormatProvider p) => (short)Whole(value, p, short.MinValue, short.MaxValue, "an Int16", TypeCode.Int16);
        public static ushort ToUInt16(object value, IFormatProvider p) => (ushort)Whole(value, p, 0, ushort.MaxValue, "a UInt16", TypeCode.UInt16);
        public static int ToInt32(object value, IFormatProvider p) => (int)Whole(value, p, int.MinValue, int.MaxValue, "an Int32", TypeCode.Int32);
        public static uint ToUInt32(object value, IFormatProvider p) => (uint)Whole(value, p, 0, uint.MaxValue, "a UInt32", TypeCode.UInt32);
        public static long ToInt64(object value, IFormatProvider p) => Whole(value, p, long.MinValue, long.MaxValue, "an Int64", TypeCode.Int64);

        public static ulong ToUInt64(object value, IFormatProvider p)
        {
            switch (value)
            {
                case ulong u: return u;
                case string s: return ulong.Parse(s, NumberStyles.Integer, p);
                case double d when d >= 9223372036854775808.0: d = Math.Round(d, MidpointRounding.ToEven); return d < 18446744073709551616.0 ? (ulong)d : throw Over("a UInt64");
                case Enum e when ulong.TryParse(e.ToString("D"), NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong named): return named;
                case decimal m when m > long.MaxValue: m = Math.Round(m, MidpointRounding.ToEven); return m <= ulong.MaxValue ? (ulong)m : throw Over("a UInt64");
                default: return (ulong)Whole(value, p, 0, long.MaxValue, "a UInt64", TypeCode.UInt64);
            }
        }

        public static char ToChar(object value, IFormatProvider p)
        {
            switch (value)
            {
                case null: return '\0';
                case char c: return c;
                case string s: return s.Length == 1 ? s[0] : throw new FormatException("String must be exactly one character long.");
                case bool: case float: case double: case decimal: case DateTime: throw NoCast(value, TypeCode.Char);
                default: return (char)Whole(value, p, 0, char.MaxValue, "a character", TypeCode.Char);
            }
        }

        public static double ToDouble(object value, IFormatProvider p) => value switch
        {
            null => 0,
            double d => d,
            float f => f,
            decimal m => (double)m,
            ulong u => u,
            string s => double.Parse(s, NumberStyles.Float | NumberStyles.AllowThousands, p),
            char => throw NoCast(value, TypeCode.Double),
            _ => Whole(value, p, long.MinValue, long.MaxValue, "a Double", TypeCode.Double),
        };

        public static float ToSingle(object value, IFormatProvider p) => value is float f ? f : value is string s ? float.Parse(s, NumberStyles.Float | NumberStyles.AllowThousands, p) : (float)ToDouble(value, p);

        public static decimal ToDecimal(object value, IFormatProvider p) => value switch
        {
            null => 0m,
            decimal m => m,
            double d => (decimal)d,
            float f => (decimal)f,
            ulong u => u,
            string s => decimal.Parse(s, NumberStyles.Number, p),
            char => throw NoCast(value, TypeCode.Decimal),
            _ => Whole(value, p, long.MinValue, long.MaxValue, "a Decimal", TypeCode.Decimal),
        };

        public static bool ToBoolean(object value, IFormatProvider p) => value switch
        {
            null => false,
            bool b => b,
            string s => bool.Parse(s),
            double d => d != 0,
            float f => f != 0,
            decimal m => m != 0,
            ulong u => u != 0,
            char or DateTime => throw NoCast(value, TypeCode.Boolean),
            _ => Whole(value, p, long.MinValue, long.MaxValue, "", TypeCode.Boolean) != 0,
        };

        public static DateTime ToDateTime(object value, IFormatProvider p) => value switch
        {
            null => default,
            DateTime d => d,
            string s => DateTime.Parse(s, p),
            _ => throw NoCast(value, TypeCode.DateTime),
        };

        public static object ChangeType(object value, TypeCode code, IFormatProvider p)
        {
            if (value == null && (code == TypeCode.Empty || code == TypeCode.String || code == TypeCode.Object)) return null;
            if (value is IConvertible own && Code(value.GetType()) == TypeCode.Object && code != TypeCode.Object) return Ask(own, code, p);
            switch (code)
            {
                case TypeCode.Boolean: return ToBoolean(value, p);
                case TypeCode.Char: return ToChar(value, p);
                case TypeCode.SByte: return ToSByte(value, p);
                case TypeCode.Byte: return ToByte(value, p);
                case TypeCode.Int16: return ToInt16(value, p);
                case TypeCode.UInt16: return ToUInt16(value, p);
                case TypeCode.Int32: return ToInt32(value, p);
                case TypeCode.UInt32: return ToUInt32(value, p);
                case TypeCode.Int64: return ToInt64(value, p);
                case TypeCode.UInt64: return ToUInt64(value, p);
                case TypeCode.Single: return ToSingle(value, p);
                case TypeCode.Double: return ToDouble(value, p);
                case TypeCode.Decimal: return ToDecimal(value, p);
                case TypeCode.DateTime: return ToDateTime(value, p);
                case TypeCode.String: return Convert.ToString(value, p);
                case TypeCode.Object: return value;
                case TypeCode.DBNull: throw new InvalidCastException("Object cannot be cast to DBNull.");
                default: throw new InvalidCastException("Object cannot be cast to Empty.");
            }
        }

        static object Ask(IConvertible own, TypeCode code, IFormatProvider p) => code switch
        {
            TypeCode.Boolean => own.ToBoolean(p),
            TypeCode.Char => own.ToChar(p),
            TypeCode.SByte => own.ToSByte(p),
            TypeCode.Byte => own.ToByte(p),
            TypeCode.Int16 => own.ToInt16(p),
            TypeCode.UInt16 => own.ToUInt16(p),
            TypeCode.Int32 => own.ToInt32(p),
            TypeCode.UInt32 => own.ToUInt32(p),
            TypeCode.Int64 => own.ToInt64(p),
            TypeCode.UInt64 => own.ToUInt64(p),
            TypeCode.Single => own.ToSingle(p),
            TypeCode.Double => own.ToDouble(p),
            TypeCode.Decimal => own.ToDecimal(p),
            TypeCode.DateTime => own.ToDateTime(p),
            _ => own.ToString(p),
        };

        /// <summary>Convert.ChangeType(object, Type, IFormatProvider).</summary>
        public static object ToType(object value, Type type, IFormatProvider p)
        {
            if (type == null) throw new ArgumentNullException("conversionType");
            if (value == null) return type.IsValueType ? throw new InvalidCastException("Null object cannot be converted to a value type.") : null;
            Type from = value.GetType();
            if (from == type) return value;
            TypeCode code = Code(type);
            if (type.IsEnum || code == TypeCode.Object || code == TypeCode.DBNull)
            {
                if (type == typeof(object)) return value;
                if (Code(from) == TypeCode.Object && value is IConvertible own) return own.ToType(type, p);
                throw new InvalidCastException(Code(from) == TypeCode.Object ? "Object must implement IConvertible." : "Invalid cast from '" + from.FullName + "' to '" + type.FullName + "'.");
            }
            if (Code(from) == TypeCode.Object && value is not IConvertible) throw new InvalidCastException("Object must implement IConvertible.");
            return ChangeType(value, code, p);
        }

        public static bool IsDBNull(object value) => value is DBNull;

        /// <summary>string.Format and AppendFormat with a provider that is, or
        /// has, an ICustomFormatter; null when it has none.</summary>
        public static string Custom(IFormatProvider provider, string format, object[] args)
        {
            if (provider.GetFormat(typeof(ICustomFormatter)) is not ICustomFormatter custom) return null;
            var sb = new StringBuilder();
            for (int i = 0; i < format.Length; i++)
            {
                char c = format[i];
                if ((c == '{' || c == '}') && i + 1 < format.Length && format[i + 1] == c) { sb.Append(c); i++; continue; }
                if (c != '{') { sb.Append(c); continue; }
                int end = format.IndexOf('}', i);
                if (end < 0) throw new FormatException("Input string was not in a correct format.");
                string hole = format.Substring(i + 1, end - i - 1), spec = null;
                int colon = hole.IndexOf(':'), width = 0;
                if (colon >= 0) { spec = hole.Substring(colon + 1); hole = hole.Substring(0, colon); }
                int comma = hole.IndexOf(',');
                if (comma >= 0) { width = int.Parse(hole.Substring(comma + 1)); hole = hole.Substring(0, comma); }
                object value = args[int.Parse(hole)];
                string text = custom.Format(spec, value, provider) ?? (value is IFormattable f ? f.ToString(spec, provider) : value?.ToString()) ?? "";
                sb.Append(width < 0 ? text.PadRight(-width) : text.PadLeft(width));
                i = end;
            }
            return sb.ToString();
        }
    }

    public class TimeZoneNotFoundException : Exception
    {
        public TimeZoneNotFoundException() { }
        public TimeZoneNotFoundException(string message) : base(message) { }
        public TimeZoneNotFoundException(string message, Exception innerException) : base(message, innerException) { }
    }

    public class InvalidTimeZoneException : Exception
    {
        public InvalidTimeZoneException() { }
        public InvalidTimeZoneException(string message) : base(message) { }
        public InvalidTimeZoneException(string message, Exception innerException) : base(message, innerException) { }
    }

    /// <summary>UTC, the local zone and zones made with a fixed offset. There is
    /// no zone database, so no daylight saving: see docs/limitations.md.</summary>
    public sealed class TimeZoneInfo : IEquatable<TimeZoneInfo>
    {
        static readonly TimeZoneInfo s_utc = new TimeZoneInfo("UTC", TimeSpan.Zero, "(UTC) Coordinated Universal Time", "Coordinated Universal Time");
        static TimeZoneInfo s_local;

        TimeZoneInfo(string id, TimeSpan offset, string display, string standard) { Id = id; BaseUtcOffset = offset; DisplayName = display; StandardName = DaylightName = standard; }

        public string Id { get; }
        public string DisplayName { get; }
        public string StandardName { get; }
        public string DaylightName { get; }
        public TimeSpan BaseUtcOffset { get; }
        public bool SupportsDaylightSavingTime => false;
        public bool HasIanaId => Id == "UTC";
        public static TimeZoneInfo Utc => s_utc;
        public static TimeZoneInfo Local => s_local ??= Make();

        static TimeZoneInfo Make()
        {
            var now = DateTime.UtcNow;
            long ticks = now.ToLocalTime().Ticks - now.Ticks;
            var offset = TimeSpan.FromMinutes(Math.Round(ticks / (double)TimeSpan.TicksPerMinute));
            if (offset == TimeSpan.Zero) return new TimeZoneInfo("UTC", offset, s_utc.DisplayName, s_utc.StandardName);
            string name = "UTC" + (offset < TimeSpan.Zero ? "-" : "+") + offset.ToString("hh\\:mm");
            return new TimeZoneInfo(name, offset, "(" + name + ")", name);
        }

        public static void ClearCachedData() { s_local = null; }
        public static TimeZoneInfo CreateCustomTimeZone(string id, TimeSpan baseUtcOffset, string displayName, string standardDisplayName) => new TimeZoneInfo(id ?? throw new ArgumentNullException(nameof(id)), baseUtcOffset, displayName, standardDisplayName);

        public static bool TryFindSystemTimeZoneById(string id, out TimeZoneInfo zone)
        {
            zone = id == "UTC" || id == "Etc/UTC" ? s_utc : id == Local.Id ? Local : null;
            return zone != null;
        }
        public static TimeZoneInfo FindSystemTimeZoneById(string id) => TryFindSystemTimeZoneById(id, out var z) ? z : throw new TimeZoneNotFoundException("The time zone ID '" + id + "' was not found on the local computer.");
        public static System.Collections.ObjectModel.ReadOnlyCollection<TimeZoneInfo> GetSystemTimeZones() => new System.Collections.ObjectModel.ReadOnlyCollection<TimeZoneInfo>(Local.Id == "UTC" ? new List<TimeZoneInfo> { s_utc } : new List<TimeZoneInfo> { s_utc, Local });

        public TimeSpan GetUtcOffset(DateTime dateTime) => dateTime.Kind == DateTimeKind.Utc && this != Utc || dateTime.Kind != DateTimeKind.Utc ? BaseUtcOffset : TimeSpan.Zero;
        public TimeSpan GetUtcOffset(DateTimeOffset dateTimeOffset) => BaseUtcOffset;
        public bool IsDaylightSavingTime(DateTime dateTime) => false;
        public bool IsDaylightSavingTime(DateTimeOffset dateTimeOffset) => false;
        public bool IsAmbiguousTime(DateTime dateTime) => false;
        public bool IsInvalidTime(DateTime dateTime) => false;

        public static DateTime ConvertTimeToUtc(DateTime dateTime) => dateTime.Kind == DateTimeKind.Utc ? dateTime : ConvertTimeToUtc(dateTime, Local);
        public static DateTime ConvertTimeToUtc(DateTime dateTime, TimeZoneInfo sourceTimeZone) => dateTime.Kind == DateTimeKind.Utc ? dateTime : new DateTime(dateTime.Ticks - sourceTimeZone.BaseUtcOffset.Ticks, DateTimeKind.Utc);
        public static DateTime ConvertTimeFromUtc(DateTime dateTime, TimeZoneInfo destinationTimeZone) => new DateTime(dateTime.Ticks + destinationTimeZone.BaseUtcOffset.Ticks, destinationTimeZone.Id == "UTC" ? DateTimeKind.Utc : destinationTimeZone == s_local ? DateTimeKind.Local : DateTimeKind.Unspecified);
        public static DateTime ConvertTime(DateTime dateTime, TimeZoneInfo destinationTimeZone) => ConvertTimeFromUtc(ConvertTimeToUtc(dateTime), destinationTimeZone);
        public static DateTime ConvertTime(DateTime dateTime, TimeZoneInfo sourceTimeZone, TimeZoneInfo destinationTimeZone) => ConvertTimeFromUtc(ConvertTimeToUtc(dateTime, sourceTimeZone), destinationTimeZone);
        public static DateTimeOffset ConvertTime(DateTimeOffset dateTimeOffset, TimeZoneInfo destinationTimeZone) => dateTimeOffset.ToOffset(destinationTimeZone.BaseUtcOffset);
        public static DateTime ConvertTimeBySystemTimeZoneId(DateTime dateTime, string destinationTimeZoneId) => ConvertTime(dateTime, FindSystemTimeZoneById(destinationTimeZoneId));

        public bool HasSameRules(TimeZoneInfo other) => other.BaseUtcOffset == BaseUtcOffset;
        public bool Equals(TimeZoneInfo other) => other != null && other.Id == Id && other.BaseUtcOffset == BaseUtcOffset;
        public override bool Equals(object obj) => Equals(obj as TimeZoneInfo);
        public override int GetHashCode() => Id.GetHashCode();
        public override string ToString() => DisplayName;
    }
}
