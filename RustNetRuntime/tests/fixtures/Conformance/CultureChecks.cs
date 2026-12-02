using System;
using System.Globalization;
using System.Text;

namespace Conformance;

// Cultures: formatting and parsing with a provider and with the current one.
// Only what every version of the ICU data agrees on.
internal static partial class Program
{
    sealed class Distance(double km) : IFormattable
    {
        public override string ToString() => ToString(null, null);
        public string ToString(string format, IFormatProvider provider) => km.ToString(format ?? "0.0", provider) + " km";
    }

    static void CultureChecks()
    {
        var id = CultureInfo.GetCultureInfo("id-ID");
        var de = new CultureInfo("de-DE");
        var day = new DateTime(2026, 8, 17, 9, 5, 0);

        CheckStr("id-ID N2", 1234567.891.ToString("N2", id), "1.234.567,89");
        CheckStr("id-ID C0", 15000m.ToString("C0", id).Replace(" ", " ").Replace("Rp ", "Rp"), "Rp15.000");
        CheckStr("id-ID custom", (-1234.5).ToString("#,##0.00", id), "-1.234,50");
        CheckStr("id-ID percent", 0.256.ToString("0.0%", id), "25,6%");
        CheckStr("id-ID no format", 1.5.ToString(id) + " " + 2.25m.ToString(id) + " " + 0.5f.ToString(id), "1,5 2,25 0,5");
        CheckStr("id-ID int", 1234567.ToString("N0", id) + " " + (-5).ToString("D3", id), "1.234.567 -005");
        CheckStr("id-ID long date", day.ToString("dddd, d MMMM yyyy", id), "Senin, 17 Agustus 2026");
        CheckStr("de-DE date", day.ToString("d", de) + " " + day.ToString("t", de) + " " + day.ToString("d. MMMM", de), "17.08.2026 09:05 17. August");
        CheckStr("the sortable formats ignore the culture", day.ToString("s", id) + " " + day.ToString("r", id), "2026-08-17T09:05:00 Mon, 17 Aug 2026 09:05:00 GMT");
        CheckStr("string.Format", string.Format(id, "{0:N1}|{1:MMMM}|{2}|{3}", 1500.5, day, 0.5, new Distance(2.5)), "1.500,5|Agustus|0,5|2,5 km");
        CheckStr("string.Create", string.Create(id, $"{1500.5:N1}|{day:MMMM}|{0.5}|{1.5m,6}"), "1.500,5|Agustus|0,5|   1,5");
        CheckStr("StringBuilder", new StringBuilder().Append(id, $"{1.5}").AppendFormat(id, " {0}", 2.5).Append(' ').Append(CultureInfo.InvariantCulture, $"{3.5}").ToString(), "1,5 2,5 3.5");
        CheckStr("a provider does not outlive its call", 1.5.ToString(id) + 1.5.ToString(CultureInfo.InvariantCulture), "1,51.5");

        Check("parse double", double.Parse("1.234,5", id) == 1234.5);
        Check("parse decimal", decimal.Parse("-1.234,50", id) == -1234.5m);
        Check("parse currency", decimal.Parse("Rp1.500", NumberStyles.Currency, id) == 1500m);
        Check("groups need their style", !double.TryParse("1.234,5", NumberStyles.Float, id, out _) && !double.TryParse("1,234.5", NumberStyles.Float, CultureInfo.InvariantCulture, out _));
        Check("parse int", int.Parse("1.234", NumberStyles.AllowThousands, id) == 1234 && !int.TryParse("1.234", NumberStyles.Integer, id, out _));
        Check("day before month", DateTime.Parse("02/12/2026", id) == new DateTime(2026, 12, 2) && DateTime.Parse("02/12/2026", CultureInfo.InvariantCulture) == new DateTime(2026, 2, 12));
        Check("parse a month's name", DateTime.Parse("17 Agustus 2026", id) == day.Date && DateTime.Parse("17 August 2026", CultureInfo.InvariantCulture) == day.Date);
        Check("parse exact", DateTime.ParseExact("17 Agustus 2026", "d MMMM yyyy", id) == day.Date);
        Check("parse afternoon", DateTime.Parse("8/17/2026 2:05 PM", CultureInfo.InvariantCulture).Hour == 14);

        CheckStr("names", id.Name + " " + id.TwoLetterISOLanguageName + " " + id.NumberFormat.NumberGroupSeparator + id.NumberFormat.NumberDecimalSeparator + " " + id.DateTimeFormat.GetMonthName(5) + " " + id.DateTimeFormat.GetDayName(DayOfWeek.Friday) + " " + id.DateTimeFormat.MonthNames.Length, "id-ID id ., Mei Jumat 13");
        Check("equality", id.Equals(new CultureInfo("id-ID")) && !id.Equals(de) && CultureInfo.InvariantCulture.Name == "");
        CheckStr("a language alone", 1234.5.ToString("N1", new CultureInfo("id")) + " " + id.Parent.Name + " " + id.Parent.IsNeutralCulture, "1.234,5 id True");
        var refused = false;
        try { _ = new CultureInfo("not a culture"); }
        catch (ArgumentException) { refused = true; }
        Check("not a name", refused);

        var own = (CultureInfo)id.Clone();
        own.NumberFormat.CurrencySymbol = "IDR";
        own.NumberFormat.CurrencyPositivePattern = 2;
        own.DateTimeFormat.ShortDatePattern = "yyyy.MM.dd";
        CheckStr("a changed copy", 1500.ToString("C0", own) + " " + day.ToString("d", own) + " " + id.NumberFormat.CurrencySymbol, "IDR 1.500 2026.08.17 Rp");
        var numbers = new NumberFormatInfo { NumberDecimalSeparator = ",", NumberGroupSeparator = " ", NumberGroupSizes = [3, 2] };
        CheckStr("NumberFormatInfo", 123456789.5.ToString("N1", numbers), "12 34 56 789,5");

        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = id;
            CheckStr("current", 1.5 + $" {1234.5:N1} {0.5m} " + string.Format("{0:N0}", 5000) + " " + day.ToString("MMMM") + " " + string.Join(";", [1.5, 2.5]), "1,5 1.234,5 0,5 5.000 Agustus 1,5;2,5");
            Check("parsing follows the current culture", double.Parse("1.234,5") == 1234.5 && decimal.TryParse("2,5", out var half) && half == 2.5m && DateTime.Parse("02/12/2026").Month == 12);
            CheckStr("invariant when asked", FormattableString.Invariant($"{1234.5:N1} {day:d}") + " " + 0.5.ToString(CultureInfo.InvariantCulture), "1,234.5 08/17/2026 0.5");
            CultureInfo.CurrentCulture = own;
            own.NumberFormat.NumberGroupSeparator = "_";
            CheckStr("a change to the current culture shows", 1234567.ToString("N0"), "1_234_567");
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
        CheckStr("titles", id.TextInfo.ToTitleCase("laporan BANJIR kota bekasi"), "Laporan BANJIR Kota Bekasi");
        CheckStr("infinity", double.PositiveInfinity.ToString(CultureInfo.InvariantCulture), "Infinity");
        CheckStr("decimals that round to nothing have no sign", (-0.3m).ToString("#,##0", CultureInfo.InvariantCulture) + " " + (-0.3).ToString("#,##0", CultureInfo.InvariantCulture), "0 -0");
        CheckStr("G with a precision", 1234567.891.ToString("G4", CultureInfo.InvariantCulture), "1.235E+06");
    }
}
