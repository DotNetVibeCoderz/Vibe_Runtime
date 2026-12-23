using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RustBCL.Members;

static class System_TimeSpan
{
    public static TimeSpan New(int days, int hours, int minutes, int seconds, int milliseconds, int microseconds) =>
        Made(((((days * 24L + hours) * 60 + minutes) * 60 + seconds) * 1000 + milliseconds) * 1000 + microseconds);

    static TimeSpan Made(long micros) => micros > long.MaxValue / 10 || micros < long.MinValue / 10 ? throw Long() : new TimeSpan(micros * 10);
    static Exception Long(string name = null) => name == null ? new OverflowException("TimeSpan overflowed because the duration is too long.")
        : new ArgumentOutOfRangeException(name, "TimeSpan overflowed because the duration is too long.");

    public static int get_Microseconds(TimeSpan t) => (int)(t.Ticks / 10 % 1000);
    public static int get_Nanoseconds(TimeSpan t) => (int)(t.Ticks % 10 * 100);
    public static double get_TotalMicroseconds(TimeSpan t) => (double)t.Ticks / 10;
    public static double get_TotalNanoseconds(TimeSpan t) => (double)t.Ticks * 100;
    public static bool Equals(TimeSpan t1, TimeSpan t2) => t1.Ticks == t2.Ticks;
    public static int GetHashCode(TimeSpan t) => t.Ticks.GetHashCode();
    public static TimeSpan FromDays(int days, int hours, long minutes, long seconds, long milliseconds, long microseconds) => Sum(days, hours, minutes, seconds, milliseconds, microseconds);
    public static TimeSpan FromHours(int hours, long minutes, long seconds, long milliseconds, long microseconds) => Sum(0, hours, minutes, seconds, milliseconds, microseconds);
    public static TimeSpan FromMinutes(long minutes, long seconds, long milliseconds, long microseconds) => Sum(0, 0, minutes, seconds, milliseconds, microseconds);
    public static TimeSpan FromSeconds(long seconds, long milliseconds, long microseconds) => Sum(0, 0, 0, seconds, milliseconds, microseconds);
    public static TimeSpan FromMilliseconds(long milliseconds, long microseconds) => Sum(0, 0, 0, 0, milliseconds, microseconds);
    public static TimeSpan FromMicroseconds(long microseconds) => Sum(0, 0, 0, 0, 0, microseconds);
    public static TimeSpan FromMicroseconds(double value) => value != value ? throw Nan(null) : Of(value * 10, truncate: true);

    static TimeSpan Sum(long days, long hours, long minutes, long seconds, long milliseconds, long microseconds)
    {
        // The parts may pass each other's limits and still add up.
        decimal ticks = ((((days * 24m + hours) * 60 + minutes) * 60 + seconds) * 1000 + milliseconds) * 10000 + microseconds * 10m;
        return ticks < long.MinValue || ticks > long.MaxValue ? throw new ArgumentOutOfRangeException(null, "TimeSpan overflowed because the duration is too long.") : new TimeSpan((long)ticks);
    }

    static Exception Nan(string name) => new ArgumentException("TimeSpan does not accept floating point Not-a-Number values.", name);

    static TimeSpan Of(double ticks, bool truncate = false)
    {
        if (ticks > long.MaxValue || ticks < long.MinValue || ticks != ticks) throw Long();
        return ticks == long.MaxValue ? TimeSpan.MaxValue : new TimeSpan((long)ticks);
    }

    public static TimeSpan Multiply(TimeSpan t, double factor) => op_Multiply(t, factor);
    public static TimeSpan Divide(TimeSpan t, double divisor) => op_Division(t, divisor);
    public static double Divide(TimeSpan t, TimeSpan other) => op_Division(t, other);
    public static TimeSpan op_UnaryPlus(TimeSpan t) => t;
    public static TimeSpan op_Multiply(TimeSpan t, double factor) => factor != factor ? throw Nan("factor") : Of(Math.Round(t.Ticks * factor));
    public static TimeSpan op_Multiply(double factor, TimeSpan t) => op_Multiply(t, factor);
    public static TimeSpan op_Division(TimeSpan t, double divisor) => divisor != divisor ? throw Nan("divisor") : Of(Math.Round(t.Ticks / divisor));
    public static double op_Division(TimeSpan t1, TimeSpan t2) => t1.Ticks / (double)t2.Ticks;

