using System.Globalization;
using System.Runtime.CompilerServices;

namespace System
{
    /// <summary>A moment, and how far from UTC the clock it is read on stands.</summary>
    public readonly struct DateTimeOffset : IComparable, IComparable<DateTimeOffset>, IEquatable<DateTimeOffset>, IFormattable
    {
        readonly long _utc;
        readonly int _minutes;

        public static readonly DateTimeOffset MinValue = default;
        public static readonly DateTimeOffset MaxValue = new DateTimeOffset(DateTime.MaxValue.Ticks, 0);
        public static readonly DateTimeOffset UnixEpoch = new DateTimeOffset(Epoch, 0);
        const long Epoch = 621355968000000000;
        const long Last = 3155378975999999999;

        // UTC ticks and minutes, both known to be in range.
        DateTimeOffset(long utc, int minutes) { _utc = utc; _minutes = minutes; }

        static DateTimeOffset Of(long utc, int minutes) => (ulong)utc <= Last ? new DateTimeOffset(utc, minutes) : throw new ArgumentOutOfRangeException("offset", "The UTC time represented when the offset is applied must be between year 0 and 10,000.");

        static int Minutes(TimeSpan offset)
        {
            if (offset.Ticks % TimeSpan.TicksPerMinute != 0) throw new ArgumentException("Offset must be specified in whole minutes.", nameof(offset));
            long minutes = offset.Ticks / TimeSpan.TicksPerMinute;
            if (minutes < -840 || minutes > 840) throw new ArgumentOutOfRangeException(nameof(offset), "Offset must be within plus or minus 14 hours.");
            return (int)minutes;
        }

        static DateTimeOffset AtClock(long clock, int minutes) => Of(clock - minutes * TimeSpan.TicksPerMinute, minutes);

        /// <summary>What the local clock is ahead of UTC, in minutes.</summary>
        static int Here(long utc) => (int)((new DateTime(utc, DateTimeKind.Utc).ToLocalTime().Ticks - utc) / TimeSpan.TicksPerMinute);

        // The first and the last moments have no offset to give.
        static DateTimeOffset AtLocal(long clock)
        {
            int minutes = Here(clock);
            long utc = clock - minutes * TimeSpan.TicksPerMinute;
            return (ulong)utc <= Last ? new DateTimeOffset(utc, minutes) : new DateTimeOffset(utc < 0 ? 0 : Last, minutes);
        }

        public DateTimeOffset(long ticks, TimeSpan offset) { this = AtClock(new DateTime(ticks).Ticks, Minutes(offset)); }

        public DateTimeOffset(DateTime dateTime) { this = dateTime.Kind == DateTimeKind.Utc ? new DateTimeOffset(dateTime.Ticks, 0) : AtLocal(dateTime.Ticks); }

        public DateTimeOffset(DateTime dateTime, TimeSpan offset)
        {
            if (dateTime.Kind == DateTimeKind.Local && offset.Ticks != Here(dateTime.Ticks) * TimeSpan.TicksPerMinute) throw new ArgumentException("The UTC Offset of the local dateTime parameter does not match the offset argument.", nameof(offset));
            if (dateTime.Kind == DateTimeKind.Utc && offset != TimeSpan.Zero) throw new ArgumentException("The UTC Offset for Utc DateTime instances must be 0.", nameof(offset));
            this = AtClock(dateTime.Ticks, Minutes(offset));
        }

        public DateTimeOffset(DateOnly date, TimeOnly time, TimeSpan offset) : this(date.ToDateTime(time), offset) { }
        public DateTimeOffset(int year, int month, int day, int hour, int minute, int second, TimeSpan offset) : this(new DateTime(year, month, day, hour, minute, second), offset) { }
        public DateTimeOffset(int year, int month, int day, int hour, int minute, int second, int millisecond, TimeSpan offset) : this(new DateTime(year, month, day, hour, minute, second, millisecond), offset) { }

        public DateTimeOffset(int year, int month, int day, int hour, int minute, int second, int millisecond, int microsecond, TimeSpan offset)
        {
            if ((uint)microsecond > 999) throw new ArgumentOutOfRangeException(nameof(microsecond), "Microsecond must be between 0 and 999.");
            this = AtClock(new DateTime(year, month, day, hour, minute, second, millisecond).Ticks + microsecond * TimeSpan.TicksPerMicrosecond, Minutes(offset));
        }

        public static DateTimeOffset UtcNow => new DateTimeOffset(DateTime.UtcNow.Ticks, 0);
        public static DateTimeOffset Now { get { long utc = DateTime.UtcNow.Ticks; return new DateTimeOffset(utc, Here(utc)); } }

        long Clock => _utc + _minutes * TimeSpan.TicksPerMinute;
        public DateTime DateTime => new DateTime(Clock);
        public DateTime UtcDateTime => new DateTime(_utc, DateTimeKind.Utc);
        public DateTime LocalDateTime => UtcDateTime.ToLocalTime();
        public DateTime Date => DateTime.Date;
        public TimeSpan TimeOfDay => new TimeSpan(Clock % TimeSpan.TicksPerDay);
        public TimeSpan Offset => new TimeSpan(_minutes * TimeSpan.TicksPerMinute);
        public int TotalOffsetMinutes => _minutes;
        public long Ticks => Clock;
        public long UtcTicks => _utc;
        public int Year => DateTime.Year;
        public int Month => DateTime.Month;
        public int Day => DateTime.Day;
        public DayOfWeek DayOfWeek => DateTime.DayOfWeek;
        public int DayOfYear => DateTime.DayOfYear;
        public int Hour => (int)(Clock / TimeSpan.TicksPerHour % 24);
        public int Minute => (int)(Clock / TimeSpan.TicksPerMinute % 60);
        public int Second => (int)(Clock / TimeSpan.TicksPerSecond % 60);
        public int Millisecond => (int)(Clock / TimeSpan.TicksPerMillisecond % 1000);
        public int Microsecond => (int)(Clock / TimeSpan.TicksPerMicrosecond % 1000);
        public int Nanosecond => (int)(Clock % TimeSpan.TicksPerMicrosecond * 100);
        public void Deconstruct(out DateOnly date, out TimeOnly time, out TimeSpan offset) { date = DateOnly.FromDateTime(DateTime); time = TimeOnly.FromDateTime(DateTime); offset = Offset; }

        DateTimeOffset With(DateTime clock) => AtClock(clock.Ticks, _minutes);
        public DateTimeOffset Add(TimeSpan timeSpan) => With(DateTime.Add(timeSpan));
        public DateTimeOffset AddTicks(long ticks) => With(DateTime.AddTicks(ticks));
        public DateTimeOffset AddMicroseconds(double microseconds) => With(DateTime.AddMicroseconds(microseconds));
        public DateTimeOffset AddMilliseconds(double milliseconds) => With(DateTime.AddMilliseconds(milliseconds));
        public DateTimeOffset AddSeconds(double seconds) => With(DateTime.AddSeconds(seconds));
        public DateTimeOffset AddMinutes(double minutes) => With(DateTime.AddMinutes(minutes));
        public DateTimeOffset AddHours(double hours) => With(DateTime.AddHours(hours));
        public DateTimeOffset AddDays(double days) => With(DateTime.AddDays(days));
        public DateTimeOffset AddMonths(int months) => With(DateTime.AddMonths(months));
        public DateTimeOffset AddYears(int years) => With(DateTime.AddYears(years));
        public TimeSpan Subtract(DateTimeOffset value) => new TimeSpan(_utc - value._utc);
        public DateTimeOffset Subtract(TimeSpan value) => With(DateTime.Subtract(value));

        public DateTimeOffset ToUniversalTime() => new DateTimeOffset(_utc, 0);
        public DateTimeOffset ToLocalTime() => new DateTimeOffset(_utc, Here(_utc));
        public DateTimeOffset ToOffset(TimeSpan offset)
        {
            int minutes = Minutes(offset);
            if ((ulong)(_utc + offset.Ticks) > Last) throw new ArgumentOutOfRangeException(nameof(offset), "The added or subtracted value results in an un-representable DateTime.");
            return new DateTimeOffset(_utc, minutes);
        }

        public static DateTimeOffset FromUnixTimeSeconds(long seconds)
        {
            if (seconds < -62135596800 || seconds > 253402300799) throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "Valid values are between -62135596800 and 253402300799, inclusive.");
            return new DateTimeOffset(seconds * TimeSpan.TicksPerSecond + Epoch, 0);
        }

