using System;
using System.IO;
using System.Text;

namespace Conformance;

// System.Console beyond WriteLine: what console libraries (Spectre.Console,
// PrettyConsole, RazorConsole) use of it. Only what is the same with a
// terminal and without one.
static partial class Program
{
    static void ConsoleChecks()
    {
        var key = new ConsoleKeyInfo('A', ConsoleKey.A, shift: true, alt: false, control: false);
        Check("console key", key.KeyChar == 'A' && key.Key == ConsoleKey.A && key.Modifiers == ConsoleModifiers.Shift);
        var both = new ConsoleKeyInfo('\0', ConsoleKey.F5, false, true, true);
        Check("console key modifiers", both.Modifiers == (ConsoleModifiers.Alt | ConsoleModifiers.Control));
        Check("console key equality", key == new ConsoleKeyInfo('A', ConsoleKey.A, true, false, false) && key != both
            && key.Equals((object)key) && key.GetHashCode() == new ConsoleKeyInfo('A', ConsoleKey.A, true, false, false).GetHashCode());

        TextWriter shown = Console.Out;
        TextReader typed = Console.In;
        try
        {
            var text = new StringWriter();
            Console.SetOut(text);
            Console.Write("satu ");
            Console.Write("{0} {1}", 2, 'x');
            Console.WriteLine(true);
            Console.Out.Write("tiga".AsSpan());
            string got = text.ToString();
            Console.SetOut(shown);
            Check("console out", got == "satu 2 xTrue" + Environment.NewLine + "tiga");
            Check("console out again", !ReferenceEquals(Console.Out, text));

            Console.SetIn(new StringReader("baris satu\nbaris dua\nz"));
            Check("console read line", Console.ReadLine() == "baris satu" && Console.In.ReadLine() == "baris dua");
            Check("console read", Console.Read() == 'z' && Console.Read() == -1 && Console.ReadLine() == null);
        }
        finally
        {
            Console.SetOut(shown);
            Console.SetIn(typed);
        }

        ConsoleCancelEventHandler stop = (_, e) => e.Cancel = true;
        Console.CancelKeyPress += stop;
        Console.CancelKeyPress -= stop;
        Check("console cancel handler", true);

        using (Stream raw = Console.OpenStandardOutput())
            Check("console stream", raw.CanWrite && !raw.CanRead);
        Check("console encoding", Console.OutputEncoding.GetByteCount("a") >= 1 && Encoding.UTF8.GetPreamble().Length == 3);
    }
}
