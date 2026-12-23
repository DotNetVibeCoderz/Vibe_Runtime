// DateOnly and TimeOnly. Below everything that names them.
using System.Collections.Generic;
using System.Globalization;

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
}
