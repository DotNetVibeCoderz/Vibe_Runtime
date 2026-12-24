// What source generators lean on: a writer that indents, text through pointers,
// assemblies asked for by name.
using System;
using System.CodeDom.Compiler;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace Checked
{

static class SeamChecks
{
    public static void Run()
    {
        Printed.Compare("seams", Body, """
            class A {|  int x = 5;|  |      1.5|#if|True|  ab123|  late| 1 True | True System.IO.TextWriter 4
            109,111,114,110,105,110,103,109,111,121,122,55356,57151,33
            -2 0 1 0
            Framework
            Could not load file or assembly 'Nobody.Has.This
            gone 2
            1
            """);
    }

    static unsafe void Body()
    {
        var sw = new StringWriter { NewLine = "|" };
        var w = new IndentedTextWriter(sw, "  ");
        w.WriteLine("class A {"); w.Indent++; w.Write("int "); w.Write('x'); w.WriteLine(" = {0};", 5); w.WriteLine(); w.Indent += 2; w.WriteLine(1.5); w.Indent -= 9; w.WriteLineNoTabs("#if"); w.WriteLine(true); w.Indent = 1; w.Write(new[] { 'a', 'b' }); w.WriteLine("{0}{1}{2}", 1, 2, 3); w.WriteLineAsync("late").Wait();
        Printed.Say(sw + " " + w.Indent + " " + (w.InnerWriter == sw) + " " + w.NewLine + " " + (w is TextWriter) + " " + typeof(IndentedTextWriter).BaseType + " " + IndentedTextWriter.DefaultTabString.Length);
        var sb = new StringBuilder(); ReadOnlySpan<char> part = "good morning".AsSpan(5);
        fixed (char* p = part) sb.Append(p, part.Length); fixed (char* p = &MemoryMarshal.GetReference(part)) sb.Append(p, 2); fixed (char* p = "xyz".ToCharArray()) sb.Append(p + 1, 2).Append(p, 0);
        fixed (char* p = "\U0001F33F!") { sb.Append(p, 1); sb.Append(p + 1, 2); } Printed.Say(string.Join(",", sb.ToString().Select(c => (int)c)));
        Printed.Say(Array.BinarySearch(new[] { "a", "c" }, "b") + " " + Array.BinarySearch(new[] { "A", "c" }, "a", StringComparer.OrdinalIgnoreCase) + " " + Array.BinarySearch((Array)new[] { 1, 3 }, (object)3) + " " + Array.BinarySearch(new object[] { null, 1 }, null));
        int asked = 0;
        ResolveEventHandler give = (o, e) => { asked++; return e.Name.StartsWith("Not.Here", StringComparison.Ordinal) ? typeof(SeamChecks).Assembly : null; };
        AppDomain.CurrentDomain.AssemblyResolve += give;
        Printed.Say(Assembly.Load("Not.Here.At.All").GetName().Name);
        try { Assembly.Load("Nobody.Has.This"); } catch (FileNotFoundException e) { Printed.Say(e.Message.Split(',')[0]); }
        AppDomain.CurrentDomain.AssemblyResolve -= give;
        try { Assembly.Load("Not.Here.Either"); } catch (FileNotFoundException) { Printed.Say("gone " + asked); }
        Printed.Say(AppDomain.CurrentDomain.GetAssemblies().Count(a => a == typeof(SeamChecks).Assembly));
    }
}

}
