using System;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace Conformance;

// Structs, managed pointers, virtual calls, statics, casts and the rest of what
// a method can be made of, compiled. Every helper loops or is called often
// enough to be compiled, and every expected value is .NET's.
// Public, and not nested: a type made by Reflection.Emit implements it.
public interface IJsScore { int Score(int x); }
public interface IJsStep { int Step(int x); }

static partial class Program
{
    const MethodImplOptions Apart = MethodImplOptions.NoInlining;

    // -- structs -------------------------------------------------------------

    struct JsVec
    {
        public double X, Y;
        public JsVec(double x, double y) { X = x; Y = y; }
        public double Dot(JsVec o) => X * o.X + Y * o.Y;
        public JsVec Plus(JsVec o) => new JsVec(X + o.X, Y + o.Y);
        public void Scale(double k) { X *= k; Y *= k; }
        public static JsVec operator -(JsVec a, JsVec b) => new JsVec(a.X - b.X, a.Y - b.Y);
    }

    struct JsBody
    {
        public JsVec At, Speed;
        public byte Tag; public short Low; public bool On; public char Sign; public ulong Wide;
        public JsLink Owner;
        public int[] Data;
        [MethodImpl(Apart)] public void Step(double dt) { At = At.Plus(new JsVec(Speed.X * dt, Speed.Y * dt)); Tag += 200; Low -= 30000; On = !On; Sign++; Wide = Wide * 3 + 1; }
        [MethodImpl(Apart)] public int Sum() { int s = 0; for (int i = 0; i < Data.Length; i++) s += Data[i]; return s + Tag + Low + Sign; }
        [MethodImpl(Apart)] public JsBody Renamed(char c) { var b = this; b.Sign = c; return b; }
    }

    enum JsTint : byte { None, Red = 5, Blue = 250 }
    enum JsHuge : long { Small = -1, Big = 1L << 40 }

    struct JsCell { public JsTint Tint; public JsHuge Size; public uint Bits; public JsTint Next() => Tint == JsTint.Red ? JsTint.Blue : JsTint.Red; }

    class JsLink
    {
        public JsVec Pos; public JsBody Body; public JsLink Next; public int N; public double Mass; public int[] Row; public string Name;
        [MethodImpl(Apart)] public double Pull() => Pos.Dot(Body.At) + Mass;
        [MethodImpl(Apart)] public void Push(double k) { Pos.Scale(k); Body.At = Pos; Body.Speed.X += k; N++; }
        [MethodImpl(Apart)] public JsVec Where() => Pos;
    }

    [MethodImpl(Apart)] static double JsWalk(int n)
    {
        var p = new JsVec(1, 2); var q = default(JsVec); double sum = 0;
        for (int i = 0; i < n; i++)
        {
            q = p.Plus(new JsVec(i, -i)) - q;
            q.Scale(0.5);
            var kept = q; kept.X = 100;             // a copy, not an alias
            sum += q.Dot(p) + kept.X;
        }
        return sum;
    }

    [MethodImpl(Apart)] static JsVec JsBump(ref JsVec v) { v.X += 10; return v; }
    [MethodImpl(Apart)] static double JsOrder(JsVec v) => v.X * 1000 + JsPair(v, JsBump(ref v), v);
    [MethodImpl(Apart)] static double JsPair(JsVec a, JsVec b, JsVec c) => a.X * 100 + b.X * 10 + c.X;
    [MethodImpl(Apart)] static double JsGrows(JsVec v) { v.Scale(3); v = v.Plus(v); return v.X; }

    [MethodImpl(Apart)] static string JsBodies()
    {
        var b = new JsBody { Speed = new JsVec(1, -1), Data = new[] { 1, 2, 3 }, Sign = 'a', Wide = ulong.MaxValue / 2 };
        var other = b.Renamed('z');
        for (int i = 0; i < 40; i++) b.Step(0.25);
        return b.At.X + " " + b.At.Y + " " + b.Tag + " " + b.Low + " " + b.On + " " + (int)b.Sign + " " + b.Wide + " " + b.Sum() + " " + other.Sign + other.Tag;
    }

    [MethodImpl(Apart)] static double JsHeap(int n)
    {
        var l = new JsLink { Pos = new JsVec(1, 1), Mass = 0.5, N = 3 };
        l.Body.Data = new int[] { 4, 5 };
        double sum = 0;
        for (int i = 0; i < n; i++) { l.Push(1.5); sum += l.Pull() + l.Where().Y; if (l.Pos.X > 1e6) l.Pos = new JsVec(0.001, 0.002); }
        l.Body.Step(2);
        return sum + l.N + l.Body.Speed.X + l.Body.At.X + l.Body.Sum();
    }

    [MethodImpl(Apart)] static long JsCells(int n)
    {
        var c = new JsCell { Tint = JsTint.Red, Size = JsHuge.Small, Bits = 0xFFFFFFF0 };
        long sum = 0;
        for (int i = 0; i < n; i++)
        {
            c.Tint = c.Next(); c.Bits += 3; c.Size = c.Size == JsHuge.Big ? JsHuge.Small : JsHuge.Big;
            sum += (int)c.Tint + (long)c.Size / 1000 + c.Bits / 7 + (c.Bits > 0x80000000 ? 1 : 0);
        }
        return sum;
    }

    // -- managed pointers ----------------------------------------------------

