using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace Conformance;

// Exception.StackTrace and Exception.ToString: which calls are listed, in what
// order and in what words, whether they were interpreted or compiled. The
// expected values were produced by dotnet.

static partial class Program
{
    class TrPlain : Exception { }
    class TrSaid : Exception { public override string Message => "said so"; }
    class TrOwn : Exception
    {
        public int Code = 5;
        public TrOwn(string m, Exception i) : base(m, i) { }
        public override string ToString() => "[" + Code + " " + base.ToString() + "]";
    }
    class TrBag<T>
    {
        readonly T[] items = new T[2];
        [MethodImpl(MethodImplOptions.NoInlining)] public T Get(int at) => items[at];
        [MethodImpl(MethodImplOptions.NoInlining)] public static U Pick<U>(U[] of, int at) => of[at];
    }

    [MethodImpl(MethodImplOptions.NoInlining)] static int TrIndex(int[] a, int i) => a[i];
    [MethodImpl(MethodImplOptions.NoInlining)] static int TrThrough(int[] a, int i, string s) { int r = TrIndex(a, i); return r + s.Length; }
    [MethodImpl(MethodImplOptions.NoInlining)] static void TrDown(int n) { if (n == 0) throw new TrSaid(); TrDown(n - 1); }
    [MethodImpl(MethodImplOptions.NoInlining)] static void TrThrow() { throw new InvalidOperationException("here"); }
    [MethodImpl(MethodImplOptions.NoInlining)] static void TrAgain() { try { TrThrow(); } catch (Exception) { throw; } }
    [MethodImpl(MethodImplOptions.NoInlining)] static void TrAnew() { try { TrThrow(); } catch (Exception e) { throw e; } }
    [MethodImpl(MethodImplOptions.NoInlining)] static void TrFinally(int[] n) { try { TrDown(n[0]); } finally { n[0]++; } }
    [MethodImpl(MethodImplOptions.NoInlining)] static void TrStored(Exception e) { throw e; }
    [MethodImpl(MethodImplOptions.NoInlining)] static int TrDivide(int a, int b) => a / b;
    [MethodImpl(MethodImplOptions.NoInlining)] static int TrChecked(int a) => checked(a + 1);
    [MethodImpl(MethodImplOptions.NoInlining)] static int TrNull(string s) => s.Length;
    [MethodImpl(MethodImplOptions.NoInlining)] static int[] TrCast(object o) => (int[])o;
    [MethodImpl(MethodImplOptions.NoInlining)] static ref int TrRef(ref int[] a, int at) => ref a[at];
    [MethodImpl(MethodImplOptions.NoInlining)] static int TrParse(string s) => int.Parse(s);
    [MethodImpl(MethodImplOptions.NoInlining)] static IEnumerable<int> TrSeq(int n) { yield return n; if (n > 0) throw new TrPlain(); }
    [MethodImpl(MethodImplOptions.NoInlining)] static int TrLoop(int n) { int s = 0; for (int i = n; i >= -1; i--) s += TrDivide(n, i); return s; }
    static async Task<int> TrAsync(int n) { await Task.Yield(); if (n > 0) throw new TrPlain(); return n; }
    static async Task<int> TrAwaits(int n) { int r = await TrAsync(n); return r + 1; }

    // What `run` threw, one line for each call down to the one that made it.
    // Paths and line numbers go, and so does what this fixture is called.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static string TrOf(Action run, bool whole = false)
    {
        try { run(); return "nothing"; }
        catch (Exception e)
        {
            var lines = (whole ? e.ToString() : e.StackTrace).Split('\n').Select(l =>
            {
                l = l.TrimEnd('\r');
                int at = l.IndexOf(") in ");
                return (at < 0 ? l : l.Substring(0, at + 1) + (l.EndsWith("]") ? "]" : "")).Replace("Conformance.Program.", "").Replace("   at ", "");
            }).Where(l => !l.StartsWith("TrOf") && !l.Contains("<>c") && !l.Contains("System."));
            return string.Join("|", lines);
        }
    }