        public static DateTimeOffset FromUnixTimeMilliseconds(long milliseconds)
        {
            if (milliseconds < -62135596800000 || milliseconds > 253402300799999) throw new ArgumentOutOfRangeException(nameof(milliseconds), milliseconds, "Valid values are between -62135596800000 and 253402300799999, inclusive.");
            return new DateTimeOffset(milliseconds * TimeSpan.TicksPerMillisecond + Epoch, 0);
        }

        public long ToUnixTimeSeconds() => _utc / TimeSpan.TicksPerSecond - 62135596800;
        public long ToUnixTimeMilliseconds() => _utc / TimeSpan.TicksPerMillisecond - 62135596800000;
        public static DateTimeOffset FromFileTime(long fileTime) => AtLocal(DateTime.FromFileTime(fileTime).Ticks);
        public long ToFileTime() => UtcDateTime.ToFileTimeUtc();

        public static int Compare(DateTimeOffset first, DateTimeOffset second) => first._utc.CompareTo(second._utc);
        public int CompareTo(DateTimeOffset other) => _utc.CompareTo(other._utc);
        int IComparable.CompareTo(object obj) => obj == null ? 1 : obj is DateTimeOffset other ? CompareTo(other) : throw new ArgumentException("Object must be of type DateTimeOffset.");
        public bool Equals(DateTimeOffset other) => _utc == other._utc;
        public override bool Equals(object obj) => obj is DateTimeOffset other && _utc == other._utc;
        public bool EqualsExact(DateTimeOffset other) => _utc == other._utc && _minutes == other._minutes;
        public static bool Equals(DateTimeOffset first, DateTimeOffset second) => first._utc == second._utc;
        public override int GetHashCode() => (int)_utc ^ (int)(_utc >> 32);