    public static TimeSpan ParseExact(string input, string format, IFormatProvider provider) => ParseExact(input, format, provider, TimeSpanStyles.None);
    public static TimeSpan ParseExact(string input, string[] formats, IFormatProvider provider) => ParseExact(input, formats, provider, TimeSpanStyles.None);
    public static bool TryParseExact(string input, string format, IFormatProvider provider, out TimeSpan result) => TryParseExact(input, format, provider, TimeSpanStyles.None, out result);
    public static bool TryParseExact(string input, string[] formats, IFormatProvider provider, out TimeSpan result) => TryParseExact(input, formats, provider, TimeSpanStyles.None, out result);

    public static TimeSpan ParseExact(string input, string format, IFormatProvider provider, TimeSpanStyles styles)
    {
        Wrong.Null(input, "input");
        Wrong.Null(format, "format");
        return TryParseExact(input, format, provider, styles, out TimeSpan t) ? t : throw new FormatException(Known(format)
            ? "String '" + input + "' was not recognized as a valid TimeSpan." : "Input string was not in a correct format.");
    }

    public static TimeSpan ParseExact(string input, string[] formats, IFormatProvider provider, TimeSpanStyles styles)
    {
        Wrong.Null(input, "input");
        Wrong.Null(formats, "formats");
        return TryParseExact(input, formats, provider, styles, out TimeSpan t) ? t : throw new FormatException("String '" + input + "' was not recognized as a valid TimeSpan.");
    }

    public static bool TryParseExact(string input, string[] formats, IFormatProvider provider, TimeSpanStyles styles, out TimeSpan result)
    {
        result = default;
        if (input == null || formats == null) return false;
        foreach (string format in formats) if (TryParseExact(input, format, provider, styles, out result)) return true;
        return false;
    }

    static bool Known(string format) => format.Length != 1 || "cgGtT".IndexOf(format[0]) >= 0;

