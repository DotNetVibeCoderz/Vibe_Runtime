// Writes crates/rustclr-bcl/src/cultures.txt from the cultures .NET has here:
//   dotnet run tools/cultures/cultures.cs > crates/rustclr-bcl/src/cultures.txt
// One culture a line: name, English name, native name, then the members of
// NumberFormatInfo and DateTimeFormatInfo in the order of culture.rs. Fields
// are separated by tabs, lists by '|'.
using System.Globalization;
using System.Text;

Console.OutputEncoding = new UTF8Encoding(false);
var output = Console.Out;
output.NewLine = "\n";
string[] names =
[
    "", "id-ID", "en-US", "en-GB", "en-AU", "en-CA", "en-IN", "en-SG", "ms-MY", "jv-ID", "su-ID", "fil-PH", "vi-VN",
    "zh-CN", "zh-TW", "ja-JP", "ko-KR", "hi-IN", "ar-EG", "he-IL", "tr-TR", "de-DE", "de-AT", "de-CH", "fr-FR", "fr-CA",
    "fr-CH", "es-ES", "es-MX", "es-AR", "pt-BR", "pt-PT", "it-IT", "nl-NL", "nl-BE", "sv-SE", "nb-NO", "da-DK", "fi-FI",
    "pl-PL", "cs-CZ", "sk-SK", "hu-HU", "ro-RO", "bg-BG", "hr-HR", "uk-UA", "ru-RU", "el-GR",
];
foreach (var name in names)
{
    var c = CultureInfo.GetCultureInfo(name);
    var n = c.NumberFormat;
    var d = c.DateTimeFormat;
    string Same(string[] genitive, string[] plain) => genitive.SequenceEqual(plain) ? "" : List(genitive, 12);
    string[] fields =
    [
        name, c.EnglishName, c.NativeName,
        n.NumberDecimalSeparator, n.NumberGroupSeparator, Sizes(n.NumberGroupSizes), Int(n.NumberDecimalDigits), Int(n.NumberNegativePattern),
        n.NegativeSign, n.PositiveSign,
        n.CurrencySymbol, n.CurrencyDecimalSeparator, n.CurrencyGroupSeparator, Sizes(n.CurrencyGroupSizes), Int(n.CurrencyDecimalDigits),
        Int(n.CurrencyPositivePattern), Int(n.CurrencyNegativePattern),
        n.PercentSymbol, n.PercentDecimalSeparator, n.PercentGroupSeparator, Sizes(n.PercentGroupSizes), Int(n.PercentDecimalDigits),
        Int(n.PercentPositivePattern), Int(n.PercentNegativePattern),
        n.NaNSymbol, n.PositiveInfinitySymbol, n.NegativeInfinitySymbol, n.PerMilleSymbol,
        List(d.MonthNames, 12), List(d.AbbreviatedMonthNames, 12), Same(d.MonthGenitiveNames, d.MonthNames), Same(d.AbbreviatedMonthGenitiveNames, d.AbbreviatedMonthNames),
        List(d.DayNames, 7), List(d.AbbreviatedDayNames, 7), List(d.ShortestDayNames, 7), d.AMDesignator, d.PMDesignator,
        d.DateSeparator, d.TimeSeparator, d.ShortDatePattern, d.LongDatePattern, d.ShortTimePattern, d.LongTimePattern, d.FullDateTimePattern,
        d.YearMonthPattern, d.MonthDayPattern, Int((int)d.FirstDayOfWeek),
    ];
    if (fields.Any(f => f.Contains('\t') || f.Contains('\n'))) throw new InvalidOperationException(name);
    if (d.Calendar is not GregorianCalendar) throw new InvalidOperationException($"{name} does not use the Gregorian calendar");
    output.WriteLine(string.Join('\t', fields));
}

static string List(string[] values, int count) => string.Join('|', values.Take(count));
static string Int(int value) => value.ToString(CultureInfo.InvariantCulture);
static string Sizes(int[] values) => string.Join('|', values.Select(Int));