        public static implicit operator DateTimeOffset(DateTime dateTime) => new DateTimeOffset(dateTime);
        public static DateTimeOffset operator +(DateTimeOffset dateTimeOffset, TimeSpan timeSpan) => dateTimeOffset.Add(timeSpan);
        public static DateTimeOffset operator -(DateTimeOffset dateTimeOffset, TimeSpan timeSpan) => dateTimeOffset.Subtract(timeSpan);
        public static TimeSpan operator -(DateTimeOffset left, DateTimeOffset right) => new TimeSpan(left._utc - right._utc);
        public static bool operator ==(DateTimeOffset left, DateTimeOffset right) => left._utc == right._utc;
        public static bool operator !=(DateTimeOffset left, DateTimeOffset right) => left._utc != right._utc;
        public static bool operator <(DateTimeOffset left, DateTimeOffset right) => left._utc < right._utc;
        public static bool operator <=(DateTimeOffset left, DateTimeOffset right) => left._utc <= right._utc;
        public static bool operator >(DateTimeOffset left, DateTimeOffset right) => left._utc > right._utc;
        public static bool operator >=(DateTimeOffset left, DateTimeOffset right) => left._utc >= right._utc;

        // ── text (natives of rustclr-bcl/src/extras.rs) ──────────────────────

        [MethodImpl(MethodImplOptions.InternalCall)]
        static extern string Shown(long clock, int minutes, string format, IFormatProvider provider);

        /// <summary>The clock's ticks, or -1; and the minutes the text names, or -9999.</summary>
        [MethodImpl(MethodImplOptions.InternalCall)]
        static extern long Read(string text, object formats, IFormatProvider provider, out int minutes);

        [MethodImpl(MethodImplOptions.InternalCall)]
        static extern string Unread(string text);

        public override string ToString() => Shown(Clock, _minutes, null, null);
        public string ToString(string format) => Shown(Clock, _minutes, format, null);
        public string ToString(IFormatProvider formatProvider) => Shown(Clock, _minutes, null, formatProvider);
        public string ToString(string format, IFormatProvider formatProvider) => Shown(Clock, _minutes, format, formatProvider);