    static void TraceChecks()
    {
        Check("trace: " + "a new exception has no trace", new TrPlain().StackTrace == null);
        Check("trace: " + "nor one the framework names", new ArgumentException("x").StackTrace == null);
        CheckStr("trace: the message of one without any", new TrPlain().Message, "Exception of type 'Conformance.Program+TrPlain' was thrown.");
        CheckStr("trace: null is no message", new Exception(null).Message, "Exception of type 'System.Exception' was thrown.");
        CheckStr("trace: but an empty one is", new Exception("").Message, "");
        CheckStr("trace: ToString without a trace", new TrSaid().ToString(), "Conformance.Program+TrSaid: said so");
        CheckStr("trace: ToString that asks its base", new TrOwn("m", null).ToString(), "[5 Conformance.Program+TrOwn: m]");
        for (int round = 0; round < 40; round++)
        {
            // Cold at first, and compiled by the end.
            if (round != 0 && round != 39) { TrOf(() => TrThrough(new int[1], 5, "")); TrOf(() => TrDown(3)); TrOf(TrAgain); TrOf(TrAnew); TrOf(() => TrFinally(new int[1])); TrOf(() => TrChecked(int.MaxValue)); TrOf(() => TrCast("")); TrOf(() => TrNull(null)); TrOf(() => TrBag<string>.Pick(new int[1], 1)); continue; }
            string w = round == 0 ? "" : " (compiled)";
            CheckStr("trace: an index" + w, TrOf(() => TrThrough(new int[1], 5, "")), "TrIndex(Int32[] a, Int32 i)|TrThrough(Int32[] a, Int32 i, String s)");
            CheckStr("trace: a method that calls itself" + w, TrOf(() => TrDown(2)), "TrDown(Int32 n)|TrDown(Int32 n)|TrDown(Int32 n)");
            CheckStr("trace: throw;" + w, TrOf(TrAgain), "TrThrow()|TrAgain()");
            CheckStr("trace: throw e;" + w, TrOf(TrAnew), "TrAnew()");
            CheckStr("trace: through a finally" + w, TrOf(() => TrFinally(new int[1])), "TrDown(Int32 n)|TrFinally(Int32[] n)");
            CheckStr("trace: a division in a loop" + w, TrOf(() => TrLoop(3)), "TrDivide(Int32 a, Int32 b)|TrLoop(Int32 n)");
            CheckStr("trace: an overflow" + w, TrOf(() => TrChecked(int.MaxValue)), "TrChecked(Int32 a)");
            CheckStr("trace: a null receiver" + w, TrOf(() => TrNull(null)), "TrNull(String s)");
            CheckStr("trace: a cast" + w, TrOf(() => TrCast("x")), "TrCast(Object o)");
            CheckStr("trace: a ref" + w, TrOf(() => { var a = new int[1]; TrRef(ref a, 3) = 1; }), "TrRef(Int32[]& a, Int32 at)");
            CheckStr("trace: a native half" + w, TrOf(() => TrParse("z")), "TrParse(String s)");
            CheckStr("trace: a generic type" + w, TrOf(() => new TrBag<string>().Get(7)), "Conformance.Program.TrBag`1.Get(Int32 at)".Replace("Conformance.Program.", ""));
            CheckStr("trace: a generic method" + w, TrOf(() => TrBag<string>.Pick(new int[1], 1)), "TrBag`1.Pick[U](U[] of, Int32 at)");
            CheckStr("trace: an iterator" + w, TrOf(() => { foreach (int x in TrSeq(1)) { } }), "TrSeq(Int32 n)+MoveNext()");
            CheckStr("trace: an async method" + w, TrOf(() => TrAwaits(1).GetAwaiter().GetResult()), "TrAsync(Int32 n)|TrAwaits(Int32 n)");
            Exception kept = null;
            try { TrDown(1); } catch (Exception e) { kept = e; }
            CheckStr("trace: one that was kept" + w, TrOf(() => TrStored(kept)), "TrStored(Exception e)");
            CheckStr("trace: one behind another" + w, TrOf(() => { try { TrDown(0); } catch (Exception e) { throw new TrOwn("m", e); } }, true),
                "[5 Conformance.Program+TrOwn: m| ---> Conformance.Program+TrSaid: said so|TrDown(Int32 n)|   --- End of inner exception stack trace ---");
        }
    }
}