    public static bool TryParseExact(string input, string format, IFormatProvider provider, TimeSpanStyles styles, out TimeSpan result)
    {
        result = default;
        if (input == null || string.IsNullOrEmpty(format)) return false;
        if (format.Length == 1)
        {
            // [-][d.]hh:mm:ss[.fffffff], with the culture's points for g and G.
            if (!Known(format)) return false;
            bool general = format is "g" or "G";
            string text = input.Trim();
            if (!general && text.IndexOf(' ') >= 0) return false;
            int colons = text.Split(':').Length - 1;
            if (!general && colons != 2 && text.IndexOf(':') >= 0) return false;
            if (format == "G" && (colons != 3 || text.IndexOf('.') < 0)) return false;
            if (general && colons == 3) text = text.Substring(0, text.IndexOf(':')) + "." + text.Substring(text.IndexOf(':') + 1);
            return TimeSpan.TryParse(text, out result);
        }
        if (format[0] == '%' && format.Length == 1) return false;
        int at = 0;
        long days = 0, hours = 0, minutes = 0, seconds = 0, part = 0;
        bool d = false, h = false, m = false, s = false, f = false;
        for (int i = 0; i < format.Length;)
        {
            char c = format[i];
            int run = 1;
            while (i + run < format.Length && format[i + run] == c) run++;
            switch (c)
            {
                case 'h' when run <= 2 && !h: if (!Digits(input, ref at, run == 2 ? 2 : 1, 2, out hours)) return false; h = true; break;
                case 'm' when run <= 2 && !m: if (!Digits(input, ref at, run == 2 ? 2 : 1, 2, out minutes)) return false; m = true; break;
                case 's' when run <= 2 && !s: if (!Digits(input, ref at, run == 2 ? 2 : 1, 2, out seconds)) return false; s = true; break;
                case 'd' when run <= 8 && !d: if (!Digits(input, ref at, run == 1 ? 1 : run, run == 1 ? 8 : run, out days)) return false; d = true; break;
                case 'f' or 'F' when run <= 7 && !f:
                    int from = at;
                    if (!Digits(input, ref at, c == 'f' ? run : 0, run, out part)) return false;
                    for (int n = at - from; n < 7; n++) part *= 10;
                    f = true;
                    break;
                case '\'' or '"':
                    int end = format.IndexOf(c, i + 1);
                    if (end < 0) return false;
                    string literal = format.Substring(i + 1, end - i - 1);
                    if (string.CompareOrdinal(input, at, literal, 0, literal.Length) != 0) return false;
                    at += literal.Length;
                    i = end + 1;
                    continue;
                case '%' when i + 1 < format.Length && format[i + 1] != '%': i++; continue;
                case '\\' when i + 1 < format.Length:
                    if (at >= input.Length || input[at] != format[i + 1]) return false;
                    at++;
                    i += 2;
                    continue;
                default: return false;
            }
            i += run;
        }
        if (at != input.Length || hours > 23 || minutes > 59 || seconds > 59 || days > 10675199) return false;
        decimal ticks = ((((days * 24m + hours) * 60 + minutes) * 60 + seconds) * 10000000) + part;
        if (ticks > long.MaxValue) return false;
        result = new TimeSpan((styles & TimeSpanStyles.AssumeNegative) != 0 ? -(long)ticks : (long)ticks);
        return true;
    }

    static bool Digits(string text, ref int at, int least, int most, out long value)
    {
        value = 0;
        int n = 0;
        while (n < most && at < text.Length && char.IsAsciiDigit(text[at])) { value = value * 10 + text[at++] - '0'; n++; }
        return n >= least;
    }
}

static class System_DateTime
{
    const long Day = TimeSpan.TicksPerDay, Zero = 693593 * Day, FileZero = 504911232000000000;

    public static int get_Nanosecond(DateTime d) => (int)(d.Ticks % 10) * 100;
    public static TypeCode GetTypeCode(DateTime d) => TypeCode.DateTime;
    public static bool IsDaylightSavingTime(DateTime d) => d.Kind != DateTimeKind.Utc && TimeZoneInfo.Local.IsDaylightSavingTime(d);
    public static DateTime New(int year, int month, int day, Calendar calendar) => new DateTime(year, month, day);
    public static void Deconstruct(DateTime d, out int year, out int month, out int day) => (year, month, day) = (d.Year, d.Month, d.Day);

    public static long ToBinary(DateTime d)
    {
        if (d.Kind != DateTimeKind.Local) return d.Ticks | (long)d.Kind << 62;
        long ticks = d.Ticks - TimeZoneInfo.Local.GetUtcOffset(d).Ticks;
        if (ticks < 0) ticks += 0x4000000000000000;
        return ticks | long.MinValue;
    }

    public static DateTime FromBinary(long dateData)
    {
        long ticks = dateData & 0x3FFFFFFFFFFFFFFF;
        if (dateData >= 0) return ticks > DateTime.MaxValue.Ticks ? throw Bad() : new DateTime(ticks, (DateTimeKind)((ulong)dateData >> 62));
        if (ticks > 0x4000000000000000 - Day) ticks -= 0x4000000000000000;
        DateTime utc = new DateTime(Math.Clamp(ticks, 0, DateTime.MaxValue.Ticks), DateTimeKind.Utc);
        ticks += TimeZoneInfo.Local.GetUtcOffset(utc).Ticks;
        return ticks < 0 || ticks > DateTime.MaxValue.Ticks ? throw Bad() : new DateTime(ticks, DateTimeKind.Local);
    }

