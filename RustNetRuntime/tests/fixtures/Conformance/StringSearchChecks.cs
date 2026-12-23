using System;

namespace Conformance;

// IndexOf with a start index (and a count) and a StringComparison: what a Markdown
// renderer uses to find the closing "**" after an opening one.
// Expected values were produced by dotnet.
static partial class Program
{
    static void StringSearchChecks()
    {
        const string text = "a **bold** and **More** text";
        CheckStr("IndexOf(string, int, StringComparison)",
            $"{text.IndexOf("**", 4, StringComparison.Ordinal)}|{text.IndexOf("**", 10, StringComparison.Ordinal)}|{text.IndexOf("MORE", 0, StringComparison.OrdinalIgnoreCase)}|{text.IndexOf("MORE", 0, StringComparison.Ordinal)}|{text.IndexOf("x", text.Length, StringComparison.Ordinal)}",
            "8|15|17|-1|-1");
        CheckStr("IndexOf(string, int, int, StringComparison) and IndexOf(string, int, int)",
            $"{text.IndexOf("**", 4, 10, StringComparison.Ordinal)}|{text.IndexOf("**", 4, 3, StringComparison.Ordinal)}|{text.IndexOf("BOLD", 0, 10, StringComparison.OrdinalIgnoreCase)}|{text.IndexOf("**", 4, 10)}",
            "8|-1|4|8");
        CheckStr("IndexOf(char, int, int) is a count, not a comparison",
            $"{text.IndexOf('*', 4, 3)}|{text.IndexOf('*', 10, 10)}|{text.IndexOf('*', 3, 1)}|{text.IndexOf('t', 20, 4)}",
            "-1|15|3|-1");
        CheckStr("Compare of parts of strings",
            $"{string.Compare("a<!--", 1, "<!--", 0, 4, StringComparison.Ordinal)}|{Math.Sign(string.Compare("abc", 1, "xBC", 1, 2, StringComparison.Ordinal))}|{string.Compare("abc", 1, "xBC", 1, 2, StringComparison.OrdinalIgnoreCase)}|{string.Compare("abc", 1, "xBC", 1, 2, true)}|{Math.Sign(string.Compare("ab", 0, "abc", 0, 9, StringComparison.Ordinal))}|{string.Compare("ab", 0, "abc", 0, 2)}|{Math.Sign(string.Compare(null, 0, "a", 0, 1, StringComparison.Ordinal))}|{string.Compare("abc", 3, "", 0, 5, StringComparison.Ordinal)}",
            "0|1|0|0|-1|0|-1|0");
        CheckStr("Compare with null", $"{Math.Sign(string.Compare(null, "a", StringComparison.Ordinal))}|{string.Compare(null, null, true)}|{Math.Sign(StringComparer.Ordinal.Compare("", null))}", "-1|0|1");
        var words = new System.Collections.Generic.List<string> { "b", "a", "C", "B", null, "" };
        words.Sort(StringComparer.Ordinal);
        string ordinal = string.Join(",", words);
        var array = new[] { "b", "a", "C", "B" };
        Array.Sort(array, StringComparer.Ordinal);
        words = new System.Collections.Generic.List<string> { "pear", "Apple", "fig", "BANANA" };
        words.Sort(StringComparer.OrdinalIgnoreCase);
        CheckStr("Sort with a StringComparer", $"{ordinal}|{string.Join(",", array)}|{string.Join(",", words)}", ",,B,C,a,b|B,C,a,b|Apple,BANANA,fig,pear");
        var threw = false;
        try { _ = text.IndexOf("a", 99, StringComparison.Ordinal); } catch (ArgumentOutOfRangeException) { threw = true; }
        CheckStr("IndexOf past the end throws ArgumentOutOfRangeException", threw.ToString(), "True");
    }
}