    static int s_js; static double s_jsD = 1.5; static JsVec s_jsVec; static JsLink s_jsLink; static int[] s_jsRow;

    [MethodImpl(Apart)] static void JsSwap(ref int a, ref int b) { int t = a; a = b; b = t; }
    [MethodImpl(Apart)] static bool JsHalve(int n, out int half, out double exact) { half = n / 2; exact = n / 2.0; return n % 2 == 0; }
    [MethodImpl(Apart)] static void JsFill(ref byte b, ref short s, ref bool f, ref char c, ref long l, ref ulong u) { b += 250; s = (short)(s * 3); f = !f; c++; l -= 5; u = ~u; }
    [MethodImpl(Apart)] static int JsAliased(ref int x, JsLink l) { x = 7; int before = l.N; l.N = 20; return before * 100 + x; }
    [MethodImpl(Apart)] static int JsAliasedStatic(ref int x) { x = 7; int before = s_js; s_js = 20; return before * 100 + x; }
    [MethodImpl(Apart)] static int JsTwice(ref int x, ref int y) { x += 1; y *= 10; return x; }
    [MethodImpl(Apart)] static int JsThrows(ref int x, int by) { x = 41; int r = 10 / by; x = 42; return r; }
    [MethodImpl(Apart)] static double JsIn(in JsVec v, ref JsBody b) { b.At = v; b.Speed.Y = v.X; return v.X + b.At.Y; }

    static string JsRefs()
    {
        int a = 1, b = 2; long total = 0;
        for (int i = 0; i < 50; i++) { JsSwap(ref a, ref b); total += a * 3 + b; }
        var arr = new[] { 5, 6, 7 };
        for (int i = 0; i < 50; i++) { JsSwap(ref arr[0], ref arr[2]); JsSwap(ref arr[0], ref a); }
        string s = a + "," + b + "," + total + "," + arr[0] + arr[1] + arr[2];
        for (int i = 0; i < 50; i++) { bool even = JsHalve(i, out int h, out double e); total += h + (even ? 1 : 0) + (long)(e * 4); }
        byte by = 1; short sh = 5; bool f = false; char c = 'A'; long l = 3; ulong u = 9;
        for (int i = 0; i < 41; i++) JsFill(ref by, ref sh, ref f, ref c, ref l, ref u);
        s += " " + total + " " + by + " " + sh + " " + f + " " + c + " " + l + " " + u;
        var link = new JsLink();
        int x1 = 0, x2 = 0, x3 = 0;
        for (int i = 0; i < 40; i++) { link.N = 1; x1 = JsAliased(ref link.N, link); s_js = 1; x2 = JsAliasedStatic(ref s_js); int one = 3; x3 = JsTwice(ref one, ref one) + one; }
        s += " " + x1 + " " + link.N + " " + x2 + " " + s_js + " " + x3;
        int seen = 0; string kind = "";
        for (int i = 0; i < 40; i++) { seen = 0; try { JsThrows(ref seen, 0); } catch (DivideByZeroException) { kind = "div"; } }
        s += " " + seen + kind;
        var body = new JsBody(); double sum = 0;
        for (int i = 0; i < 40; i++) sum += JsIn(new JsVec(i, 2), ref body);
        return s + " " + sum + " " + body.Speed.Y + " " + body.At.X;
    }

    // -- virtual calls ---------------------------------------------------------

    abstract class JsShape { public abstract double Area(); public virtual int Sides() => 0; public int Twice() => Sides() * 2; public virtual JsShape Self() => this; }
    class JsDisc : JsShape { public double R; public override double Area() => R * R * 3; }
    class JsBox : JsShape { public double W, H; public override double Area() => W * H; public override int Sides() => 4; }
    sealed class JsCube : JsBox { public override double Area() => base.Area() * 6; public override JsShape Self() => new JsDisc { R = 1 }; }

    sealed class JsPlus : IJsScore { public int By; public int Score(int x) => x + By; }
    sealed class JsTimes : IJsScore { public int By; int IJsScore.Score(int x) => x * By; }
    struct JsStructScore : IJsScore { public int By; public int Score(int x) => x - By; }

    [MethodImpl(Apart)] static double JsAreas(JsShape[] all, int rounds)
    {
        double sum = 0;
        for (int r = 0; r < rounds; r++)
            for (int i = 0; i < all.Length; i++) sum += all[i].Area() + all[i].Twice() + all[i].Self().Sides();
        return sum;
    }
    [MethodImpl(Apart)] static int JsScores(IJsScore a, int n) { int s = 1; for (int i = 0; i < n; i++) s = a.Score(s) % 1000003; return s; }
    [MethodImpl(Apart)] static int JsSidesOf(JsShape s) => s.Sides();

