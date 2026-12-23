using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;

namespace Conformance;

// Loops that are taken over by compiled code while they run. The methods have a
// line of decimal arithmetic in loops that never run, which looks like so much
// work for the interpreter that they are not compiled when they are called; and
// then they go round another loop a few thousand times. The expected values were
// produced by dotnet.

static partial class Program
{
    struct LpVec { public double X, Y; public int N; public LpVec(double x, double y, int n) { X = x; Y = y; N = n; } }
    class LpNode { public LpNode Next; public int Value; public string Name; }
    class LpMade
    {
        public readonly long Sum; public readonly string Text;
        public LpMade(int n, StringBuilder talk)
        {
            talk.Append("made ").Append(n).Append(';').Append(n + 1).Append(';').Append("x").Append('y');
            long s = 0;
            for (int i = 0; i < n; i++) s = s * 3 + i;
            Sum = s; Text = talk.ToString();
        }
    }
    struct LpBuilt { public long Sum; public LpBuilt(int n, StringBuilder t) { t.Append(n).Append(1).Append(2).Append(3).Append(4); long s = 1; for (int i = 1; i < n; i++) s = s * 7 + i; Sum = s; } }
    class LpBox<T>
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static string Count(T[] items, T odd, StringBuilder t)
        {
            t.Append(typeof(T).Name).Append(items.Length).Append(odd).Append('/').Append(1).Append(2).Append(3);
            int n = 0, h = 7;
            for (int i = 0; i < 3000; i++) { h = h * 31 + i; if ((h & 7) == 3) n += items.Length; }
            return t.Append(n).Append(h).Append(typeof(T).Name).ToString();
        }
    }

    // What has been said before the loop counts as work for the interpreter.
    static void LpTalk(StringBuilder t, string who) { t.Append(who).Append(':'); }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static string LpPlain(int n)
    {
        decimal m = n; while (n < 0) while (m < 0) while (m < 1) { m = m * m + m * m - m; m = m * m + m * m - m; m = m * m + m * m - m; }
        var t = new StringBuilder(); LpTalk(t, "a"); LpTalk(t, "b"); LpTalk(t, "c"); LpTalk(t, "d"); LpTalk(t, "e"); LpTalk(t, "f");
        long l = 5; int k = 3; double d = 1.5; float f = 0.25f; byte b = 200; short h = -5; bool flip = false; char c = 'a'; uint u = 4000000000; ulong w = 1UL << 63;
        var v = new LpVec(1, 2, 3); var dead = new LpVec(9, 9, 9); int[] a = { 1, 2, 3, 4, 5 }; string s = "kept"; object o = l; var names = new[] { "x", "yy", "zzz" };
        t.Append(dead.N).Append(dead.X);
        for (int i = 0; i < n; i++)
        {
            l = l * 31 + i; k ^= i; d += i * 0.5; f = f * 0.5f + i; b += 3; h -= 7; flip = !flip; c = (char)('a' + i % 26); u += 5; w ^= (ulong)l;
            v.X += v.Y; v.N += a[i % a.Length]; a[i % 5] += names[i % 3].Length;
        }
        return t.Append(l).Append('|').Append(k).Append('|').Append(d).Append('|').Append(f).Append('|').Append(b).Append('|').Append(h).Append('|').Append(flip).Append(c).Append(u).Append('|').Append(w)
            .Append('|').Append(v.X).Append('|').Append(v.N).Append('|').Append(a[0] + a[4]).Append(s).Append(o).ToString();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static string LpPointers(int n)
    {
        decimal m = n; while (n < 0) while (m < 0) while (m < 1) { m = m * m + m * m - m; m = m * m + m * m - m; m = m * m + m * m - m; }
        var t = new StringBuilder(); LpTalk(t, "a"); LpTalk(t, "b"); LpTalk(t, "c"); LpTalk(t, "d"); LpTalk(t, "e"); LpTalk(t, "f");
        int x = 1, y = 2; int[] a = new int[4]; var node = new LpNode { Value = 5 };
        ref int r = ref x; ref int q = ref a[2]; ref int p = ref node.Value;
        t.Append(r).Append(q).Append(p);
        for (int i = 0; i < n; i++) { y += i; x += 2; if (i == n / 2) { r += y; r = ref y; } }
        r++; q += x; p += y;
        Span<int> span = a; ref int z = ref x;
        for (int i = 0; i < n; i++) { z += i; y ^= x; if (i % 1000 == 0) span[i & 3] += 1; }
        return t.Append(x).Append('|').Append(y).Append('|').Append(a[2]).Append('|').Append(a[0]).Append('|').Append(node.Value).ToString();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static string LpNested(int n)
    {
        decimal m = n; while (n < 0) while (m < 0) while (m < 1) { m = m * m + m * m - m; m = m * m + m * m - m; m = m * m + m * m - m; }
        var t = new StringBuilder(); LpTalk(t, "a"); LpTalk(t, "b"); LpTalk(t, "c"); LpTalk(t, "d");
        long total = 0;
        for (int i = 0; i < 6; i++)
        {
            t.Append(i).Append('=');
            for (int j = 0; j < n; j++) { total += i * j; if ((total & 1023) == 1000) total++; }
            t.Append(total).Append(',');
            int k = 0;
            while (true) { if (++k > n) break; if (k % 3 == 0) continue; total ^= k; }
        }
        return t.Append(total).ToString();
    }

    [MethodImpl(MethodImplOptions.NoInlining)] static void LpBoom(int i, int at) { if (i == at) throw new InvalidOperationException("at " + i); }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void LpCatches(int n, int[] seen, StringBuilder t)
    {
        decimal m = n; while (n < 0) while (m < 0) while (m < 1) { m = m * m + m * m - m; m = m * m + m * m - m; m = m * m + m * m - m; }
        LpTalk(t, "a"); LpTalk(t, "b"); LpTalk(t, "c"); LpTalk(t, "d"); LpTalk(t, "e");
        long s = 0;
        try
        {
            for (int i = 0; i < n; i++)
            {
                s = s * 5 + i;
                try { LpBoom(i, 1500); s += 2; }
                catch (InvalidOperationException e) when (e.Message.Length == 7) { t.Append(e.Message).Append(s); }
                finally { s ^= 3; }
                if (i == n - 5) seen[seen.Length] = 1;
            }
        }
        catch (IndexOutOfRangeException) { t.Append("outer").Append(s); }
        finally { t.Append("finally"); s++; }
        try { throw new Exception("x"); }
        catch (Exception e) { for (int i = 0; i < n; i++) s = s * 3 + i; t.Append(e.Message); }
        for (int i = 0; i < n; i++) { s -= i; if (i == n - 1) { t.Append(s); LpBoom(i, i); } }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void LpThrows(int n, StringBuilder t)
    {
        decimal m = n; while (n < 0) while (m < 0) while (m < 1) { m = m * m + m * m - m; m = m * m + m * m - m; m = m * m + m * m - m; }
        LpTalk(t, "a"); LpTalk(t, "b"); LpTalk(t, "c"); LpTalk(t, "d"); LpTalk(t, "e");
        int s = 0;
        for (int i = 0; ; i++) { s += 100 / (n - i); }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int LpRecurse(int depth, StringBuilder t)
    {
        decimal m = depth; while (depth < 0) while (m < 0) while (m < 1) { m = m * m + m * m - m; m = m * m + m * m - m; m = m * m + m * m - m; }
        t.Append(depth).Append(',').Append(depth + 1).Append(',').Append(depth + 2).Append(',').Append(depth + 3).Append(';');
        int s = depth;
        for (int i = 0; i < 2500; i++) { s = s * 17 + i; if (i == 2000 && depth > 0) s += LpRecurse(depth - 1, t); }
        return s;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static LpVec LpStruct(int n, StringBuilder t, LpVec v, ref int count)
    {
        t.Append(v.N).Append(v.X).Append(v.Y).Append(n).Append(1).Append(2);
        v.N++;
        for (int i = 0; i < n; i++) { v.X += 0.5; v.N += i & 1; count++; }
        return v;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int? LpMaybe(int n, StringBuilder t, int? from)
    {
        t.Append(from).Append(1).Append(2).Append(3).Append(4).Append(5);
        int s = 0;
        for (int i = 0; i < n; i++) s += i ^ (s >> 2);
        return from.HasValue ? from + s : null;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static string LpGarbage(int n)
    {
        decimal m = n; while (n < 0) while (m < 0) while (m < 1) { m = m * m + m * m - m; m = m * m + m * m - m; m = m * m + m * m - m; }
        var t = new StringBuilder(); LpTalk(t, "a"); LpTalk(t, "b"); LpTalk(t, "c"); LpTalk(t, "d"); LpTalk(t, "e");
        var list = new LpNode { Name = "first" }; var kept = new List<LpNode> { list }; string last = "none";
        for (int i = 0; i < n; i++)
        {
            var x = new LpNode { Next = list, Value = i }; list = x;
            if (i % 500 == 0) { list.Next = null; last = "at " + i; GC.Collect(); }
        }
        int length = 0; for (var x = list; x != null; x = x.Next) length += x.Value & 3;
        return t.Append(length).Append(last).Append(kept[0].Name).ToString();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static string LpSwitch(int n)
    {
        decimal m = n; while (n < 0) while (m < 0) while (m < 1) { m = m * m + m * m - m; m = m * m + m * m - m; m = m * m + m * m - m; }
        var t = new StringBuilder(); LpTalk(t, "a"); LpTalk(t, "b"); LpTalk(t, "c"); LpTalk(t, "d"); LpTalk(t, "e");
        int state = 0, a = 0, b = 1;
        do
        {
            switch (state)
            {
                case 0: a += b; state = 1; break;
                case 1: b ^= a; state = 2; break;
                case 2: (a, b) = (b, a); state = a % 2 == 0 ? 0 : 3; break;
                default: state = 0; a -= 7; continue;
            }
        } while (--n > 0);
        return t.Append(a).Append('|').Append(b).Append('|').Append(state).ToString();
    }

    static void LoopChecks()
    {
        for (int round = 0; round < 2; round++)
        {
            string w = round == 0 ? "" : ", again";
            CheckStr("loop: every kind of local" + w, LpPlain(4001), "a:b:c:d:e:f:99186765805254878827|4003|4001001.5|7998|171|-28012|Truew4000020005|1241270514295766939|8003|3209071|3207kept5");
            CheckStr("loop: pointers from before it" + w, LpPointers(3001), "a:b:c:d:e:f:1055633255|6942088|1131755|4|4501508");
            CheckStr("loop: inside another" + w, LpNested(1500), "a:b:c:d:0=0,1=1124792,2=3373785,3=6746004,4=11242481,5=16863217,16862701");
            var t = new StringBuilder();
            try { LpCatches(3000, new int[1], t); } catch (InvalidOperationException e) { t.Append(e.Message); }
            CheckStr("loop: handlers around and inside" + w, t.ToString(), "a:b:c:d:e:at 15004563824241712455814outer-5991631431820516468finallyx7308390497961803429at 2999");
            t.Clear(); string trace = "";
            try { LpThrows(2200, t); } catch (DivideByZeroException e) { trace = e.StackTrace.Substring(0, e.StackTrace.IndexOf(')') + 1).Trim(); }
            CheckStr("loop: leaving with an exception" + w, t + trace, "a:b:c:d:e:at Conformance.Program.LpThrows(Int32 n, StringBuilder t)");
            var made = new LpMade(5000, new StringBuilder());
            CheckStr("loop: in a constructor" + w, made.Sum + made.Text, "6740895397841801764made 5000;5001;xy");
            CheckStr("loop: in a struct's constructor" + w, new LpBuilt(3000, new StringBuilder()).Sum.ToString(), "-3390664302835499821");
            CheckStr("loop: in a method of a generic type" + w, LpBox<int>.Count(new int[3], 5, new StringBuilder()) + LpBox<string>.Count(new string[2], "s", new StringBuilder()), "Int3235/12311281352899811Int32String2s/1237521352899811String");
            t.Clear();
            CheckStr("loop: that calls its own method" + w, LpRecurse(3, t) + t.ToString(), "20214004783,4,5,6;2,3,4,5;1,2,3,4;0,1,2,3;");
            t.Clear(); int count = 0; var v = LpStruct(2500, t, new LpVec(1, 2, 3), ref count);
            CheckStr("loop: struct arguments and result" + w, t.ToString() + v.X + "|" + v.N + "|" + count, "3122500121251|1254|2500");
            t.Clear();
            CheckStr("loop: a result only the interpreter holds" + w, LpMaybe(3000, t, 4) + "|" + LpMaybe(3000, t, null) + t, "-1644066050|41234512345");
            CheckStr("loop: collections" + w, LpGarbage(4000), "a:b:c:d:e:750at 3500first");
            CheckStr("loop: a state machine" + w, LpSwitch(5000), "a:b:c:d:e:1|0|2");
        }
    }
}
