using System;
using System.Text;

// Small programs whose output is compared, line for line, with what .NET 10
// prints for them. Run this under `dotnet` with `--record` to see the latter;
// name passages to run just those.
namespace Checked
{

static class Printed
{
    static readonly StringBuilder s_said = new();
    static int s_checks, s_failures;
    internal static bool Record;
    // Names to run instead of all of them.
    internal static string[] Only = [];

    internal static void Say() => s_said.Append('\n');
    internal static void Say(string line) => s_said.Append(line).Append('\n');
    internal static void Say(object line) => s_said.Append(line).Append('\n');
    internal static void Say(string format, params object[] args) => s_said.AppendFormat(format, args).Append('\n');
    internal static void Put(object text) => s_said.Append(text);

    internal static void Compare(string name, Action passage, string expected)
    {
        if (Only.Length > 0 && Array.IndexOf(Only, name) < 0) return;
        s_said.Clear();
        try { passage(); }
        catch (Exception e) { Say(e.GetType().Name + ": " + e.Message); }
        string said = s_said.ToString().ReplaceLineEndings("\n").TrimEnd('\n');
        if (Record)
        {
            Console.WriteLine("=== " + name + "\n" + said);
            return;
        }
        string[] want = expected.ReplaceLineEndings("\n").Split('\n'), got = said.Split('\n');
        for (int n = 0; n < Math.Max(want.Length, got.Length); n++)
        {
            string g = n < got.Length ? got[n].TrimEnd() : "(none)", w = n < want.Length ? want[n].TrimEnd() : "(none)";
            s_checks++;
            if (g == w) continue;
            s_failures++;
            Console.WriteLine($"FAIL {name}, line {n + 1}: got <{g}> want <{w}>");
        }
    }

    internal static int Finish()
    {
        if (!Record) Console.WriteLine($"checks={s_checks} failures={s_failures}");
        return s_failures == 0 ? 0 : 1;
    }
}

}
