using System;
using System.Collections.Generic;
using System.Linq;

// Small things found missing by programs: characters of a string one by one,
// defaults of tuples, module initializers, the ends of an ordering.
namespace Conformance.Printed
{

static class SmallChecks
{
    public static void Run()
    {
        PrintedChecks.Compare("characters, spreads, ends of an ordering", Spreads.P.Passage, """
            4 5 2 24 1 3 xyz 0
            h.e.y.Enumeration has not started. Call MoveNext.
            abEnumeration already finished.
            ba
            xyzpCharqCharTrue
            True
            3 c 1 z 2 1 a 3 1 a = (1, a)
            3 c 1 2 1 3 q 1 = (3, q)
            3 1 2 1 3 1 c z b a q a = (2, b)
            1 z 2 b 1 1 = (2, b)
            3 1 2 1 3 1 c z b a q a = (0, )
            3 c 1 2 1 3 q 1 = (3, q)
            3 c 1 z 2 1 a 3 1 a = (1, a)
            3 1 2 1 3 1 c z b a q a = (3, q)
            1 z 2 1 a 1 a = (1, a)
            3 1 2 1 3 1 c z b a q a = (0, )
            Sequence contains no elements
            b
            True
            True
            ArgumentException: At least one object must implement IComparable.
            c,bA,b
            """);
        PrintedChecks.Compare("defaults of tuples", Defaults.P.Passage, """
            started
            (0, False)
            (0, False)
            0
            False
            (0, False)
            (0, 0)
            (0, 0)
            (0, 0)
            (0, )
            False(0, 0)
            (0, )
            (0, )
            (0, )
            (0, )
            0
            0
            (0, )
            System.ValueTuple`2[System.Int32,System.String]
            (0, )
            (0, 0)
            (0, )
            """);
    }
}

namespace Spreads
{
class P { record R(int A, string B); internal static void Passage() {
 List<int> l = [1, 2, .. new[] { 3, 4 }]; int[] a = [.. l, 5]; HashSet<string> h = ["a", "b", "a"]; IEnumerable<int> e = [.. a, 9]; IReadOnlyList<int> r = [1]; Span<int> s = [1, 2, 3]; ReadOnlySpan<char> c = ['x', .. "yz"]; ICollection<string> k = [];
 PrintedChecks.Say($"{l.Count} {a.Length} {h.Count} {e.Sum()} {r[0]} {s.Length} {c.ToString()} {k.Count}");
 Q.More(); S.Go();
 var o = new[] { new R(2, "b"), new R(1, "c") }; try { PrintedChecks.Say(o.OrderBy(x => x).First()); } catch (Exception x) { PrintedChecks.Say(x.GetType().Name + ": " + x.Message); }
 PrintedChecks.Say(string.Join(",", o.OrderBy(x => (x.A, x.B)).Select(x => x.B)) + string.Join(",", new[] { "b", "A" }.OrderBy(x => x, StringComparer.OrdinalIgnoreCase)));
} }
static class Q { public static void More() { foreach (char c in "hey") PrintedChecks.Put(c + "."); CharEnumerator e = "ab".GetEnumerator(); try { _ = e.Current; } catch (InvalidOperationException x) { PrintedChecks.Say(x.Message); } while (e.MoveNext()) PrintedChecks.Put(e.Current); try { _ = e.Current; } catch (InvalidOperationException x) { PrintedChecks.Say(x.Message); } e.Reset(); e.MoveNext(); var f = (CharEnumerator)e.Clone(); e.MoveNext(); PrintedChecks.Say($"{e.Current}{f.Current}");
 IEnumerable<char> s = "xyz"; using IEnumerator<char> g = s.GetEnumerator(); while (g.MoveNext()) PrintedChecks.Put(g.Current); System.Collections.IEnumerable u = "pq"; foreach (object o in u) PrintedChecks.Put(o + o.GetType().Name); var h = u.GetEnumerator(); h.MoveNext(); PrintedChecks.Say(h.Current is char); PrintedChecks.Say(g is ICloneable); } }
static class S { static int n; static T Log<T>(T x) { PrintedChecks.Put(x + " "); n++; return x; }
 public static void Go() { var o = new[] { (3, "c"), (1, "z"), (2, "b"), (1, "a"), (3, "q"), (1, "a") };
 foreach (bool d in new[] { false, true }) { var q = d ? o.OrderByDescending(x => Log(x.Item1)).ThenByDescending(x => Log(x.Item2)) : o.OrderBy(x => Log(x.Item1)).ThenBy(x => Log(x.Item2));
  PrintedChecks.Say("= " + q.First()); PrintedChecks.Say("= " + q.Last()); PrintedChecks.Say("= " + q.First(x => x.Item1 > 1)); PrintedChecks.Say("= " + q.LastOrDefault(x => x.Item1 < 3)); PrintedChecks.Say("= " + q.FirstOrDefault(x => x.Item1 > 9)); }
 try { new int[0].Order().First(); } catch (Exception e) { PrintedChecks.Say(e.Message); } PrintedChecks.Say(new[] { "b", "A" }.Order(StringComparer.Ordinal).Last()); var r = new[] { new object(), new object() }; PrintedChecks.Say(r.OrderBy(x => 1).First() == r[0]); PrintedChecks.Say(r.OrderBy(x => 1).Last() == r[1]); } }
}

namespace Defaults
{
class P { internal static void Passage() { PrintedChecks.Say(Before.Ran); Q.Go(); var o = new[] { (3, "c"), (1, "z") }; PrintedChecks.Say(o.FirstOrDefault(x => x.Item1 > 9)); PrintedChecks.Say(o.OrderBy(x => x.Item1).FirstOrDefault(x => x.Item1 > 9)); PrintedChecks.Say(new (int, string)[0].FirstOrDefault()); (int, string) d = default; PrintedChecks.Say(d); PrintedChecks.Say(d.Item1); PrintedChecks.Say(o.FirstOrDefault(x => x.Item1 > 9).Item1); object b = o.FirstOrDefault(x => x.Item1 > 9); PrintedChecks.Say(b); PrintedChecks.Say(b.GetType()); string s = $"{o.FirstOrDefault(x => x.Item1 > 9)}"; PrintedChecks.Say(s); PrintedChecks.Say(new List<(int, double)>().Find(x => true)); PrintedChecks.Say((new (int, string)[2])[1]); } }
static class Q { public static void Go() { var d = new Dictionary<string, (int, bool)>(); d.TryGetValue("a", out var x); PrintedChecks.Say(x); d.Remove("q", out x); PrintedChecks.Say(x); var q = new Queue<(long, char)>(); q.TryDequeue(out var y); PrintedChecks.Say(y.Item1); new Stack<int?>().TryPop(out var z); PrintedChecks.Say(z.HasValue); PrintedChecks.Say(d.GetValueOrDefault("n")); PrintedChecks.Say(new[] { (1, 2) }.LastOrDefault(v => v.Item1 == 4)); PrintedChecks.Say(Array.Find(new[] { (1, 2) }, v => v.Item1 == 4)); foreach (var e in new (int, int)[0].DefaultIfEmpty()) PrintedChecks.Say(e); PrintedChecks.Say(new List<(int, string)>().ElementAtOrDefault(3)); PrintedChecks.Say(new PriorityQueue<(int, int), int>().TryPeek(out var pe, out _) + "" + pe); } }
static class Before { public static string Ran = "no"; [System.Runtime.CompilerServices.ModuleInitializer] internal static void Start() => Ran = "started"; }
}

}