    static Exception Bad() => new ArgumentException("The binary data must result in a DateTime with ticks between DateTime.MinValue.Ticks and DateTime.MaxValue.Ticks.", "dateData");

    public static DateTime FromFileTimeUtc(long fileTime) => fileTime < 0 || fileTime > DateTime.MaxValue.Ticks - FileZero ? throw new ArgumentOutOfRangeException("fileTime", "Not a valid Win32 FileTime.") : new DateTime(fileTime + FileZero, DateTimeKind.Utc);
    public static DateTime FromFileTime(long fileTime) => FromFileTimeUtc(fileTime).ToLocalTime();
    public static long ToFileTimeUtc(DateTime d) => (d.Kind == DateTimeKind.Local ? d.ToUniversalTime() : d).Ticks - FileZero is long t && t >= 0 ? t : throw new ArgumentOutOfRangeException(null, "Not a valid Win32 FileTime.");
    public static long ToFileTime(DateTime d) => ToFileTimeUtc(d.ToUniversalTime());

    public static double ToOADate(DateTime d)
    {
        long ticks = d.Ticks;
        if (ticks == 0) return 0;
        if (ticks < Day) ticks += Zero;
        if (ticks < 31241376000000000) throw new OverflowException("Not a legal OleAut date.");
        long ms = (ticks - Zero) / 10000;
        if (ms < 0 && ms % 86400000 is long rest && rest != 0) ms -= (86400000 + rest) * 2;
        return (double)ms / 86400000;
    }

    public static DateTime FromOADate(double d)
    {
        if (!(d < 2958466.0) || !(d > -657435.0)) throw new ArgumentException("Not a legal OleAut date.");
        long ms = (long)(d * 86400000 + (d >= 0 ? 0.5 : -0.5));
        if (ms < 0) ms -= ms % 86400000 * 2;
        return new DateTime((ms + Zero / 10000) * 10000);
    }

    public static string[] GetDateTimeFormats(DateTime d) => GetDateTimeFormats(d, null);
    public static string[] GetDateTimeFormats(DateTime d, char format) => GetDateTimeFormats(d, format, null);

    public static string[] GetDateTimeFormats(DateTime d, IFormatProvider provider)
    {
        var all = new List<string>();
        foreach (char c in "dDfFgGmorstTuUy") all.AddRange(GetDateTimeFormats(d, c, provider));
        return all.ToArray();
    }

    public static string[] GetDateTimeFormats(DateTime d, char format, IFormatProvider provider)
    {
        var all = new List<string>();
        if (format == 'U') d = d.ToUniversalTime();
        foreach (string pattern in System_Globalization_DateTimeFormatInfo.GetAllDateTimePatterns(DateTimeFormatInfo.GetInstance(provider), format)) all.Add(d.ToString(pattern, provider));
        return all.ToArray();
    }
}

static class System_DateTimeOffset
{
    public static DateTimeOffset New(int year, int month, int day, int hour, int minute, int second, int millisecond, Calendar calendar, TimeSpan offset) => new DateTimeOffset(calendar.ToDateTime(year, month, day, hour, minute, second, millisecond), offset);
    public static DateTimeOffset New(int year, int month, int day, int hour, int minute, int second, int millisecond, int microsecond, Calendar calendar, TimeSpan offset) =>
        new DateTimeOffset(calendar.ToDateTime(year, month, day, hour, minute, second, millisecond).AddTicks((uint)microsecond < 1000 ? microsecond * 10 : throw new ArgumentOutOfRangeException("microsecond", "Microsecond must be between 0 and 999.")), offset);
}

