using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Conformance;

// What the JIT has the interpreter do in the middle of a compiled method, and
// what it does around exceptions. Every method here is hot or loops, so the
// default threshold compiles it too. The expected values were produced by
// dotnet.

static partial class Program
{
    struct JwPoint
    {
        public int X; public double Y;
        public JwPoint(int x, double y) { X = x; Y = y; }
        public int Twice() => X * 2;
        public void Move(int by) { X += by; Y -= by; }
        public override string ToString() => $"({X};{Y})";
    }

    struct JwPair<T>
    {
        public T A, B;
        public JwPair(T a, T b) { A = a; B = b; }
        public JwPair<T> Swap() => new JwPair<T>(B, A);
        public string Kind => typeof(T).Name;
        public T[] Both() => new T[] { A, B };
    }

    class JwBox<T>
    {
        public T Value; public int Sets;
        public static int Made;
        public JwBox(T v) { Value = v; Made++; }
        public T Set(T v) { T old = Value; Value = v; Sets++; return old; }
        public bool Is(object o) => o is T;
        public T Or(T other) => Value == null ? other : Value;
        public static string Name() => typeof(T).Name + Made;
    }

    enum JwTree : byte { Palm = 3, Fern = 200 }

    class JwOdd : Exception
    {
        public int Code;
        public JwOdd(int code) : base("odd " + code) { Code = code; }
    }

    // -- literals, boxes, natives ------------------------------------------