    static string JsVirtuals()
    {
        var all = new JsShape[] { new JsDisc { R = 2 }, new JsBox { W = 2, H = 3 }, new JsCube { W = 1, H = 1 } };
        string s = JsAreas(all, 40) + " " + JsScores(new JsPlus { By = 7 }, 100) + " " + JsScores(new JsTimes { By = 3 }, 100) + " " + JsScores(new JsStructScore { By = 2 }, 100);
        string kind = "";
        for (int i = 0; i < 40; i++) { try { JsSidesOf(i < 39 ? all[1] : null); } catch (NullReferenceException) { kind = "null"; } }
        // A receiver of a type that did not exist when the callers were compiled.
        var mb = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("JsLate"), AssemblyBuilderAccess.Run).DefineDynamicModule("JsLate");
        var tb = mb.DefineType("JsLate.Score", TypeAttributes.Public, typeof(object), new[] { typeof(IJsScore) });
        var m = tb.DefineMethod("Score", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.NewSlot, typeof(int), new[] { typeof(int) });
        var il = m.GetILGenerator(); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldc_I4_5); il.Emit(OpCodes.Xor); il.Emit(OpCodes.Ret);
        var late = (IJsScore)Activator.CreateInstance(tb.CreateType());
        return s + " " + kind + " " + JsScores(late, 101) + " " + JsScores(new JsPlus { By = 7 }, 100);
    }

    sealed class JsOne : IJsStep { public int Step(int x) => x + 1; }
    // Handed an address of its caller's, so compiled along with it: the
    // interpreter could not make this call instead.
    [MethodImpl(Apart)] static void JsAdd(IJsStep a, ref int x, int n) { for (int i = 0; i < n; i++) x = a.Step(x); }
    [MethodImpl(Apart)] static int JsVia(IJsStep a, int n, Func<IJsStep> other)
    {
        int s = 1;
        for (int i = 0; i < n; i++) { if (i == n / 2 && other != null) a = other(); JsAdd(a, ref s, 2); }
        return s;
    }

    static IJsStep JsNewStep(string name, int by)
    {
        var mb = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(name), AssemblyBuilderAccess.Run).DefineDynamicModule(name);
        var tb = mb.DefineType(name + ".Step", TypeAttributes.Public, typeof(object), new[] { typeof(IJsStep) });
        var m = tb.DefineMethod("Step", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.NewSlot, typeof(int), new[] { typeof(int) });
        var il = m.GetILGenerator(); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldc_I4, by); il.Emit(OpCodes.Add); il.Emit(OpCodes.Ret);
        return (IJsStep)Activator.CreateInstance(tb.CreateType());
    }

    // A callee that goes because a type came, while its caller is there: once
    // between two calls, and once in the middle of one.
    static string JsLateCallee()
    {
        var one = new JsOne(); int s = 0;
        for (int i = 0; i < 40; i++) s += JsVia(one, 60, null);
        var between = JsNewStep("JsBetween", 100);
        s += JsVia(one, 60, null); int then = JsVia(between, 60, null);
        for (int i = 0; i < 40; i++) s += JsVia(one, 60, null);
        return s + " " + then + " " + JsVia(one, 60, () => JsNewStep("JsAmid", 1000)) + " " + JsVia(one, 60, null);
    }

    // -- doubles ---------------------------------------------------------------

    [MethodImpl(Apart)] static string JsConvert(double[] all)
    {
        long h = 17; int less = 0, eq = 0, un = 0;
        for (int i = 0; i < all.Length; i++)
        {
            double d = all[i];
            unchecked { h = h * 31 + (int)d; h = h * 31 + (long)d; h = h * 31 + (uint)d; h = h * 31 + (byte)d; h = h * 31 + (short)d; }
            if (d < 1) less++; if (!(d >= 1)) un++; if (d == d) eq++; if (d != 0) un += 100; if (d > 1 || d <= -1) less += 100;
        }
        return h + " " + less + " " + eq + " " + un;
    }
    [MethodImpl(Apart)] static double JsMix(long a, uint b, int n) { double r = a; for (int i = 1; i <= n; i++) r = r % 1000.5 + b / (double)i - -r * 0.25; return r; }

    // -- statics, casts, arrays of arrays ----------------------------------------

    static class JsLazy { public static int Made = 5; public static readonly int[] Table = { 3, 1, 4, 1, 5 }; }
    static string s_jsLog = "";
    static class JsLoud { public static int Value; static JsLoud() { s_jsLog += "loud"; Value = 9; } }

    [MethodImpl(Apart)] static double JsStatics(int n)
    {
        s_jsRow = new int[4]; s_jsLink = new JsLink { Row = s_jsRow };
        for (int i = 0; i < n; i++)
        {
            s_js += i; s_jsD *= 1.01; s_jsVec.X += i; s_jsVec = s_jsVec.Plus(new JsVec(0, 1));
            s_jsRow[i & 3] += JsLazy.Table[i % 5]; JsLazy.Made++;
            if (!ReferenceEquals(s_jsLink.Row, s_jsRow)) return -1;
        }
        return s_js + s_jsD + s_jsVec.X + s_jsVec.Y + s_jsRow[0] * 1000 + s_jsLink.Row[3] + JsLazy.Made;
    }
    [MethodImpl(Apart)] static int JsUseLoud(int n) { int s = 0; for (int i = 0; i < n; i++) s += i; return n > 100 ? JsLoud.Value + s : s; }

    [MethodImpl(Apart)] static int JsCasts(object[] all)
    {
        int s = 0;
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] is JsBox b) s += (int)b.W + b.Sides();
            if (all[i] is IJsScore k) s += k.Score(1) * 100;
            if (all[i] as JsCube == null) s += 10000;
        }
        return s;
    }
    [MethodImpl(Apart)] static JsBox JsMust(object o) => (JsBox)o;

    [MethodImpl(Apart)] static long JsTriangle(int n)
    {
        var rows = new int[n][];
        for (int i = 0; i < n; i++)
        {
            rows[i] = new int[i + 1]; rows[i][0] = rows[i][i] = 1;
            for (int k = 1; k < i; k++) rows[i][k] = (rows[i - 1][k - 1] + rows[i - 1][k]) % 9973;
        }
        long s = 0;
        foreach (var row in rows) foreach (int v in row) s = s * 7 % 1000003 + v;
        var tables = new double[][] { new double[] { 1, 2 }, null };
        return s + tables[0].Length + (tables[1] == null ? 1 : 0) + (long)tables[0][1];
    }

    // -- checked arithmetic, wide values -------------------------------------------

    [MethodImpl(Apart)] static int JsAdd(int a, int b) => checked(a + b);
    [MethodImpl(Apart)] static int JsMul(int a, int b) => checked(a * b);
    [MethodImpl(Apart)] static uint JsSubU(uint a, uint b) => checked(a - b);
    [MethodImpl(Apart)] static byte JsByte(int a) => checked((byte)a);
    [MethodImpl(Apart)] static uint JsUInt(long a) => checked((uint)a);
    [MethodImpl(Apart)] static short JsShort(uint a) => checked((short)a);
    [MethodImpl(Apart)] static int JsNeg(int a) => -a / 3;

    static string JsChecked()
    {
        string s = ""; int over = 0; long sum = 0;
        for (int i = 0; i < 40; i++)
        {
            sum += JsAdd(i, 5) + JsMul(i, -3) + JsSubU(50, (uint)i) + JsByte(i) + JsUInt(4000000000L + i) + JsShort((uint)i) + JsNeg(i);
            try { JsAdd(int.MaxValue, i + 1); } catch (OverflowException) { over++; }
            try { JsMul(1 << 20, 1 << 11); } catch (OverflowException) { over++; }
            try { JsSubU((uint)i, 50); } catch (OverflowException) { over++; }
            try { JsByte(-i - 1); } catch (OverflowException) { over++; }
            try { JsUInt(-1); } catch (OverflowException) { over++; }
            try { JsShort(40000); } catch (OverflowException) { over++; }
        }
        s = sum + " " + over;
        return s;
    }

    [MethodImpl(Apart)] static ulong JsWide(ulong a, long b, int n)
    {
        for (int i = 1; i <= n; i++)
        {
            a = a / (ulong)i + a % 1000 + (a >> (i & 63)) + (a << 3); b = b / -i + (b >> 5) - (b % (i + 2));
            if (a > (ulong)b) a ^= 0x123456789ABCDEF; if (b < 0) b = ~b;
        }
        return a ^ (ulong)b;
    }

    // -- frames and distances one instruction cannot reach ------------------------

    // Sixty structs of eight words: about 4 KiB of locals.
    struct JsWideStruct { public long A, B, C, D, E, F, G, H; public long Mix() => A ^ B * 3 ^ C * 5 ^ D * 7 ^ E ^ F ^ G ^ H; public static JsWideStruct Of(long s) => new JsWideStruct { A = s, B = s + 1, C = s * 3, D = s - 4, E = s * s, F = -s, G = s >> 1, H = ~s }; }

    [MethodImpl(Apart)] static long JsFrame(int n)
    {
        long r = 0;
        for (int i = 0; i < n; i++)
        {
            var w0 = JsWideStruct.Of(i + 0 + (i & 1023));
            var w1 = JsWideStruct.Of(i + 37 + (w0.Mix() & 1023));
            var w2 = JsWideStruct.Of(i + 74 + (w1.Mix() & 1023));
            var w3 = JsWideStruct.Of(i + 111 + (w2.Mix() & 1023));
            var w4 = JsWideStruct.Of(i + 148 + (w3.Mix() & 1023));
            var w5 = JsWideStruct.Of(i + 185 + (w4.Mix() & 1023));
            var w6 = JsWideStruct.Of(i + 222 + (w5.Mix() & 1023));
            var w7 = JsWideStruct.Of(i + 259 + (w6.Mix() & 1023));
            var w8 = JsWideStruct.Of(i + 296 + (w7.Mix() & 1023));
            var w9 = JsWideStruct.Of(i + 333 + (w8.Mix() & 1023));
            var w10 = JsWideStruct.Of(i + 370 + (w9.Mix() & 1023));
            var w11 = JsWideStruct.Of(i + 407 + (w10.Mix() & 1023));
            var w12 = JsWideStruct.Of(i + 444 + (w11.Mix() & 1023));
            var w13 = JsWideStruct.Of(i + 481 + (w12.Mix() & 1023));
            var w14 = JsWideStruct.Of(i + 518 + (w13.Mix() & 1023));
            var w15 = JsWideStruct.Of(i + 555 + (w14.Mix() & 1023));
            var w16 = JsWideStruct.Of(i + 592 + (w15.Mix() & 1023));
            var w17 = JsWideStruct.Of(i + 629 + (w16.Mix() & 1023));
            var w18 = JsWideStruct.Of(i + 666 + (w17.Mix() & 1023));
            var w19 = JsWideStruct.Of(i + 703 + (w18.Mix() & 1023));
            var w20 = JsWideStruct.Of(i + 740 + (w19.Mix() & 1023));
            var w21 = JsWideStruct.Of(i + 777 + (w20.Mix() & 1023));
            var w22 = JsWideStruct.Of(i + 814 + (w21.Mix() & 1023));
            var w23 = JsWideStruct.Of(i + 851 + (w22.Mix() & 1023));
            var w24 = JsWideStruct.Of(i + 888 + (w23.Mix() & 1023));
            var w25 = JsWideStruct.Of(i + 925 + (w24.Mix() & 1023));
            var w26 = JsWideStruct.Of(i + 962 + (w25.Mix() & 1023));
            var w27 = JsWideStruct.Of(i + 999 + (w26.Mix() & 1023));
            var w28 = JsWideStruct.Of(i + 1036 + (w27.Mix() & 1023));
            var w29 = JsWideStruct.Of(i + 1073 + (w28.Mix() & 1023));
            var w30 = JsWideStruct.Of(i + 1110 + (w29.Mix() & 1023));
            var w31 = JsWideStruct.Of(i + 1147 + (w30.Mix() & 1023));
            var w32 = JsWideStruct.Of(i + 1184 + (w31.Mix() & 1023));
            var w33 = JsWideStruct.Of(i + 1221 + (w32.Mix() & 1023));
            var w34 = JsWideStruct.Of(i + 1258 + (w33.Mix() & 1023));
            var w35 = JsWideStruct.Of(i + 1295 + (w34.Mix() & 1023));
            var w36 = JsWideStruct.Of(i + 1332 + (w35.Mix() & 1023));
            var w37 = JsWideStruct.Of(i + 1369 + (w36.Mix() & 1023));
            var w38 = JsWideStruct.Of(i + 1406 + (w37.Mix() & 1023));
            var w39 = JsWideStruct.Of(i + 1443 + (w38.Mix() & 1023));
            var w40 = JsWideStruct.Of(i + 1480 + (w39.Mix() & 1023));
            var w41 = JsWideStruct.Of(i + 1517 + (w40.Mix() & 1023));
            var w42 = JsWideStruct.Of(i + 1554 + (w41.Mix() & 1023));
            var w43 = JsWideStruct.Of(i + 1591 + (w42.Mix() & 1023));
            var w44 = JsWideStruct.Of(i + 1628 + (w43.Mix() & 1023));
            var w45 = JsWideStruct.Of(i + 1665 + (w44.Mix() & 1023));
            var w46 = JsWideStruct.Of(i + 1702 + (w45.Mix() & 1023));
            var w47 = JsWideStruct.Of(i + 1739 + (w46.Mix() & 1023));
            var w48 = JsWideStruct.Of(i + 1776 + (w47.Mix() & 1023));
            var w49 = JsWideStruct.Of(i + 1813 + (w48.Mix() & 1023));
            var w50 = JsWideStruct.Of(i + 1850 + (w49.Mix() & 1023));
            var w51 = JsWideStruct.Of(i + 1887 + (w50.Mix() & 1023));
            var w52 = JsWideStruct.Of(i + 1924 + (w51.Mix() & 1023));
            var w53 = JsWideStruct.Of(i + 1961 + (w52.Mix() & 1023));
            var w54 = JsWideStruct.Of(i + 1998 + (w53.Mix() & 1023));
            var w55 = JsWideStruct.Of(i + 2035 + (w54.Mix() & 1023));
            var w56 = JsWideStruct.Of(i + 2072 + (w55.Mix() & 1023));
            var w57 = JsWideStruct.Of(i + 2109 + (w56.Mix() & 1023));
            var w58 = JsWideStruct.Of(i + 2146 + (w57.Mix() & 1023));
            var w59 = JsWideStruct.Of(i + 2183 + (w58.Mix() & 1023));
            r = r * 31 + w0.Mix() + w17.G * w59.B + w42.Mix() + w58.H;
        }
        return r;
    }

    // A loop whose body is longer than a conditional branch reaches on RISC-V.
    [MethodImpl(Apart)] static int JsLong(int n)
    {
        int a = 1, b = 2, c = 3;
        for (int i = 0; i < n; i++)
        {
            if ((i & 7) == 5) continue;
            b = (a & 6331) + b * 4;
            c = (a | 7605) + b * 31;
            c = (a + 56841) + a * 15;
            a = (a | 55645) + a * 3;
            c = (a & 82241) + a * 20;
            a = (c * 6502) + c * 9;
            a = (c - 54940) + a * 6;
            c = (a - 73437) + c * 28;
            c = (a | 74871) + a * 22;
            a = (b | 93340) + a * 4;
            c = (a ^ 65069) + c * 23;
            c = (b * 76753) + b * 31;
            b = (b ^ 23565) + b * 24;
            a = (a - 68841) + c * 17;
            b = (c - 79820) + b * 4;
            a = (c ^ 99242) + b * 12;
            a = (b + 87587) + b * 4;
            c = (c - 91136) + b * 13;
            c = (b * 9015) + c * 28;
            a = (b & 87054) + b * 4;
            a = (c - 84823) + c * 20;
            c = (b & 50569) + b * 30;
            c = (b * 46594) + a * 7;
            c = (a + 28603) + b * 26;
            b = (a ^ 52156) + c * 14;
            b = (a * 52647) + a * 19;
            b = (a | 36496) + b * 24;
            b = (b * 30248) + c * 6;
            a = (a ^ 86316) + a * 9;
            a = (b ^ 34441) + c * 11;
            a = (a | 48401) + b * 21;
            c = (b & 67569) + a * 21;
            c = (c + 59856) + c * 30;
            c = (c * 52297) + b * 14;
            a = (b * 8161) + c * 8;
            a = (a ^ 14411) + b * 12;
            c = (a + 74292) + a * 6;
            c = (a | 3345) + b * 4;
            a = (c ^ 83156) + b * 10;
            b = (c * 16104) + b * 5;
            b = (b * 40878) + b * 4;
            a = (a - 97042) + c * 10;
            b = (c | 3030) + a * 8;
            c = (b & 71197) + a * 31;
            a = (c & 11931) + b * 24;
            b = (c ^ 46624) + b * 26;
            a = (c | 43212) + c * 22;
            a = (c ^ 52521) + a * 25;
            a = (a * 46607) + c * 25;
            a = (a * 33973) + b * 8;
            c = (c * 94784) + b * 13;
            b = (a + 29736) + a * 17;
            a = (b * 81800) + a * 30;
            c = (a & 45092) + b * 27;
            c = (a + 50929) + c * 27;
            c = (a ^ 56878) + b * 27;
            c = (b & 51886) + a * 16;
            b = (c & 20824) + a * 7;
            a = (a | 60997) + a * 27;
            c = (a | 62177) + c * 23;
            b = (a | 17171) + c * 2;
            a = (c + 69023) + c * 25;
            a = (b ^ 3672) + a * 10;
            a = (b ^ 76868) + c * 12;
            b = (c ^ 7985) + b * 31;
            c = (b & 76463) + b * 28;
            c = (b ^ 69710) + c * 6;
            c = (c * 24003) + a * 21;
            a = (a ^ 62064) + a * 21;
            c = (a + 42730) + c * 23;
            c = (c * 13910) + c * 30;
            c = (a ^ 36299) + a * 3;
            a = (c | 3655) + b * 26;
            a = (b | 66266) + b * 21;
            c = (a - 59292) + c * 18;
            c = (b ^ 91650) + c * 18;
            b = (c * 17977) + a * 15;
            a = (b - 9511) + b * 23;
            a = (b ^ 87752) + a * 11;
            a = (a & 86544) + c * 13;
            a = (b * 28784) + a * 25;
            a = (b ^ 87537) + b * 28;
            a = (a * 67584) + c * 14;
            b = (b - 41752) + a * 4;
            c = (b - 72623) + a * 16;
            b = (c * 43453) + a * 18;
            c = (b + 14794) + c * 31;
            a = (a - 35644) + a * 3;
            a = (b * 88604) + a * 28;
            b = (b | 67476) + a * 20;
            b = (c + 36580) + b * 3;
            c = (a + 35251) + b * 2;
            c = (a + 79718) + b * 29;
            a = (a + 59480) + b * 2;
            b = (c - 81490) + b * 6;
            a = (c ^ 14349) + c * 7;
            b = (a ^ 40896) + a * 22;
            b = (c - 58420) + a * 18;
            c = (a - 2383) + b * 10;
            a = (a & 66280) + a * 19;
            a = (c ^ 58599) + b * 5;
            c = (c & 64883) + b * 19;
            b = (c & 28207) + b * 9;
            b = (a & 83361) + c * 6;
            b = (b ^ 1871) + a * 4;
            c = (c * 21400) + b * 3;
            a = (c | 87892) + b * 11;
            c = (a - 5932) + c * 16;
            a = (a * 477) + b * 10;
            b = (b - 32043) + c * 3;
            b = (a ^ 143) + b * 12;
            b = (a - 65901) + b * 22;
            a = (a + 11911) + c * 10;
            a = (a | 5464) + b * 14;
            a = (b & 30517) + b * 4;
            c = (c & 93849) + a * 27;
            c = (b & 64777) + b * 6;
            b = (c & 18975) + c * 3;
            c = (c * 96190) + c * 24;
            c = (a | 74514) + c * 28;
            a = (c & 89511) + c * 24;
            c = (a + 5489) + a * 6;
            c = (b * 59167) + a * 19;
            a = (c & 69660) + a * 23;
            a = (b + 59896) + b * 27;
            a = (c | 12054) + c * 23;
            c = (a & 62112) + c * 10;
            a = (b & 99151) + a * 8;
            a = (c * 64745) + c * 29;
            b = (a & 37662) + b * 26;
            a = (c & 25993) + c * 4;
            c = (a - 85400) + b * 25;
            c = (b | 17493) + c * 2;
            b = (a - 88083) + b * 5;
            c = (a * 38126) + c * 24;
            c = (b * 61127) + b * 26;
            a = (c - 11256) + a * 31;
            b = (a * 10025) + b * 28;
            c = (b * 27506) + b * 31;
            a = (a + 18581) + c * 25;
            c = (b ^ 79087) + b * 28;
            c = (c + 92190) + b * 13;
            a = (b * 3258) + b * 7;
            a = (b * 53142) + c * 11;
            c = (a - 49299) + b * 12;
            a = (b - 98403) + a * 12;
            b = (a & 1539) + a * 30;
            c = (b - 8519) + b * 14;
            b = (c - 56108) + a * 26;
            b = (a + 6768) + b * 28;
            c = (b ^ 32682) + c * 10;
            b = (c ^ 48938) + b * 27;
            b = (a * 72636) + c * 19;
            a = (c + 95993) + a * 15;
            b = (c & 37516) + a * 17;
            a = (c ^ 61893) + a * 15;
            b = (b - 96869) + b * 25;
            c = (b & 31285) + b * 11;
            b = (c * 15697) + c * 7;
            c = (a ^ 65618) + a * 30;
            b = (c * 43628) + a * 26;
            b = (b | 25222) + a * 9;
            a = (a | 11942) + b * 12;
            a = (b | 26498) + b * 30;
            a = (c * 54251) + b * 25;
            c = (a - 44331) + b * 26;
            a = (b | 47207) + b * 6;
            c = (c & 28309) + c * 4;
            b = (a * 84648) + b * 16;
            b = (b ^ 4229) + a * 15;
            c = (b * 26) + c * 4;
            b = (c * 32569) + b * 27;
            a = (a ^ 68470) + a * 23;
            a = (c & 59945) + c * 4;
            c = (a ^ 30487) + a * 20;
            a = (c - 16775) + c * 22;
            b = (c * 91567) + c * 26;
            a = (a - 68741) + a * 20;
            a = (b ^ 78785) + b * 2;
            a = (c * 36520) + b * 12;
            c = (a | 30774) + b * 19;
            a = (a & 85153) + b * 11;
            a = (a * 88406) + a * 22;
            b = (a ^ 87474) + b * 15;
            b = (a + 91205) + b * 12;
            c = (b & 51954) + b * 8;
            a = (b | 8841) + c * 8;
            b = (a ^ 30255) + b * 16;
            a = (b + 81739) + b * 17;
            c = (a * 54663) + a * 31;
            c = (a ^ 51574) + c * 3;
            a = (a ^ 54448) + c * 3;
            c = (a * 58938) + a * 30;
            c = (b + 10405) + c * 31;
            a = (b ^ 85523) + a * 31;
            c = (c + 40874) + b * 23;
            c = (b - 57993) + b * 7;
            a = (a - 10588) + a * 13;
            b = (a ^ 49827) + c * 13;
            b = (b + 92442) + a * 17;
            a = (b * 25303) + c * 12;
            b = (c + 82796) + b * 15;
            a = (c + 49229) + b * 3;
            b = (a - 25554) + a * 25;
            a = (c - 35695) + b * 12;
            c = (a & 93933) + b * 24;
            b = (b + 94580) + b * 26;
            c = (c + 30656) + a * 5;
            b = (c * 32908) + b * 31;
            b = (b * 23981) + a * 2;
            c = (b ^ 79597) + c * 9;
            b = (b - 78084) + b * 4;
            c = (a ^ 32418) + b * 15;
            a = (c * 72432) + a * 19;
            b = (a + 9461) + b * 10;
            c = (a + 55192) + a * 17;
            c = (b ^ 17426) + a * 15;
            b = (c ^ 98041) + c * 19;
            c = (a - 36624) + b * 20;
            b = (b & 34125) + b * 8;
            if (a == 12345) break;
        }
        return a ^ b ^ c;
    }

    // -- collections in the middle of all that --------------------------------------

    struct JsHold { public JsLink A; public int[] Row; public JsLink B; }
    [MethodImpl(Apart)] static JsLink JsMake(int i) => new JsLink { N = i, Row = new int[] { i, i + 1 }, Name = null };
    [MethodImpl(Apart)] static JsHold JsKeep(int i, JsHold old) => new JsHold { A = JsMake(i), Row = old.Row ?? new int[] { 1, 2, 3 }, B = old.A };
    [MethodImpl(Apart)] static void JsReplace(ref JsHold h, int i) { var a = JsMake(i * 2); h.B = h.A; h.A = a; JsMake(i); }
    [MethodImpl(Apart)] static long JsChurn(int n)
    {
        var h = default(JsHold); long s = 0; JsLink list = null; var keep = new JsLink[8];
        for (int i = 0; i < n; i++)
        {
            h = JsKeep(i, h); JsReplace(ref h, i);
            var l = JsMake(i + 7); l.Next = (i & 63) == 0 ? null : list; list = l; keep[i & 7] = l; l.Body.Owner = h.A; l.Body.Data = h.A.Row;
            s += h.A.N + h.A.Row[1] + h.B.N + h.B.Row[0] + h.Row[2] + keep[(i * 5) & 7]?.Row[0] ?? 0;
        }
        for (; list != null; list = list.Next) s += list.Row[1] + list.Body.Owner.N + list.Body.Data[0];
        return s;
    }

    // -- delegates over structs, and structs seen through references ----------

    struct JsMeter : IComparable<JsMeter>
    {
        public int Total; public readonly int Step;
        public JsMeter(int step) { Total = 0; Step = step; }
        public int Next(int by) { Total += Step * by; return Total; }
        public readonly bool Even(int x) => (x + Step) % 2 == 0;
        public readonly Func<int, int> Bind() => Plain;
        readonly int Plain(int x) => x * Step + Total;
        public readonly int CompareTo(JsMeter o) => Step.CompareTo(o.Step);
    }

    static string JsBound(int n)
    {
        var m = new JsMeter(3);
        Func<int, int> next = m.Next; m.Total = 1000;
        Func<int, int> both = next; both += new JsMeter(5).Next;
        long s = 0;
        for (int i = 0; i < n; i++) { s += next(i & 3) + both(1); s ^= m.Bind()(i); }
        int even = System.Linq.Enumerable.Count(System.Linq.Enumerable.Where(System.Linq.Enumerable.Range(0, 50), m.Even));
        Func<string> text = 12.ToString; Comparison<int> order = (a, b) => b.CompareTo(a); Func<int, int> against = 7.CompareTo;
        var row = new JsMeter[20]; for (int i = 0; i < row.Length; i++) row[i] = new JsMeter(i * 2);
        int found = 0; for (int i = -1; i < 41; i++) found += Array.BinarySearch(row, new JsMeter(i)) * (i + 2);
        return s + " " + m.Total + " " + ((JsMeter)next.Target).Total + " " + even + " " + text() + against(9) + order(1, 2) + " " + next.DynamicInvoke(1) + " " + found;
    }

    readonly struct JsSealed<T>
    {
        readonly T[] _items;
        public JsSealed(System.Collections.Immutable.ImmutableArray<T> items) => _items = Unsafe.As<System.Collections.Immutable.ImmutableArray<T>, T[]>(ref items);
        public System.Collections.Immutable.ImmutableArray<T> Items => Unsafe.As<T[], System.Collections.Immutable.ImmutableArray<T>>(ref Unsafe.AsRef(in _items));
        public int Count => _items is null ? -1 : _items.Length;
        public T this[int i] => Items[i];
    }

    static string JsSeen(int n)
    {
        var numbers = new JsSealed<int>(System.Collections.Immutable.ImmutableArray.Create(3, 1, 4, 1, 5));
        var words = new JsSealed<string>(System.Collections.Immutable.ImmutableArray.Create("a", "bc"));
        long s = default(JsSealed<string>).Count;
        for (int i = 0; i < n; i++)
        {
            s += numbers[i % 5] + words[i & 1].Length + numbers.Count;
            foreach (int x in numbers.Items) s += x * i;
            if (numbers.Items.IsEmpty || words.Items.IsDefault) s = 0;
        }
        return s + " " + words.Items.Add("d").Length + " " + string.Concat(words.Items);
    }

    static void JitShapeChecks()
    {
        JsCheck("delegates over structs", JsBound(300), "552660 1000 2250 25 12-11 2253 -1953");
        JsCheck("a reference seen as a struct", JsSeen(300), "630689 3 abc");
        JsCheck("struct methods", JsWalk(300), "15517.29629629626");
        double order = 0, grows = 0; var v = new JsVec(1, 2);
        for (int i = 0; i < 40; i++) { order += JsOrder(v); grows += JsGrows(v); }
        JsCheck("a struct argument is a copy", order + " " + grows + " " + v.X, "48840 240 1");
        JsCheck("nested struct fields", JsBodies(), "10 -10 64 -20352 False 137 3144539307326311407 -20145 z0");
        JsCheck("structs in objects", JsHeap(300), "100252684302416.5");
        JsCheck("enums and narrow fields", JsCells(100), "58043429781");
        JsCheck("ref and out", JsRefs(), "5,2,300,761 3375 11 -26129 True j -202 18446744073709551606 720 20 720 20 80 41div 860 39 39");
        JsCheck("virtual and interface calls", JsVirtuals(), "1760 701 189751 -199 null 4 701");
        JsCheck("a callee made anew under its caller", JsLateCallee(), "9801 12001 60061 121");
        JsCheck("double conversions", JsConvert(new[] { 0, 1, -1, 1.9, -1.9, 255.5, 1e10, -1e10, 1e300, -1e300, double.NaN, double.PositiveInfinity, double.NegativeInfinity, 4294967295.0, 2147483648.0, -2147483649.0, 9.3e18 }), "863717037519357482 1407 16 1608");
        JsCheck("double arithmetic", JsMix(-123456789012345, 4000000000, 200), "26712475.656534776");
        JsCheck("statics", JsStatics(200), "180375.97402677775");
        int quiet = 0; for (int i = 0; i < 60; i++) quiet += JsUseLoud(i);
        JsCheck("a precise static constructor waits", quiet + s_jsLog + JsUseLoud(101) + s_jsLog, "342205059loud");
        var things = new object[] { new JsBox { W = 2 }, new JsCube { W = 3 }, new JsPlus { By = 1 }, new JsTimes { By = 8 }, new JsStructScore { By = 4 }, "text", null, new int[2] };
        int casts = 0; string bad = ""; for (int i = 0; i < 40; i++) { casts += JsCasts(things) + (int)JsMust(things[1]).W + (JsMust(null) == null ? 1 : 0); try { JsMust(things[2]); } catch (InvalidCastException) { bad = "cast"; } }
        JsCheck("casts", casts + bad, "2828680cast");
        JsCheck("arrays of arrays", JsTriangle(60), "33722");
        JsCheck("checked arithmetic", JsChecked(), "160000001953 240");
        JsCheck("64-bit arithmetic", JsWide(ulong.MaxValue - 12345, long.MinValue + 1, 500), "8776429047418548052");
        JsCheck("a large frame", JsFrame(20), "-384343319861696737");
        JsCheck("a long loop", JsLong(200), "-1448913307");
        JsCheck("collections", JsChurn(6000), "127467462");
    }

    static void JsCheck(string name, object got, string expected)
    {
        string text = got.ToString();
        Check("jit shapes: " + name + (text == expected ? "" : " (" + text + ")"), text == expected);
    }
}