static class System_Globalization_DateTimeFormatInfo
{
    public static string get_RFC1123Pattern(DateTimeFormatInfo f) => "ddd, dd MMM yyyy HH':'mm':'ss 'GMT'";
    public static string get_SortableDateTimePattern(DateTimeFormatInfo f) => "yyyy'-'MM'-'dd'T'HH':'mm':'ss";
    public static string get_UniversalSortableDateTimePattern(DateTimeFormatInfo f) => "yyyy'-'MM'-'dd HH':'mm':'ss'Z'";
    public static string get_NativeCalendarName(DateTimeFormatInfo f) => "Gregorian Calendar";
    public static object GetFormat(DateTimeFormatInfo f, Type formatType) => formatType == typeof(DateTimeFormatInfo) ? f : null;
    public static int GetEra(DateTimeFormatInfo f, string eraName) => eraName == null ? throw new ArgumentNullException("eraName") : string.Equals(eraName, "A.D.", StringComparison.OrdinalIgnoreCase) || string.Equals(eraName, "AD", StringComparison.OrdinalIgnoreCase) ? 1 : -1;
    public static string GetEraName(DateTimeFormatInfo f, int era) => era is 0 or 1 ? "A.D." : throw new ArgumentOutOfRangeException("era", "Era value was not valid.");
    public static string GetAbbreviatedEraName(DateTimeFormatInfo f, int era) => era is 0 or 1 ? "AD" : throw new ArgumentOutOfRangeException("era", "Era value was not valid.");

    public static string[] GetAllDateTimePatterns(DateTimeFormatInfo f)
    {
        var all = new List<string>();
        foreach (char c in "dDfFgGmorstTuUy") all.AddRange(GetAllDateTimePatterns(f, c));
        return all.ToArray();
    }

    public static string[] GetAllDateTimePatterns(DateTimeFormatInfo f, char format)
    {
        string[] days = f.ShortDatePattern == "yyyy-MM-dd" ? ["yyyy-MM-dd"] : [f.ShortDatePattern, "yyyy-MM-dd"];
        string[] longs = [f.LongDatePattern], times = [f.LongTimePattern];
        string[] shorts = f.ShortTimePattern == "HH:mm" ? ["HH:mm", "hh:mm tt", "H:mm", "h:mm tt"] : [f.ShortTimePattern];
        return format switch
        {
            'd' => days,
            'D' => longs,
            'f' => Both(longs, shorts),
            'F' or 'U' => Both(longs, times),
            'g' => Both(days, shorts),
            'G' => Both(days, times),
            'm' or 'M' => [f.MonthDayPattern],
            'o' or 'O' => ["yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'fffffffK"],
            'r' or 'R' => [get_RFC1123Pattern(f)],
            's' => [get_SortableDateTimePattern(f)],
            't' => shorts,
            'T' => times,
            'u' => [get_UniversalSortableDateTimePattern(f)],
            'y' or 'Y' => [f.YearMonthPattern],
            _ => throw new ArgumentException("Format specifier was invalid.", "format"),
        };
    }

    static string[] Both(string[] dates, string[] times)
    {
        var both = new List<string>();
        foreach (string d in dates) foreach (string t in times) both.Add(d + " " + t);
        return both.ToArray();
    }
}

static class System_Globalization_NumberFormatInfo
{
    public static object GetFormat(NumberFormatInfo f, Type formatType) => formatType == typeof(NumberFormatInfo) ? f : null;
}

static class System_Globalization_TextInfo
{
    public static int get_LCID(TextInfo t) => 127;
    public static string get_CultureName(TextInfo t) => "";
    public static int get_ANSICodePage(TextInfo t) => 1252;
    public static int get_OEMCodePage(TextInfo t) => 437;
    public static int get_MacCodePage(TextInfo t) => 10000;
    public static int get_EBCDICCodePage(TextInfo t) => 37;
    public static bool get_IsReadOnly(TextInfo t) => true;
    public static bool get_IsRightToLeft(TextInfo t) => false;
    public static object Clone(TextInfo t) => t;
    public static TextInfo ReadOnly(TextInfo textInfo) => textInfo ?? throw new ArgumentNullException("textInfo");
    public static bool Equals(TextInfo t, object other) => other is TextInfo;
    public static int GetHashCode(TextInfo t) => 0;
    public static string ToString(TextInfo t) => "TextInfo - ";
}