    static string JwText(int n)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < n; i++)
        {
            string s = i % 3 == 0 ? "tiga" : i % 5 == 0 ? "lima" : "";
            if (s.Length > 0) sb.Append(s).Append(i).Append(s[0] == 't' ? ',' : ';');
        }
        return sb.ToString();
    }

    static string JwBoxes(int n)
    {
        object sum = 0; double all = 0;
        for (int i = 0; i < n; i++)
        {
            object o = i % 4 == 0 ? i : i % 4 == 1 ? (object)(i * 0.5) : i % 4 == 2 ? (object)(JwTree)(byte)(i * 7) : new JwPoint(i, i);
            if (o is int k) sum = (int)sum + k;
            else if (o is double d) all += d;
            else if (o is JwTree t) all += (byte)t;
            else if (o is JwPoint p) { p.Move(1); all += p.X + p.Y; }
        }
        return sum + "|" + all;
    }

    static long JwLists(int n)
    {
        var list = new List<int>(); var map = new Dictionary<string, long>();
        for (int i = 0; i < n; i++) { list.Add(i * i % 97); map[(i % 7).ToString()] = map.GetValueOrDefault((i % 7).ToString()) + i; }
        long total = 0;
        foreach (int v in list) total += v;
        foreach (var kv in map) total += kv.Key.Length * kv.Value;
        for (int i = 0; i < list.Count; i++) if (list[i] > 90) total -= list[i];
        return total;
    }

    static string JwRefs(int n)
    {
        int a = 1, b = 2; var p = new JwPoint(3, 4);
        for (int i = 0; i < n; i++)
        {
            JwSwap(ref a, ref b);
            int.TryParse((a + i).ToString(), out int parsed);
            b = parsed % 1000;
            p.Move(i & 3);
            JwNudge(ref p, ref a);
            if (i % 10 == 0) Array.Sort(new[] { a, b }); // a native taking an array made here
        }
        return $"{a}|{b}|{p.X}|{p.Y}";
    }
    static void JwSwap(ref int a, ref int b) { int t = a; a = b; b = t; }
    static void JwNudge(ref JwPoint p, ref int by) { p.X += by; by = p.X % 13; }

    static string JwGenerics(int n)
    {
        var ints = new JwBox<int>(5); var text = new JwBox<string>(null!); int hits = 0;
        var pair = new JwPair<long>(1, 2);
        for (int i = 0; i < n; i++)
        {
            ints.Set(ints.Value + i);
            text.Set(text.Or("kosong") + (i % 10));
            if (text.Value.Length > 20) text.Set(null!);
            if (ints.Is(i % 2 == 0 ? (object)i : "x")) hits++;
            pair = pair.Swap(); pair.A += i;
        }
        var kinds = new JwPair<JwTree>(JwTree.Palm, JwTree.Fern);
        return $"{ints.Value}|{text.Value}|{hits}|{pair.A}|{pair.B}|{pair.Kind}|{pair.Both().GetType().Name}|{kinds.Swap().A}|{JwBox<int>.Name()}|{JwBox<string>.Name()}|{JwMax(new[] { 3, 9, 4 })}|{JwMax(new[] { "b", "a" })}";
    }
    static T JwMax<T>(T[] all) where T : IComparable<T>
    {
        T best = all[0];
        foreach (T t in all) if (t.CompareTo(best) > 0) best = t;
        return best;
    }

    static string JwFloats(int n)
    {
        float s = 0, step = 0.1f; var f = new float[8]; double d = 0;
        for (int i = 0; i < n; i++)
        {
            s += step; f[i & 7] += s * 0.25f; d += f[i & 7] / 3f;
            if (s > 50f) s -= 49.7f;
        }
        return $"{s}|{f[3]}|{d}|{(int)(f[2] * 100)}|{MathF.Floor(f[1])}";
    }

    static unsafe int JwCalli(delegate*<int, int, int> f, int n)
    {
        int t = 0;
        for (int i = 0; i < n; i++) t = f(t, i);
        return t;
    }
    static int JwMix(int a, int b) => a * 31 + b;

    // -- exceptions ----------------------------------------------------------

    static readonly List<string> jwLog = new List<string>();

    static int JwThrows(int n) => n % 3 == 0 ? throw new JwOdd(n) : n % 3 == 1 ? int.Parse("bukan") : n;

    static string JwCatches(int n)
    {
        int odd = 0, format = 0, fine = 0, always = 0;
        for (int i = 0; i < n; i++)
        {
            try { fine += JwThrows(i); }
            catch (JwOdd e) { odd += e.Code; }
            catch (FormatException) { format++; }
            finally { always++; }
        }
        return $"{odd}|{format}|{fine}|{always}";
    }

    // `leave` through three blocks, in order, from a loop.
    static string JwLeaves(int n)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < n; i++)
        {
            try
            {
                try
                {
                    if (i == 1) continue;
                    if (i == 3) break;
                    try { sb.Append('a').Append(i); if (i == 2) goto done; }
                    finally { sb.Append('b'); }
                }
                finally { sb.Append('c'); }
            }
            finally { sb.Append('d'); }
            sb.Append('e');
            continue;
        done:
            sb.Append('!');
        }
        return sb.ToString();
    }

    // A `finally` with a loop and a `try` of its own while an exception passes
    // through it.
    static string JwPassing(int[] data)
    {
        var sb = new StringBuilder();
        for (int round = 0; round < 3; round++)
        {
            try
            {
                try { sb.Append(data[round * 4]); }
                finally
                {
                    foreach (int d in data) { try { if (d == 2) continue; sb.Append(d); } finally { sb.Append('.'); } }
                    try { throw new JwOdd(round); } catch (JwOdd e) { sb.Append(e.Code); }
                }
                sb.Append("ok");
            }
            catch (IndexOutOfRangeException) { sb.Append("luar"); }
            sb.Append('/');
        }
        return sb.ToString();
    }

    static string JwRethrow(int n)
    {
        int seen = 0; string last = "";
        for (int i = 0; i < n; i++)
        {
            try
            {
                try { JwThrows(i * 3); }
                catch (JwOdd e) when (e.Code % 2 == 0) { seen++; throw; }
                catch (JwOdd e) { seen += 100; throw new InvalidOperationException("bungkus", e); }
            }
            catch (JwOdd e) { last = e.Message; }
            catch (InvalidOperationException e) { last = e.Message + "<" + e.InnerException!.Message; }
        }
        return seen + "|" + last;
    }

    static bool JwAsk(string what, bool answer) { jwLog.Add(what); return answer; }

    // Filters see the variables as they are, may change them, and run before the
    // `finally` blocks inside.
    static string JwFilters(int n)
    {
        jwLog.Clear(); int depth = 0;
        for (int i = 0; i < n; i++)
        {
            int local = i * 10;
            try
            {
                try
                {
                    try { local++; JwThrows(i); local = -1; }
                    catch (JwOdd) when (JwAsk("p" + local, i == 3)) { jwLog.Add("P"); }
                    finally { jwLog.Add("f" + local); }
                }
                catch (Exception e) when (JwAsk("q" + e.GetType().Name[0], (depth += local) % 2 == 1)) { jwLog.Add("Q"); }
            }
            catch (Exception) { jwLog.Add("R"); }
        }
        return depth + ":" + string.Join(" ", jwLog);
    }

    static string JwNulls(int n)
    {
        int nulls = 0, casts = 0, range = 0, zero = 0, over = 0, big = 0;
        object[] things = { "a", 1, null!, new int[2] };
        for (int i = 0; i < n; i++)
        {
            try { nulls += ((string)things[i % 4]).Length; }
            catch (NullReferenceException) { nulls += 10; }
            catch (InvalidCastException) { casts++; }
            try { range += things[i % 6] == null ? 1 : 0; } catch (IndexOutOfRangeException) { range += 100; }
            try { zero += 7 / (i % 3); } catch (DivideByZeroException) { zero += 1000; }
            try { over += checked(int.MaxValue - 2 + i % 5); over = 0; } catch (OverflowException) { big++; over = 0; }
        }
        return $"{nulls}|{casts}|{range}|{zero}|{big}";
    }

    static int JwUsing(int n)
    {
        int open = 0, most = 0;
        for (int i = 0; i < n; i++)
        {
            using var a = new JwScope(() => open--); open++;
            using (new JwScope(() => open -= 2)) { open += 2; most = Math.Max(most, open); if (i % 2 == 0) continue; }
            lock (jwLog) most += i & 1;
        }
        return most * 1000 + open;
    }
    sealed class JwScope : IDisposable { readonly Action end; public JwScope(Action a) { end = a; } public void Dispose() => end(); }

    // -- nesting, and running out of room ------------------------------------

    // Compiled code calling the interpreter calling compiled code, deep.
    static int JwDeep(int n, Func<int, int> next) => n == 0 ? 0 : 1 + (n % 2 == 0 ? next(n - 1) : JwDeep(n - 1, next));
    static int JwDeeper(int n) => JwDeep(n, k => JwDeep(k, JwDeeper));

    static int JwSort(int n)
    {
        var all = Enumerable.Range(0, n).Select(i => i * 7919 % n).ToList();
        int asked = 0;
        all.Sort((a, b) => { asked++; return a.CompareTo(b); }); // a native calling back
        int wrong = 0;
        for (int i = 0; i < n; i++) if (all[i] != i) wrong++;
        return asked > n ? wrong : -1;
    }

    static IEnumerable<string> JwWalk(int depth)
    {
        if (depth == 0) { yield return "daun"; yield break; }
        try { foreach (string s in JwWalk(depth - 1)) yield return depth + s; }
        finally { jwLog.Add("tutup" + depth); }
    }

    // -- types that turn up while compiled code is running --------------------

    abstract class JwAnimal { public abstract int Legs(); public virtual string Say(int n) => "?" + n; }
    class JwCat : JwAnimal { public override int Legs() => 4; public override string Say(int n) => "meong" + n; }

    static int JwLegs(JwAnimal[] all, int n, Func<int, JwAnimal> more)
    {
        int legs = 0;
        for (int i = 0; i < n; i++)
        {
            if (i == n / 2) all[1] = more(i); // the first of its type, made by a generic method
            legs += all[i & 1].Legs() + all[i & 1].Say(i).Length;
        }
        return legs;
    }
    class JwSpider<T> : JwAnimal { public override int Legs() => 8 * typeof(T).Name.Length; public override string Say(int n) => typeof(T).Name; }

    static int JwGarbage(int n)
    {
        // Everything alive here is either in a compiled frame or lent to the
        // interpreter while the collector runs.
        string keep = "awal"; var last = new JwPoint[3]; object? box = null; int[] marks = new int[4]; int sum = 0;
        for (int i = 0; i < n; i++)
        {
            var junk = new object[20]; junk[3] = i.ToString();
            if (i % 100 == 0) { keep += (string)junk[3]; box = new JwPoint(i, 1); last[i / 100 % 3] = (JwPoint)box; }
            marks[i & 3] += junk.Length;
            if (i % 500 == 499) GC.Collect();
            sum += keep.Length & 7;
        }
        return sum + marks[1] + last[2].X + ((JwPoint)box!).Twice();
    }

    static unsafe void JitWholeChecks()
    {
        for (int warm = 0; warm < 2; warm++)
        {
            string at = warm == 0 ? "" : ", again";
            CheckStr("JIT: string literals" + at, JwText(31), "tiga0,tiga3,lima5;tiga6,tiga9,lima10;tiga12,tiga15,tiga18,lima20;tiga21,tiga24,lima25;tiga27,tiga30,");
            CheckStr("JIT: boxing and patterns" + at, JwBoxes(100), "1200|6024.5");
            CheckEq("JIT: collections of the runtime's" + at, (int)JwLists(500), 143773);
            CheckStr("JIT: variables natives write to" + at, JwRefs(300), "1|852|139153|-446");
            CheckStr("JIT: float arithmetic" + at, JwFloats(2000), "1.1992348|1578.1816|484458.39592944924|157193|1565");
            CheckEq("JIT: calls through a pointer" + at, JwCalli(&JwMix, 1000), 562641396);
            CheckStr("JIT: catch and finally" + at, JwCatches(100), "1683|33|1650|100");
            CheckStr("JIT: leaving several blocks" + at, JwLeaves(6), "a0bcdecda2bcd!cd");
            CheckStr("JIT: a finally that loops and tries" + at, JwPassing(new[] { 1, 2, 3, 4, 5, 6 }), "11..3.4.5.6.0ok/51..3.4.5.6.1ok/1..3.4.5.6.2luar/");
            CheckStr("JIT: throwing again" + at, JwRethrow(40), "2020|bungkus<odd 117");
            CheckStr("JIT: exception filters" + at, JwFilters(8), "185:p1 qJ f1 Q qF f11 R f-1 p31 P f31 qF f41 Q f-1 p61 qJ f61 R qF f71 Q");
            CheckStr("JIT: exceptions the machine raises" + at, JwNulls(60), "165|30|2010|20200|24");
            CheckEq("JIT: using and lock" + at, JwUsing(20), 13000);
            CheckEq("JIT: deep recursion through a delegate" + at, JwDeeper(600), 600);
            CheckEq("JIT: a native that calls back" + at, JwSort(300), 0);
            jwLog.Clear();
            CheckStr("JIT: iterators" + at, string.Join(",", JwWalk(3)) + string.Join(",", JwWalk(2).Take(1)) + string.Join(",", jwLog), "321daun21dauntutup1,tutup2,tutup3,tutup1,tutup2");
            CheckEq("JIT: what is alive in a hosted frame" + at, JwGarbage(3000), 31000);
        }
        CheckStr("JIT: paths that meet", JwMeet(100), "19112|2014|880|4800|2456.5");
        CheckStr("JIT: paths that meet, again", JwMeet(100), "19112|2014|880|4800|2456.5");
        CheckStr("JIT: generic types and methods", JwGenerics(200), "19905|kosong56789|100|10001|9902|Int64|Int64[]|Fern|Int321|String1|9|b");
        CheckEq("JIT: a type loaded while its caller runs", JwLegs(new JwAnimal[] { new JwCat(), new JwCat() }, 200, i => JwMake<JwPoint>()), 4840);
        CheckEq("JIT: and afterwards", JwLegs(new JwAnimal[] { new JwCat(), new JwCat() }, 200, i => JwMake<string>()), 4390);
        CheckStr("JIT: static data of a generic type", JwBox<double>.Name() + new JwBox<double>(1).Value + JwBox<double>.Name(), "Double01Double1");
        for (int warm = 0; warm < 2; warm++)
        {
            CheckStr("JIT: Math in place", JwPick(500), "1996000000|-2000000000|4286967296|4000005|5988000000000000000|-6000000000000000000|18446744073701551616|4000009|32512|65280|254|-128|2765433|58840064|1503000000000|125250000000|200000000");
            CheckStr("JIT: Math and strings, at the edges", JwEdges(14), "overOVERnullrangeTrue 145kTrue 214748364635eTrue 3OVER5bTrue over1nullaTrue 505nTrue 2147483646OVER5rangeTrue 725rangeTrue over3nullrTrue 9OVER5eTrue 214748364655bTrue 1165uTrue overOVERnullrangeTrue 1385rangeTrue ");
            CheckStr("JIT: boxes", JwCrates(5), "IBCDSUJBJSJI97 0TrueFern20007 cast null200TrueTrueTrue;IBCDSUJBJSJI100 1099511627776.6FalseFern20017 cast null200TrueTrueTrue;IBCDSUJBJSJI103 2199023255553.2TrueFern20027 cast null200TrueTrueTrue;IBCDSUJBJSJI106 3298534883329.8FalseFern20037 cast null200TrueTrueTrue;IBCDSUJBJSJI109 4398046511106.4TrueFern20047 cast null200TrueTrueTrue;");
        }
        CheckStr("casts to arrays", ArrayKinds(), "Int32[] int[]; UInt32[] int[]; Int32[][] int[][] object[]; Int32[][][] object[]; String[] object[] string[] IComparable[]; String[][] object[]; Object[] object[]; JwTree[] enum[] byte[]; SByte[] enum[] byte[]; UInt64[] long[]; List`1[] object[] List[]; JwOdd[] object[]; String[] object[] string[] IComparable[]; String[] object[] string[] IComparable[];  grid; 22Falseno24");
        CheckStr("a finally that waits for another", FinallyNest(), "20 in f xy =0 21 f xy =1 22 in f xy 23 in f xy =40 ");
        CheckStr("a filter asked once", FilterOnce(), "ask f g caught");
    }

    // `throw;` after a handler inside the handler threw, and a `finally` left
    // by an exception of its own while another was waiting.
    static string FinallyNest()
    {
        var sb = new StringBuilder();
        for (int i = 0; i < 4; i++)
        {
            try
            {
                try { throw new JwOdd(i); }
                catch (JwOdd)
                {
                    try { try { throw new JwOdd(10 + i); } catch (JwOdd) { throw new JwOdd(20 + i); } }
                    catch (JwOdd e) { sb.Append(e.Code).Append(' '); }
                    if (i == 1) throw;
                    try { if (i == 2) continue; }
                    finally { try { throw new JwOdd(30); } catch (JwOdd) { sb.Append("in "); } }
                    throw;
                }
                finally
                {
                    try { sb.Append("f "); if (i == 3) throw new JwOdd(40); }
                    finally { foreach (char c in "xy") sb.Append(c); sb.Append(' '); }
                }
            }
            catch (JwOdd e) { sb.Append('=').Append(e.Code).Append(' '); }
        }
        return sb.ToString();
    }

    static void FilterThrough()
    {
        try { try { throw new JwOdd(1); } finally { jwLog.Add("f"); } }
        catch (JwOdd) when (JwAsk("ask", false)) { }
        finally { jwLog.Add("g"); }
    }
    static string FilterOnce()
    {
        jwLog.Clear();
        try { FilterThrough(); } catch (JwOdd) { jwLog.Add("caught"); }
        return string.Join(" ", jwLog);
    }
    // -- paths that meet with different things on the stack --------------------

    static readonly IntPtr jwHandle = (IntPtr)40;
    static readonly int[] jwFlat = { 1, 2, 3 };
    static readonly int[][] jwJagged = { new[] { 4, 5 }, new[] { 6 } };
    static readonly List<int> jwList = new List<int> { 7, 8, 9, 10 };
    static int[]? jwNone;
    static DateTime jwWhen = new DateTime(2026, 12, 23);

    static int JwCount(string s, object o, int i) => s.Length + i + o switch { int[] a => a.Length, int[][] j => 10 * j.Length, string t => 100 * t.Length, null => 1000, _ => 5 };
    static string JwMeet(int n)
    {
        long a = 0, b = 0, c = 0, d = 0; double e = 0;
        for (int i = 0; i < n; i++)
        {
            a += JwCount("ab", i % 3 == 0 ? jwFlat : i % 3 == 1 ? "teks" : jwJagged, i);
            IEnumerable<int> all = i % 4 == 0 ? jwList : jwNone ?? jwFlat;
            foreach (int v in all) b += v;
            Array one = i % 2 == 0 ? jwJagged : jwFlat;
            c += one.Length * (i & 7);
            IntPtr p = i % 5 == 0 ? jwHandle : (IntPtr)i;
            d += (long)p;
            e += (i % 3 == 0 ? jwWhen : new DateTime(2000, 1, 1 + i % 28)).Day + (i % 7 == 0 ? i : 0.5);
            jwNone = i % 6 == 0 ? new[] { i } : null;
        }
        return $"{a}|{b}|{c}|{d}|{e}";
    }
    // An array is what it holds: `int[][]` is not an `int[]`.
    static string ArrayKind(object o) => o.GetType().Name + (o is int[] ? " int[]" : "") + (o is int[][] ? " int[][]" : "") + (o is object[] ? " object[]" : "")
        + (o is string[] ? " string[]" : "") + (o is JwTree[] ? " enum[]" : "") + (o is byte[] ? " byte[]" : "") + (o is long[] ? " long[]" : "") + (o is List<int>[] ? " List[]" : "") + (o is IComparable[] ? " IComparable[]" : "");
    static string ArrayKinds()
    {
        object[] all = { new int[1], new uint[1], jwJagged, new int[1][][], new string[1], new string[1][], new object[1], new JwTree[1], new sbyte[1], new ulong[1],
            new List<int>[1], new JwOdd[1], "a b".Split(' '), new List<string> { "a" }.ToArray(), new int[2, 2] };
        var sb = new StringBuilder();
        foreach (object o in all) sb.Append(o is int[,] ? " grid" : ArrayKind(o)).Append("; ");
        sb.Append(((JwTree[])Enum.GetValues(typeof(JwTree))).Length).Append(((string[])(object)Enum.GetNames(typeof(JwTree))).Length).Append(new int[2, 2] is object g && g is int[]);
        try { sb.Append(((string[])(object)new int[1]).Length); } catch (InvalidCastException) { sb.Append("no"); }
        return sb.Append(((object[])(object)jwJagged).Length).Append(((int[])(object)new uint[4]).Length).ToString();
    }
    // -- the natives compiled code does itself --------------------------------

    static string JwPick(int n)
    {
        int a = int.MinValue, b = int.MaxValue; uint c = 0, d = uint.MaxValue; long e = long.MinValue, f = long.MaxValue; ulong g = 0, h = ulong.MaxValue;
        short s = short.MinValue; ushort us = 0; byte y = 0; sbyte sb = sbyte.MaxValue; int near = int.MaxValue, abs = 0; long labs = 0; double dabs = 0; float fabs = 0;
        for (int i = 0; i < n; i++)
        {
            int k = (i * 7919 % 1000 - 500) * 4000000;
            a = Math.Max(a, k); b = Math.Min(k, b); c = Math.Max(c, (uint)k); d = Math.Min(d, (uint)k + 5u);
            e = Math.Max(e, k * 3000000000L); f = Math.Min(f, k * 3000000000L); g = Math.Max(g, (ulong)k); h = Math.Min(h, (ulong)k + 9);
            s = Math.Max(s, (short)k); us = Math.Max(us, (ushort)k); y = Math.Max(y, (byte)(k >> 7)); sb = Math.Min(sb, (sbyte)(k >> 7));
            near = Math.Min(near, Math.Abs(k - 1234567)); abs ^= Math.Abs(k); labs += Math.Abs(k * 3L); dabs += Math.Abs(k * 0.25); fabs = Math.Max(fabs, Math.Abs(k * 0.1f));
        }
        return $"{a}|{b}|{c}|{d}|{e}|{f}|{g}|{h}|{s}|{us}|{y}|{sb}|{near}|{abs}|{labs}|{dabs}|{fabs}";
    }

    static string JwEdges(int n)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < n; i++)
        {
            try { sb.Append(Math.Abs(i % 2 == 0 ? int.MinValue + (i & 2) : -i)); } catch (OverflowException) { sb.Append("over"); }
            try { sb.Append(Math.Abs(i % 3 == 0 ? long.MinValue : i - 5L)); } catch (OverflowException) { sb.Append("OVER"); }
            string? text = i % 4 == 0 ? null : "kebun";
            try { sb.Append(text!.Length); } catch (NullReferenceException) { sb.Append("null"); }
            try { sb.Append((text ?? "raya")[i % 7 - 1]); } catch (IndexOutOfRangeException) { sb.Append("range"); }
            sb.Append(1 / Math.Abs(i % 2 == 0 ? -0.0 : 0.5) > 0).Append(' ');
        }
        return sb.ToString();
    }

    static string JwCrates(int n)
    {
        var sb = new StringBuilder(); object? last = null; object[] all = new object[12];
        for (int i = 0; i < n; i++)
        {
            all[0] = i; all[1] = (byte)i; all[2] = (char)('a' + i); all[3] = i * 0.5; all[4] = i * 0.1f; all[5] = (ulong)i << 40; all[6] = (JwTree)200; all[7] = i % 2 == 0;
            all[8] = new JwPoint(i, 2); all[9] = (sbyte)-i; all[10] = new JwPair<int>(i, 7); all[11] = (int?)i;
            foreach (object o in all) { sb.Append(o.GetType().Name[0]); last = o; }
            int sum = (int)all[0] + (byte)all[1] + (char)all[2] + (sbyte)all[9] + (int)last!; double d = (double)all[3] + (float)all[4] + (ulong)all[5];
            sb.Append(sum).Append(' ').Append(d).Append((bool)all[7]).Append((JwTree)all[6]).Append((byte)(JwTree)all[6]).Append(((JwPoint)all[8]).X).Append(((JwPair<int>)all[10]).Swap().A);
            try { sb.Append((long)all[0]); } catch (InvalidCastException) { sb.Append(" cast"); }
            try { all[1] = null!; sb.Append((byte)all[1]); } catch (NullReferenceException) { sb.Append(" null"); }
            try { sb.Append((byte)all[6]); } catch (InvalidCastException) { sb.Append(" cast"); }
            sb.Append(all[0].Equals(i)).Append(ReferenceEquals(all[0], all[0])).Append(object.Equals(all[3], i * 0.5)).Append(';');
        }
        return sb.ToString();
    }
    static JwAnimal JwMake<T>() => new JwSpider<T>();
}
