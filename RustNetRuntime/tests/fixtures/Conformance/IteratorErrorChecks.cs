using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Conformance.Iterators;

// An exception thrown while a sequence is walked comes out of whatever walks it.
// Expected values were produced by dotnet.
static class IteratorErrorChecks
{
    static IEnumerable<int> Bad(int n)
    {
        for (int i = 0; ; i++) { if (i == n) throw new InvalidOperationException("habis"); yield return i; }
    }

    public static void Run()
    {
        T("join", () => string.Join(",", Bad(2)), "InvalidOperationException habis");
        T("select", () => string.Join(",", Bad(2).Select(x => x + 1)), "InvalidOperationException habis");
        T("list", () => Bad(2).ToList().Count, "InvalidOperationException habis");
        T("sel-list", () => Bad(2).Select(x => x + 1).ToList().Count, "InvalidOperationException habis");
        T("where", () => Bad(2).Where(x => x > 0).ToArray().Length, "InvalidOperationException habis");
        T("sum", () => Bad(2).Sum(), "InvalidOperationException habis");
        T("order", () => Bad(2).OrderBy(x => -x).First(), "InvalidOperationException habis");
        T("lambda", () => new[] { 1, 2 }.Select(x => x == 2 ? throw new Exception("dua") : x).ToList().Count, "Exception dua");
        T("lambda2", () => string.Join(",", new[] { 1, 2 }.Select(x => x == 2 ? throw new Exception("dua") : x)), "Exception dua");
        T("concat", () => string.Concat(Bad(2).Select(x => x.ToString())), "InvalidOperationException habis");
        T("foreach", () => { int s = 0; foreach (var x in Bad(2).Select(x => x)) s += x; return s; }, "InvalidOperationException habis");
        T("ctor", () => new List<int>(Bad(2)).Count, "InvalidOperationException habis");
        T("addrange", () => { var l = new List<int>(); l.AddRange(Bad(2)); return l.Count; }, "InvalidOperationException habis");
        T("hash", () => new HashSet<int>(Bad(2)).Count, "InvalidOperationException habis");
        T("dict", () => Bad(2).ToDictionary(x => x).Count, "InvalidOperationException habis");
        T("group", () => Bad(2).GroupBy(x => x).Count(), "InvalidOperationException habis");
        T("max", () => Bad(2).Max(), "InvalidOperationException habis");
        T("any", () => Bad(0).Any(), "InvalidOperationException habis");
        T("first", () => Bad(0).First(), "InvalidOperationException habis");
        T("take", () => Bad(2).Take(2).Count(), "2");
        T("zip", () => Bad(2).Zip(new[] { 1, 2, 3 }).Count(), "InvalidOperationException habis");
        T("union", () => Bad(2).Union(new[] { 1, 2, 3 }).Count(), "InvalidOperationException habis");
        T("agg", () => Bad(2).Aggregate((a, b) => a + b), "InvalidOperationException habis");
        T("selmany", () => new[] { 1 }.SelectMany(x => Bad(2)).Count(), "InvalidOperationException habis");
        T("cast", () => Bad(2).Cast<object>().Count(), "InvalidOperationException habis");
        T("oftype", () => Bad(2).OfType<int>().Count(), "InvalidOperationException habis");
        T("reverse", () => Bad(2).Reverse().Count(), "InvalidOperationException habis");
        T("contains", () => Bad(2).Contains(9), "InvalidOperationException habis");
        T("seqeq", () => Bad(2).SequenceEqual(Bad(3)), "InvalidOperationException habis");
        T("all", () => Bad(2).All(x => x < 9), "InvalidOperationException habis");
        T("lastd", () => Bad(2).LastOrDefault(), "InvalidOperationException habis");
        T("skip", () => Bad(2).Skip(1).ToList().Count, "InvalidOperationException habis");
        T("distinct", () => Bad(2).Distinct().ToList().Count, "InvalidOperationException habis");
        T("concat2", () => Bad(2).Concat(Bad(2)).ToList().Count, "InvalidOperationException habis");
    }

    static void T(string name, Func<object> f, string want)
    {
        string got;
        try { got = Convert.ToString(f(), CultureInfo.InvariantCulture); }
        catch (Exception e) { got = e.GetType().Name + " " + e.Message; }
        Program.CheckStr("iterator: " + name, got, want);
    }
}


