using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace System
{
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

    /// <summary>
    /// UTC, the local zone, zones a program makes, and the zones of the table
    /// at the end by their IANA or Windows name. The table has the rules in
    /// force today and no history: see docs/limitations.md.
    /// </summary>
    public sealed class TimeZoneInfo : IEquatable<TimeZoneInfo>
    {
        static readonly TimeZoneInfo s_utc = new TimeZoneInfo("UTC", TimeSpan.Zero, "(UTC) Coordinated Universal Time", "Coordinated Universal Time", "Coordinated Universal Time", null);
        static TimeZoneInfo s_local;
        static readonly Dictionary<string, TimeZoneInfo> s_found = new Dictionary<string, TimeZoneInfo>(StringComparer.OrdinalIgnoreCase);

        readonly AdjustmentRule[] _rules;

        TimeZoneInfo(string id, TimeSpan offset, string display, string standard, string daylight, AdjustmentRule[] rules)
        {
            Id = id;
            BaseUtcOffset = offset;
            DisplayName = display;
            StandardName = standard;
            DaylightName = daylight;
            _rules = rules;
        }

        public string Id { get; }
        public string DisplayName { get; }
        public string StandardName { get; }
        public string DaylightName { get; }
        public TimeSpan BaseUtcOffset { get; }
        public bool SupportsDaylightSavingTime => _rules != null;
        public bool HasIanaId => Id == "UTC" || Id.Contains('/');
        public static TimeZoneInfo Utc => s_utc;
        public static TimeZoneInfo Local => s_local ??= Make();

        static string Shown(TimeSpan offset) => offset == TimeSpan.Zero ? "UTC" : "UTC" + (offset < TimeSpan.Zero ? "-" : "+") + offset.ToString("hh\\:mm");

        static TimeZoneInfo Make()
        {
            var now = DateTime.UtcNow;
            long ticks = now.ToLocalTime().Ticks - now.Ticks;
            var offset = TimeSpan.FromMinutes(Math.Round(ticks / (double)TimeSpan.TicksPerMinute));
            if (offset == TimeSpan.Zero) return new TimeZoneInfo("UTC", offset, s_utc.DisplayName, s_utc.StandardName, s_utc.StandardName, null);
            string name = Shown(offset);
            return new TimeZoneInfo(name, offset, "(" + name + ")", name, name, null);
        }

        public static void ClearCachedData() { s_local = null; lock (s_found) s_found.Clear(); }

        public static TimeZoneInfo CreateCustomTimeZone(string id, TimeSpan baseUtcOffset, string displayName, string standardDisplayName) =>
            CreateCustomTimeZone(id, baseUtcOffset, displayName, standardDisplayName, standardDisplayName, null, false);
        public static TimeZoneInfo CreateCustomTimeZone(string id, TimeSpan baseUtcOffset, string displayName, string standardDisplayName, string daylightDisplayName, AdjustmentRule[] adjustmentRules) =>
            CreateCustomTimeZone(id, baseUtcOffset, displayName, standardDisplayName, daylightDisplayName, adjustmentRules, false);

        public static TimeZoneInfo CreateCustomTimeZone(string id, TimeSpan baseUtcOffset, string displayName, string standardDisplayName, string daylightDisplayName, AdjustmentRule[] adjustmentRules, bool disableDaylightSavingTime)
        {
            if (id == null) throw new ArgumentNullException(nameof(id));
            if (id.Length == 0) throw new ArgumentException("The specified ID parameter '' is not supported.", nameof(id));
            if (baseUtcOffset.TotalHours < -14 || baseUtcOffset.TotalHours > 14) throw new ArgumentOutOfRangeException(nameof(baseUtcOffset), "The TimeSpan parameter must be within plus or minus 14.0 hours.");
            if (baseUtcOffset.Ticks % TimeSpan.TicksPerMinute != 0) throw new ArgumentException("The TimeSpan parameter cannot be specified more precisely than whole minutes.", nameof(baseUtcOffset));
            if (adjustmentRules != null)
            {
                adjustmentRules = (AdjustmentRule[])adjustmentRules.Clone();
                for (int i = 0; i < adjustmentRules.Length; i++)
                {
                    var rule = adjustmentRules[i];
                    if (rule == null) throw new InvalidTimeZoneException("The AdjustmentRule array cannot contain null elements.");
                    if ((baseUtcOffset + rule.DaylightDelta).TotalHours is < -14 or > 14) throw new InvalidTimeZoneException("The sum of the BaseUtcOffset and DaylightDelta properties must within plus or minus 14.0 hours.");
                    if (i > 0 && rule.DateStart <= adjustmentRules[i - 1].DateEnd) throw new InvalidTimeZoneException("The elements of the AdjustmentRule array must be in chronological order and must not overlap.");
                }
                if (adjustmentRules.Length == 0) adjustmentRules = null;
            }
            return new TimeZoneInfo(id, baseUtcOffset, displayName ?? "", standardDisplayName ?? "", (disableDaylightSavingTime ? standardDisplayName : daylightDisplayName) ?? "", disableDaylightSavingTime ? null : adjustmentRules);
        }

        public AdjustmentRule[] GetAdjustmentRules() => _rules == null ? new AdjustmentRule[0] : (AdjustmentRule[])_rules.Clone();

        // ── rules ────────────────────────────────────────────────────────────

        internal static DateTime TransitionTimeToDateTime(int year, TransitionTime t)
        {
            TimeSpan time = t.TimeOfDay.TimeOfDay;
            int days = DateTime.DaysInMonth(year, t.Month);
            if (t.IsFixedDateRule) return new DateTime(year, t.Month, Math.Min(t.Day, days)) + time;
            int first = (int)new DateTime(year, t.Month, 1).DayOfWeek;
            int day = 1 + ((int)t.DayOfWeek - first + 7) % 7 + 7 * (t.Week - 1);
            if (day > days) day -= 7;
            return new DateTime(year, t.Month, day) + time;
        }

        AdjustmentRule RuleFor(DateTime time, bool utc)
        {
            if (_rules == null) return null;
            foreach (var r in _rules)
            {
                DateTime at = utc ? Moved(time, BaseUtcOffset + r.BaseUtcOffsetDelta) : time;
                if (at.Date >= r.DateStart && at.Date <= r.DateEnd) return r;
            }
            return null;
        }

        static DateTime Moved(DateTime time, TimeSpan by)
        {
            long ticks = time.Ticks + by.Ticks;
            return new DateTime(ticks < 0 ? 0 : ticks > DateTime.MaxValue.Ticks ? DateTime.MaxValue.Ticks : ticks);
        }

        static bool Between(DateTime time, DateTime start, DateTime end) => start > end ? time < end || time >= start : time >= start && time < end;

        /// <summary>The clock reads a time that is daylight time and no other.</summary>
        static bool Daylight(DateTime local, AdjustmentRule r)
        {
            if (!r.HasDaylightSaving) return false;
            TimeSpan forth = r.DaylightDelta > TimeSpan.Zero ? r.DaylightDelta : TimeSpan.Zero;
            return Between(local, TransitionTimeToDateTime(local.Year, r.DaylightTransitionStart) + forth, TransitionTimeToDateTime(local.Year, r.DaylightTransitionEnd) - forth);
        }

        TimeSpan OffsetAt(DateTime utc, out bool daylight)
        {
            daylight = false;
            var r = RuleFor(utc, true);
            if (r == null) return BaseUtcOffset;
            TimeSpan standard = BaseUtcOffset + r.BaseUtcOffsetDelta;
            if (!r.HasDaylightSaving) return standard;
            int year = Moved(utc, standard).Year;
            daylight = Between(utc, TransitionTimeToDateTime(year, r.DaylightTransitionStart) - standard, TransitionTimeToDateTime(year, r.DaylightTransitionEnd) - standard - r.DaylightDelta);
            return daylight ? standard + r.DaylightDelta : standard;
        }

        TimeSpan OffsetOf(DateTime local, out bool daylight)
        {
            var r = RuleFor(local, false);
            daylight = r != null && Daylight(local, r);
            return r == null ? BaseUtcOffset : BaseUtcOffset + r.BaseUtcOffsetDelta + (daylight ? r.DaylightDelta : TimeSpan.Zero);
        }

        TimeSpan OffsetFor(DateTime time, out bool daylight)
        {
            if (time.Kind == DateTimeKind.Utc) return OffsetAt(time, out daylight);
            if (time.Kind == DateTimeKind.Local && !ReferenceEquals(this, Local)) return OffsetAt(ConvertTimeToUtc(time), out daylight);
            return OffsetOf(time, out daylight);
        }

        public TimeSpan GetUtcOffset(DateTime dateTime) => OffsetFor(dateTime, out _);
        public TimeSpan GetUtcOffset(DateTimeOffset dateTimeOffset) => OffsetAt(dateTimeOffset.UtcDateTime, out _);
        public bool IsDaylightSavingTime(DateTime dateTime) { OffsetFor(dateTime, out bool daylight); return daylight; }
        public bool IsDaylightSavingTime(DateTimeOffset dateTimeOffset) { OffsetAt(dateTimeOffset.UtcDateTime, out bool daylight); return daylight; }

        // The hour that comes twice, and the one that does not come.
        static bool Within(DateTime local, TransitionTime at, TimeSpan from, TimeSpan to)
        {
            DateTime when = TransitionTimeToDateTime(local.Year, at);
            return local >= when + from && local < when + to;
        }

        AdjustmentRule Twice(DateTime local)
        {
            var r = RuleFor(local, false);
            if (r == null || !r.HasDaylightSaving || r.DaylightDelta == TimeSpan.Zero) return null;
            bool twice = r.DaylightDelta > TimeSpan.Zero ? Within(local, r.DaylightTransitionEnd, -r.DaylightDelta, TimeSpan.Zero) : Within(local, r.DaylightTransitionStart, r.DaylightDelta, TimeSpan.Zero);
            return twice ? r : null;
        }

        DateTime Here(DateTime time) => time.Kind == DateTimeKind.Unspecified || time.Kind == DateTimeKind.Local && ReferenceEquals(this, Local) ? time : ConvertTime(time, this);
        public bool IsAmbiguousTime(DateTime dateTime) => _rules != null && Twice(Here(dateTime)) != null;
        public bool IsAmbiguousTime(DateTimeOffset dateTimeOffset) => _rules != null && Twice(ConvertTime(dateTimeOffset, this).DateTime) != null;

        public TimeSpan[] GetAmbiguousTimeOffsets(DateTime dateTime)
        {
            var r = _rules == null ? null : Twice(Here(dateTime));
            if (r == null) throw new ArgumentException("The supplied DateTime is not in an ambiguous time range.", nameof(dateTime));
            TimeSpan standard = BaseUtcOffset + r.BaseUtcOffsetDelta;
            return r.DaylightDelta > TimeSpan.Zero ? new[] { standard, standard + r.DaylightDelta } : new[] { standard + r.DaylightDelta, standard };
        }

        public TimeSpan[] GetAmbiguousTimeOffsets(DateTimeOffset dateTimeOffset)
        {
            if (!IsAmbiguousTime(dateTimeOffset)) throw new ArgumentException("The supplied DateTimeOffset is not in an ambiguous time range.", nameof(dateTimeOffset));
            return GetAmbiguousTimeOffsets(ConvertTime(dateTimeOffset, this).DateTime);
        }

        public bool IsInvalidTime(DateTime dateTime)
        {
            if (_rules == null || dateTime.Kind == DateTimeKind.Utc || dateTime.Kind == DateTimeKind.Local && !ReferenceEquals(this, Local)) return false;
            var r = RuleFor(dateTime, false);
            if (r == null || !r.HasDaylightSaving) return false;
            return r.DaylightDelta > TimeSpan.Zero ? Within(dateTime, r.DaylightTransitionStart, TimeSpan.Zero, r.DaylightDelta) : r.DaylightDelta < TimeSpan.Zero && Within(dateTime, r.DaylightTransitionEnd, TimeSpan.Zero, -r.DaylightDelta);
        }

        // ── conversions ──────────────────────────────────────────────────────

        static DateTimeKind KindOf(TimeZoneInfo zone) => ReferenceEquals(zone, s_utc) ? DateTimeKind.Utc : ReferenceEquals(zone, s_local) ? DateTimeKind.Local : DateTimeKind.Unspecified;
        static T Given<T>(T value, string name) where T : class => value ?? throw new ArgumentNullException(name);

        public static DateTime ConvertTimeToUtc(DateTime dateTime) => dateTime.Kind == DateTimeKind.Utc ? dateTime : new DateTime(Moved(dateTime, -Local.OffsetOf(dateTime, out _)).Ticks, DateTimeKind.Utc);
        public static DateTime ConvertTimeToUtc(DateTime dateTime, TimeZoneInfo sourceTimeZone) => ConvertTime(dateTime, Given(sourceTimeZone, nameof(sourceTimeZone)), s_utc);

        public static DateTime ConvertTimeFromUtc(DateTime dateTime, TimeZoneInfo destinationTimeZone)
        {
            if (dateTime.Kind == DateTimeKind.Local) throw Unkind();
            return ConvertTime(new DateTime(dateTime.Ticks, DateTimeKind.Utc), s_utc, Given(destinationTimeZone, nameof(destinationTimeZone)));
        }

        static Exception Unkind() => new ArgumentException("The conversion could not be completed because the supplied DateTime did not have the Kind property set correctly.  For example, when the Kind property is DateTimeKind.Local, the source time zone must be TimeZoneInfo.Local.", "sourceTimeZone");

        public static DateTime ConvertTime(DateTime dateTime, TimeZoneInfo destinationTimeZone) =>
            ConvertTime(dateTime, dateTime.Kind == DateTimeKind.Utc ? s_utc : Local, destinationTimeZone);

        public static DateTime ConvertTime(DateTime dateTime, TimeZoneInfo sourceTimeZone, TimeZoneInfo destinationTimeZone)
        {
            Given(sourceTimeZone, nameof(sourceTimeZone));
            Given(destinationTimeZone, nameof(destinationTimeZone));
            DateTimeKind kind = KindOf(sourceTimeZone);
            if (dateTime.Kind != DateTimeKind.Unspecified && dateTime.Kind != kind) throw Unkind();
            if (sourceTimeZone.IsInvalidTime(dateTime)) throw new ArgumentException("The supplied DateTime represents an invalid time.  For example, when the clock is adjusted forward, any time in the period that is skipped is invalid.", nameof(dateTime));
            DateTimeKind to = KindOf(destinationTimeZone);
            if (dateTime.Kind != DateTimeKind.Unspecified && kind != DateTimeKind.Unspecified && kind == to) return dateTime;
            DateTime utc = Moved(dateTime, -sourceTimeZone.OffsetOf(dateTime, out _));
            return new DateTime(Moved(utc, destinationTimeZone.OffsetAt(utc, out _)).Ticks, to);
        }

        public static DateTimeOffset ConvertTime(DateTimeOffset dateTimeOffset, TimeZoneInfo destinationTimeZone) =>
            dateTimeOffset.ToOffset(Given(destinationTimeZone, nameof(destinationTimeZone)).OffsetAt(dateTimeOffset.UtcDateTime, out _));
        public static DateTime ConvertTimeBySystemTimeZoneId(DateTime dateTime, string destinationTimeZoneId) => ConvertTime(dateTime, FindSystemTimeZoneById(destinationTimeZoneId));
        public static DateTime ConvertTimeBySystemTimeZoneId(DateTime dateTime, string sourceTimeZoneId, string destinationTimeZoneId) => ConvertTime(dateTime, FindSystemTimeZoneById(sourceTimeZoneId), FindSystemTimeZoneById(destinationTimeZoneId));
        public static DateTimeOffset ConvertTimeBySystemTimeZoneId(DateTimeOffset dateTimeOffset, string destinationTimeZoneId) => ConvertTime(dateTimeOffset, FindSystemTimeZoneById(destinationTimeZoneId));

        public bool HasSameRules(TimeZoneInfo other)
        {
            Given(other, nameof(other));
            if (BaseUtcOffset != other.BaseUtcOffset || (_rules == null) != (other._rules == null)) return false;
            if (_rules == null) return true;
            if (_rules.Length != other._rules.Length) return false;
            for (int i = 0; i < _rules.Length; i++) if (!_rules[i].Equals(other._rules[i])) return false;
            return true;
        }

        public bool Equals(TimeZoneInfo other) => other != null && string.Equals(other.Id, Id, StringComparison.OrdinalIgnoreCase) && HasSameRules(other);
        public override bool Equals(object obj) => Equals(obj as TimeZoneInfo);
        public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Id);
        public override string ToString() => DisplayName;

        public readonly struct TransitionTime : IEquatable<TransitionTime>
        {
            TransitionTime(DateTime time, int month, int week, int day, DayOfWeek dayOfWeek, bool isFixed)
            {
                if (time.Kind != DateTimeKind.Unspecified) throw new ArgumentException("The supplied DateTime must have the Kind property set to DateTimeKind.Unspecified.", "timeOfDay");
                if (month is < 1 or > 12) throw new ArgumentOutOfRangeException(nameof(month), "The Month parameter must be in the range 1 through 12.");
                if (day is < 1 or > 31) throw new ArgumentOutOfRangeException(nameof(day), "The Day parameter must be in the range 1 through 31.");
                if (week is < 1 or > 5) throw new ArgumentOutOfRangeException(nameof(week), "The Week parameter must be in the range 1 through 5.");
                if ((uint)dayOfWeek > 6) throw new ArgumentOutOfRangeException(nameof(dayOfWeek), "The DayOfWeek enumeration must be in the range 0 through 6.");
                if (time.Ticks >= TimeSpan.TicksPerDay || time.Ticks % TimeSpan.TicksPerMillisecond != 0) throw new ArgumentException("The supplied DateTime must have the Year, Month, and Day properties set to 1.  The time cannot be specified more precisely than whole milliseconds.", "timeOfDay");
                TimeOfDay = time;
                Month = month;
                Week = week;
                Day = day;
                DayOfWeek = dayOfWeek;
                IsFixedDateRule = isFixed;
            }

            public static TransitionTime CreateFixedDateRule(DateTime timeOfDay, int month, int day) => new TransitionTime(timeOfDay, month, 1, day, DayOfWeek.Sunday, true);
            public static TransitionTime CreateFloatingDateRule(DateTime timeOfDay, int month, int week, DayOfWeek dayOfWeek) => new TransitionTime(timeOfDay, month, week, 1, dayOfWeek, false);
            public DateTime TimeOfDay { get; }
            public int Month { get; }
            public int Week { get; }
            public int Day { get; }
            public DayOfWeek DayOfWeek { get; }
            public bool IsFixedDateRule { get; }
            public bool Equals(TransitionTime other) => IsFixedDateRule == other.IsFixedDateRule && TimeOfDay == other.TimeOfDay && Month == other.Month && (IsFixedDateRule ? Day == other.Day : Week == other.Week && DayOfWeek == other.DayOfWeek);
            public override bool Equals(object obj) => obj is TransitionTime other && Equals(other);
            public override int GetHashCode() => Month ^ Week << 8;
            public static bool operator ==(TransitionTime t1, TransitionTime t2) => t1.Equals(t2);
            public static bool operator !=(TransitionTime t1, TransitionTime t2) => !t1.Equals(t2);
        }

        public sealed class AdjustmentRule : IEquatable<AdjustmentRule>
        {
            AdjustmentRule(DateTime start, DateTime end, TimeSpan delta, TransitionTime from, TransitionTime to, TimeSpan baseDelta)
            {
                if (start.Kind != DateTimeKind.Unspecified && start.Kind != DateTimeKind.Utc) throw new ArgumentException("The supplied DateTime must have the Kind property set to DateTimeKind.Unspecified or DateTimeKind.Utc.", "dateStart");
                if (from.Equals(to)) throw new ArgumentException("The DaylightTransitionStart property must not equal the DaylightTransitionEnd property.", "daylightTransitionStart");
                if (start > end) throw new ArgumentException("The DateStart property must come before the DateEnd property.", "dateStart");
                if (delta.TotalHours is < -23 or > 14) throw new ArgumentOutOfRangeException("daylightDelta", delta, "The TimeSpan parameter must be within plus or minus 14.0 hours.");
                if (delta.Ticks % TimeSpan.TicksPerMinute != 0) throw new ArgumentException("The TimeSpan parameter cannot be specified more precisely than whole minutes.", "daylightDelta");
                if (start.TimeOfDay != TimeSpan.Zero) throw new ArgumentException("The supplied DateTime includes a TimeOfDay setting.   This is not supported.", "dateStart");
                if (end.TimeOfDay != TimeSpan.Zero) throw new ArgumentException("The supplied DateTime includes a TimeOfDay setting.   This is not supported.", "dateEnd");
                DateStart = start;
                DateEnd = end;
                DaylightDelta = delta;
                DaylightTransitionStart = from;
                DaylightTransitionEnd = to;
                BaseUtcOffsetDelta = baseDelta;
            }

            public static AdjustmentRule CreateAdjustmentRule(DateTime dateStart, DateTime dateEnd, TimeSpan daylightDelta, TransitionTime daylightTransitionStart, TransitionTime daylightTransitionEnd) =>
                new AdjustmentRule(dateStart, dateEnd, daylightDelta, daylightTransitionStart, daylightTransitionEnd, TimeSpan.Zero);
            public static AdjustmentRule CreateAdjustmentRule(DateTime dateStart, DateTime dateEnd, TimeSpan daylightDelta, TransitionTime daylightTransitionStart, TransitionTime daylightTransitionEnd, TimeSpan baseUtcOffsetDelta) =>
                new AdjustmentRule(dateStart, dateEnd, daylightDelta, daylightTransitionStart, daylightTransitionEnd, baseUtcOffsetDelta);
            public DateTime DateStart { get; }
            public DateTime DateEnd { get; }
            public TimeSpan DaylightDelta { get; }
            public TimeSpan BaseUtcOffsetDelta { get; }
            public TransitionTime DaylightTransitionStart { get; }
            public TransitionTime DaylightTransitionEnd { get; }
            internal bool HasDaylightSaving => DaylightDelta != TimeSpan.Zero;
            public bool Equals(AdjustmentRule other) => other != null && DateStart == other.DateStart && DateEnd == other.DateEnd && DaylightDelta == other.DaylightDelta && BaseUtcOffsetDelta == other.BaseUtcOffsetDelta && DaylightTransitionStart.Equals(other.DaylightTransitionStart) && DaylightTransitionEnd.Equals(other.DaylightTransitionEnd);
            public override bool Equals(object obj) => Equals(obj as AdjustmentRule);
            public override int GetHashCode() => DateStart.GetHashCode();
        }

        // ── the zones ────────────────────────────────────────────────────────

        // IANA name, Windows name (- where another line has it), minutes from
        // UTC, abbreviation, and for daylight time its abbreviation and rule.
        const string Zones = @"
Asia/Jakarta,SE Asia Standard Time,420,WIB
Asia/Pontianak,-,420,WIB
Asia/Makassar,-,480,WITA
Asia/Jayapura,-,540,WIT
Asia/Bangkok,-,420,+07
Asia/Ho_Chi_Minh,-,420,+07
Asia/Singapore,Singapore Standard Time,480,+08
Asia/Kuala_Lumpur,-,480,+08
Asia/Manila,-,480,PST
Asia/Shanghai,China Standard Time,480,CST
Asia/Hong_Kong,-,480,HKT
Asia/Taipei,Taipei Standard Time,480,CST
Australia/Perth,W. Australia Standard Time,480,AWST
Asia/Tokyo,Tokyo Standard Time,540,JST
Asia/Seoul,Korea Standard Time,540,KST
Australia/Darwin,AUS Central Standard Time,570,ACST
Australia/Adelaide,Cen. Australia Standard Time,570,ACST,ACDT,A
Australia/Brisbane,E. Australia Standard Time,600,AEST
Australia/Sydney,AUS Eastern Standard Time,600,AEST,AEDT,A
Australia/Melbourne,-,600,AEST,AEDT,A
Pacific/Auckland,New Zealand Standard Time,720,NZST,NZDT,N
Asia/Yangon,Myanmar Standard Time,390,+0630
Asia/Dhaka,Bangladesh Standard Time,360,+06
Asia/Kathmandu,Nepal Standard Time,345,+0545
Asia/Kolkata,India Standard Time,330,IST
Asia/Calcutta,-,330,IST
Asia/Colombo,Sri Lanka Standard Time,330,+0530
Asia/Karachi,Pakistan Standard Time,300,PKT
Asia/Tashkent,West Asia Standard Time,300,+05
Asia/Kabul,Afghanistan Standard Time,270,+0430
Asia/Dubai,Arabian Standard Time,240,+04
Asia/Tehran,Iran Standard Time,210,+0330
Asia/Riyadh,Arab Standard Time,180,+03
Asia/Baghdad,Arabic Standard Time,180,+03
Asia/Kuwait,-,180,+03
Asia/Qatar,-,180,+03
Europe/Istanbul,Turkey Standard Time,180,+03
Europe/Moscow,Russian Standard Time,180,MSK
Africa/Nairobi,E. Africa Standard Time,180,EAT
Africa/Johannesburg,South Africa Standard Time,120,SAST
Europe/Athens,GTB Standard Time,120,EET,EEST,E
Europe/Helsinki,FLE Standard Time,120,EET,EEST,E
Europe/Kyiv,-,120,EET,EEST,E
Europe/Berlin,W. Europe Standard Time,60,CET,CEST,E
Europe/Amsterdam,-,60,CET,CEST,E
Europe/Rome,-,60,CET,CEST,E
Europe/Zurich,-,60,CET,CEST,E
Europe/Stockholm,-,60,CET,CEST,E
Europe/Vienna,-,60,CET,CEST,E
Europe/Paris,Romance Standard Time,60,CET,CEST,E
Europe/Madrid,-,60,CET,CEST,E
Europe/Brussels,-,60,CET,CEST,E
Europe/Warsaw,Central European Standard Time,60,CET,CEST,E
Europe/Prague,Central Europe Standard Time,60,CET,CEST,E
Europe/Budapest,-,60,CET,CEST,E
Africa/Lagos,W. Central Africa Standard Time,60,WAT
Europe/London,GMT Standard Time,0,GMT,BST,E
Europe/Lisbon,-,0,WET,WEST,E
Europe/Dublin,-,0,GMT,IST,E
Africa/Accra,Greenwich Standard Time,0,GMT
America/Sao_Paulo,E. South America Standard Time,-180,-03
America/Argentina/Buenos_Aires,Argentina Standard Time,-180,-03
America/St_Johns,Newfoundland Standard Time,-210,NST,NDT,U
America/Halifax,Atlantic Standard Time,-240,AST,ADT,U
America/New_York,Eastern Standard Time,-300,EST,EDT,U
America/Toronto,-,-300,EST,EDT,U
America/Bogota,SA Pacific Standard Time,-300,-05
America/Lima,-,-300,-05
America/Chicago,Central Standard Time,-360,CST,CDT,U
America/Mexico_City,Central Standard Time (Mexico),-360,CST
America/Denver,Mountain Standard Time,-420,MST,MDT,U
America/Phoenix,US Mountain Standard Time,-420,MST
America/Los_Angeles,Pacific Standard Time,-480,PST,PDT,U
America/Vancouver,-,-480,PST,PDT,U
America/Anchorage,Alaskan Standard Time,-540,AKST,AKDT,U
Pacific/Honolulu,Hawaiian Standard Time,-600,HST
";

        static AdjustmentRule[] Rules(string which, int offset)
        {
            static TransitionTime On(int month, int week, int minutes) => TransitionTime.CreateFloatingDateRule(new DateTime(minutes * TimeSpan.TicksPerMinute), month, week, DayOfWeek.Sunday);
            var (from, to) = which switch
            {
                // Everywhere at one in the morning UTC.
                "E" => (On(3, 5, 60 + offset), On(10, 5, 120 + offset)),
                "U" => (On(3, 2, 120), On(11, 1, 120)),
                "A" => (On(10, 1, 120), On(4, 1, 180)),
                _ => (On(9, 5, 120), On(4, 1, 180)),
            };
            return new[] { AdjustmentRule.CreateAdjustmentRule(DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1), from, to) };
        }

        static string[] Line(string id, int column)
        {
            foreach (string line in Zones.Split('\n'))
            {
                string[] w = line.Trim().Split(',');
                if (w.Length > 3 && string.Equals(w[column], id, StringComparison.OrdinalIgnoreCase)) return w;
            }
            return null;
        }

        static TimeZoneInfo Of(string id, string[] w)
        {
            int minutes = int.Parse(w[2]);
            var offset = TimeSpan.FromMinutes(minutes);
            return new TimeZoneInfo(id, offset, "(" + Shown(offset) + ") " + w[0], w[3], w.Length > 4 ? w[4] : w[3], w.Length > 4 ? Rules(w[5], minutes) : null);
        }

        public static bool TryFindSystemTimeZoneById(string id, out TimeZoneInfo timeZoneInfo)
        {
            if (id == null) throw new ArgumentNullException(nameof(id));
            timeZoneInfo = string.Equals(id, "UTC", StringComparison.OrdinalIgnoreCase) || id == "Etc/UTC" ? s_utc : id == Local.Id ? Local : null;
            if (timeZoneInfo != null) return true;
            lock (s_found)
            {
                if (s_found.TryGetValue(id, out timeZoneInfo)) return true;
                string[] w = id == "-" ? null : Line(id, 0) ?? Line(id, 1);
                if (w == null) return false;
                return s_found.TryAdd(id, timeZoneInfo = Of(id, w));
            }
        }

        public static TimeZoneInfo FindSystemTimeZoneById(string id) => TryFindSystemTimeZoneById(id, out var z) ? z : throw new TimeZoneNotFoundException("The time zone ID '" + id + "' was not found on the local computer.");
        public static ReadOnlyCollection<TimeZoneInfo> GetSystemTimeZones() => GetSystemTimeZones(false);

        public static ReadOnlyCollection<TimeZoneInfo> GetSystemTimeZones(bool skipSorting)
        {
            var all = new List<TimeZoneInfo> { s_utc };
            foreach (string line in Zones.Split('\n'))
            {
                string id = line.Split(',')[0].Trim();
                if (id.Length > 0) all.Add(FindSystemTimeZoneById(id));
            }
            if (!all.Contains(Local)) all.Add(Local);
            if (!skipSorting) all.Sort((a, b) => a.BaseUtcOffset != b.BaseUtcOffset ? a.BaseUtcOffset.CompareTo(b.BaseUtcOffset) : string.CompareOrdinal(a.DisplayName, b.DisplayName));
            return new ReadOnlyCollection<TimeZoneInfo>(all);
        }

        public static bool TryConvertIanaIdToWindowsId(string ianaId, out string windowsId)
        {
            string[] w = Line(ianaId, 0);
            windowsId = w == null ? ianaId is "UTC" or "Etc/UTC" ? "UTC" : null : w[1];
            // The line before has the name for those that say so.
            if (windowsId == "-")
                foreach (string line in Zones.Split('\n'))
                {
                    string[] o = line.Trim().Split(',');
                    if (o.Length > 3 && o[1] != "-" && o[2] == w[2] && o.Length == w.Length && (o.Length < 6 || o[5] == w[5])) { windowsId = o[1]; break; }
                }
            return windowsId != null;
        }

        public static bool TryConvertWindowsIdToIanaId(string windowsId, string region, out string ianaId) => TryConvertWindowsIdToIanaId(windowsId, out ianaId);
        public static bool TryConvertWindowsIdToIanaId(string windowsId, out string ianaId)
        {
            ianaId = windowsId == "UTC" ? "Etc/UTC" : windowsId == "-" ? null : Line(windowsId, 1)?[0];
            return ianaId != null;
        }
    }
}