        public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format = default, IFormatProvider formatProvider = null)
        {
            string s = Shown(Clock, _minutes, format.ToString(), formatProvider);
            bool fits = s.TryCopyTo(destination);
            charsWritten = fits ? s.Length : 0;
            return fits;
        }

        public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format = default, IFormatProvider formatProvider = null) =>
            Text.Encoding.UTF8.TryGetBytes(Shown(Clock, _minutes, format.ToString(), formatProvider), utf8Destination, out bytesWritten);

        static bool From(string text, object formats, IFormatProvider provider, DateTimeStyles styles, out DateTimeOffset result)
        {
            if (((int)styles & ~0xD7) != 0) throw new ArgumentException(((int)styles & 8) != 0 ? "The 'NoCurrentDateDefault' value is not allowed when parsing DateTimeOffset." : "An undefined DateTimeStyles value is being used.", nameof(styles));
            result = default;
            long clock = Read(text, formats, provider, out int minutes);
            if (clock < 0) return false;
            if (minutes == -9999) minutes = (styles & DateTimeStyles.AssumeUniversal) != 0 ? 0 : Here(clock);
            long utc = clock - minutes * TimeSpan.TicksPerMinute;
            if (minutes < -840 || minutes > 840 || (ulong)utc > Last) return false;
            result = new DateTimeOffset(utc, (styles & DateTimeStyles.AdjustToUniversal) != 0 ? 0 : minutes);
            return true;
        }

        static DateTimeOffset Need(string text, object formats, IFormatProvider provider, DateTimeStyles styles, string name)
        {
            if (text == null) throw new ArgumentNullException(name);
            return From(text, formats, provider, styles, out var result) ? result : throw new FormatException(Unread(text));
        }

        public static DateTimeOffset Parse(string input) => Need(input, null, null, DateTimeStyles.None, nameof(input));
        public static DateTimeOffset Parse(string input, IFormatProvider formatProvider) => Need(input, null, formatProvider, DateTimeStyles.None, nameof(input));
        public static DateTimeOffset Parse(string input, IFormatProvider formatProvider, DateTimeStyles styles) => Need(input, null, formatProvider, styles, nameof(input));
        public static DateTimeOffset Parse(ReadOnlySpan<char> input, IFormatProvider formatProvider = null, DateTimeStyles styles = DateTimeStyles.None) => Need(input.ToString(), null, formatProvider, styles, nameof(input));
        public static DateTimeOffset Parse(ReadOnlySpan<char> s, IFormatProvider provider) => Need(s.ToString(), null, provider, DateTimeStyles.None, nameof(s));
        public static DateTimeOffset ParseExact(string input, string format, IFormatProvider formatProvider) => ParseExact(input, format, formatProvider, DateTimeStyles.None);
        public static DateTimeOffset ParseExact(string input, string format, IFormatProvider formatProvider, DateTimeStyles styles) => Need(input, format ?? throw new ArgumentNullException(nameof(format)), formatProvider, styles, nameof(input));
        public static DateTimeOffset ParseExact(string input, string[] formats, IFormatProvider formatProvider, DateTimeStyles styles) => Need(input, formats ?? throw new ArgumentNullException(nameof(formats)), formatProvider, styles, nameof(input));
        public static DateTimeOffset ParseExact(ReadOnlySpan<char> input, ReadOnlySpan<char> format, IFormatProvider formatProvider, DateTimeStyles styles = DateTimeStyles.None) => Need(input.ToString(), format.ToString(), formatProvider, styles, nameof(input));
        public static DateTimeOffset ParseExact(ReadOnlySpan<char> input, string[] formats, IFormatProvider formatProvider, DateTimeStyles styles = DateTimeStyles.None) => Need(input.ToString(), formats ?? throw new ArgumentNullException(nameof(formats)), formatProvider, styles, nameof(input));

        static bool Try(string text, object formats, IFormatProvider provider, DateTimeStyles styles, out DateTimeOffset result)
        {
            result = default;
            return text != null && From(text, formats, provider, styles, out result);
        }

        public static bool TryParse(string input, out DateTimeOffset result) => Try(input, null, null, DateTimeStyles.None, out result);
        public static bool TryParse(string s, IFormatProvider provider, out DateTimeOffset result) => Try(s, null, provider, DateTimeStyles.None, out result);
        public static bool TryParse(string input, IFormatProvider formatProvider, DateTimeStyles styles, out DateTimeOffset result) => Try(input, null, formatProvider, styles, out result);
        public static bool TryParse(ReadOnlySpan<char> input, out DateTimeOffset result) => Try(input.ToString(), null, null, DateTimeStyles.None, out result);
        public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider provider, out DateTimeOffset result) => Try(s.ToString(), null, provider, DateTimeStyles.None, out result);
        public static bool TryParse(ReadOnlySpan<char> input, IFormatProvider formatProvider, DateTimeStyles styles, out DateTimeOffset result) => Try(input.ToString(), null, formatProvider, styles, out result);
        public static bool TryParseExact(string input, string format, IFormatProvider formatProvider, DateTimeStyles styles, out DateTimeOffset result) => Try(input, format ?? "", formatProvider, styles, out result);
        public static bool TryParseExact(string input, string[] formats, IFormatProvider formatProvider, DateTimeStyles styles, out DateTimeOffset result) => Try(input, formats ?? new string[0], formatProvider, styles, out result);
        public static bool TryParseExact(ReadOnlySpan<char> input, ReadOnlySpan<char> format, IFormatProvider formatProvider, DateTimeStyles styles, out DateTimeOffset result) => Try(input.ToString(), format.ToString(), formatProvider, styles, out result);
        public static bool TryParseExact(ReadOnlySpan<char> input, string[] formats, IFormatProvider formatProvider, DateTimeStyles styles, out DateTimeOffset result) => Try(input.ToString(), formats ?? new string[0], formatProvider, styles, out result);
    }
}
